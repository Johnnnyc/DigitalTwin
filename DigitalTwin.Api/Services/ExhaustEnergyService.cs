using System.Data.OleDb;
using DigitalTwin.Api.Models;
using Microsoft.Extensions.Options;

namespace DigitalTwin.Api.Services;

/// <summary>
/// 电能消耗统计结果，供前端柱状图直接使用
/// Labels 与 Values 一一对应，Total 为窗口内合计消耗
/// </summary>
public class EnergySeries
{
    /// <summary>横轴标签，如 00:00、5日、3月</summary>
    public string[] Labels { get; set; } = Array.Empty<string>();

    /// <summary>各桶消耗电量（kWh）</summary>
    public double[] Values { get; set; } = Array.Empty<double>();

    /// <summary>窗口内合计消耗（kWh）</summary>
    public double Total { get; set; }

    /// <summary>单位</summary>
    public string Unit { get; set; } = "kWh";

    /// <summary>站点名称</summary>
    public string Station { get; set; } = "";

    /// <summary>统计模式：hour/day/month</summary>
    public string Mode { get; set; } = "hour";

    /// <summary>窗口描述，用于前端副标题</summary>
    public string Title { get; set; } = "";
}

/// <summary>
/// 除尘电能消耗查询服务
/// 数据源为归档表「除尘数据」，其中「累计电能」是电表累计读数，
/// 因此某段时间的消耗量 = 该时段末读数 - 时段初读数（逐条相邻样本做差后按时段累加）。
/// 差值为负说明电表清零或回绕，按 0 处理，避免图表出现负柱。
/// </summary>
public class ExhaustEnergyService
{
    private readonly ExhaustArchiveOptions _options;
    private readonly ILogger<ExhaustEnergyService> _logger;

    public ExhaustEnergyService(IOptions<ExhaustArchiveOptions> options, ILogger<ExhaustEnergyService> logger)
    {
        _options = options.Value;
        _logger = logger;
    }

    /// <summary>
    /// 查询指定站点在指定模式与日期下的电能消耗序列
    /// </summary>
    /// <param name="stationId">站点编号 1~4</param>
    /// <param name="mode">hour=按小时(24根柱)，day=按天(整月)，month=按月(整年)</param>
    /// <param name="date">基准日期，hour 用其日，day 用其年月，month 用其年</param>
    public async Task<EnergySeries> GetSeriesAsync(int stationId, string mode, DateTime date, CancellationToken ct = default)
    {
        var stationName = ExhaustStations.GetName(stationId) + "除尘";
        var (start, end, labels, bucketOf, title) = BuildWindow(mode, date);
        var buckets = new double[labels.Length];

        var rows = await LoadSamplesAsync(stationName, start, end, ct);

        if (rows.Count == 0)
        {
            _logger.LogInformation("站点 {Station} 在 {Start} ~ {End} 无归档数据", stationName, start, end);
            return new EnergySeries
            {
                Labels = labels,
                Values = buckets,
                Total = 0,
                Station = stationName,
                Mode = mode,
                Title = title
            };
        }

        // 第一条样本仅作基准，从第二条开始算差值并归入对应时段
        for (var i = 1; i < rows.Count; i++)
        {
            var diff = rows[i].Energy - rows[i - 1].Energy;
            if (diff < 0) diff = 0;

            var idx = bucketOf(rows[i].Time);
            if (idx >= 0 && idx < buckets.Length)
                buckets[idx] += diff;
        }

        for (var i = 0; i < buckets.Length; i++)
            buckets[i] = Math.Round(buckets[i], 2);

        return new EnergySeries
        {
            Labels = labels,
            Values = buckets,
            Total = Math.Round(buckets.Sum(), 2),
            Station = stationName,
            Mode = mode,
            Title = title
        };
    }

    /// <summary>
    /// 构造统计窗口：起止时间、横轴标签、时间→桶索引映射、窗口描述
    /// </summary>
    private static (DateTime Start, DateTime End, string[] Labels, Func<DateTime, int> BucketOf, string Title) BuildWindow(string mode, DateTime date)
    {
        switch (mode)
        {
            case "day":
            {
                var start = new DateTime(date.Year, date.Month, 1);
                var end = start.AddMonths(1);
                var days = DateTime.DaysInMonth(date.Year, date.Month);
                var labels = Enumerable.Range(1, days).Select(d => $"{d}日").ToArray();
                return (start, end, labels, t => t.Day - 1, $"{date.Year}年{date.Month}月 日消耗");
            }
            case "month":
            {
                var start = new DateTime(date.Year, 1, 1);
                var end = start.AddYears(1);
                var labels = Enumerable.Range(1, 12).Select(m => $"{m}月").ToArray();
                return (start, end, labels, t => t.Month - 1, $"{date.Year}年 月消耗");
            }
            default:
            {
                // 小时模式：
                // 1) 选择今天 -> 以“当前整点”为终点向前滚动 24 个整点桶（真正的过去24小时）
                // 2) 选择历史日期 -> 显示该自然日 00:00~23:00 的 24 个小时桶
                var now = DateTime.Now;
                if (date.Date == now.Date)
                {
                    var end = new DateTime(now.Year, now.Month, now.Day, now.Hour, 0, 0).AddHours(1);
                    var start = end.AddHours(-24);
                    var labels = Enumerable.Range(0, 24)
                        .Select(i => start.AddHours(i))
                        .Select(t => $"{t.Hour:00}:00")
                        .ToArray();
                    return (start, end, labels, t => (int)(t - start).TotalHours, "过去24小时消耗");
                }

                var dayStart = date.Date;
                var dayEnd = dayStart.AddDays(1);
                var dayLabels = Enumerable.Range(0, 24).Select(h => $"{h:00}:00").ToArray();
                return (dayStart, dayEnd, dayLabels, t => t.Hour, $"{dayStart:yyyy-MM-dd} 小时消耗");
            }
        }
    }

    /// <summary>
    /// 读取窗口内的电能样本，并在窗口起点之前补一条基准样本，
    /// 这样窗口首段也能算出真实差值
    /// </summary>
    private async Task<List<(DateTime Time, double Energy)>> LoadSamplesAsync(string stationName, DateTime start, DateTime end, CancellationToken ct)
    {
        var rows = new List<(DateTime Time, double Energy)>();

        using var conn = new OleDbConnection(BuildConnectionString());
        await conn.OpenAsync(ct);

        using (var baseline = conn.CreateCommand())
        {
            baseline.CommandText =
                $"SELECT TOP 1 [时间], [累计电能] FROM [{_options.TableName}] " +
                "WHERE [站点名称] = ? AND [时间] < ? ORDER BY [时间] DESC";
            baseline.Parameters.AddWithValue("站点名称", stationName);
            baseline.Parameters.AddWithValue("时间", start);

            using var reader = await baseline.ExecuteReaderAsync(ct);
            if (await reader.ReadAsync(ct))
                rows.Add((Convert.ToDateTime(reader[0]), Convert.ToDouble(reader[1])));
        }

        using (var query = conn.CreateCommand())
        {
            query.CommandText =
                $"SELECT [时间], [累计电能] FROM [{_options.TableName}] " +
                "WHERE [站点名称] = ? AND [时间] >= ? AND [时间] < ? ORDER BY [时间]";
            query.Parameters.AddWithValue("站点名称", stationName);
            query.Parameters.AddWithValue("时间", start);
            query.Parameters.AddWithValue("时间", end);

            using var reader = await query.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct))
                rows.Add((Convert.ToDateTime(reader[0]), Convert.ToDouble(reader[1])));
        }

        return rows;
    }

    private string BuildConnectionString()
        => $"Provider=SQLOLEDB;Data Source={_options.DataSource};Initial Catalog={_options.InitialCatalog};" +
           $"User ID={_options.UserId};Password={_options.Password};Connect Timeout={_options.ConnectTimeoutSeconds}";
}