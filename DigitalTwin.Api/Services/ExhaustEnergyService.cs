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
        var (start, end, labels, bucketStarts, title) = BuildWindow(mode, date);
        var buckets = new double[labels.Length];

        var rows = await LoadSamplesAsync(stationName, start, end, ct);

        if (rows.Count == 0)
        {
            _logger.LogInformation("站点 {Station} 在 {Start} ~ {End} 无有效归档数据", stationName, start, end);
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

        // 第一条样本仅作基准，从第二条开始算差值
        for (var i = 1; i < rows.Count; i++)
        {
            var prev = rows[i - 1];
            var cur = rows[i];

            var diff = cur.Energy - prev.Energy;
            // 差值为负说明电表清零或回绕，跳过本段并以当前值为新基准
            if (diff <= 0) continue;

            // 按平均功率分摊到各时段：正常 5 分钟间隔时全部落在同一小时，
            // 断流数小时后再恢复时按小时均摊，不会把整段差额堆在恢复的那一个小时
            if (!Distribute(diff, prev.Time, cur.Time, bucketStarts, end, buckets, out var rate))
            {
                _logger.LogWarning("站点 {Station} {Start}~{End} 电能增量 {Diff} kWh 折合 {Rate} kWh/h 超出上限 {Limit} kWh/h，已忽略该段",
                    stationName, prev.Time, cur.Time, Math.Round(diff, 2), Math.Round(rate, 2),
                    Math.Round(_options.MaxHourlyEnergyKwh, 2));
            }
        }

        // 兜底过滤：单个小时桶的消耗超过上限（日/月桶按桶时长等比放大）视为异常读数，
        // 说明该时段内存在多次跳变或清零干扰，直接置 0，避免图表出现天文数字
        var hourlyLimit = Math.Max(1, _options.MaxHourlyEnergyKwh);
        for (var i = 0; i < buckets.Length; i++)
        {
            var bucketHours = Math.Max(1,
                ((i + 1 < bucketStarts.Length ? bucketStarts[i + 1] : end) - bucketStarts[i]).TotalHours);
            var limit = hourlyLimit * bucketHours;

            if (buckets[i] > limit)
            {
                _logger.LogWarning("站点 {Station} {Mode} 时段 {Label} 消耗 {Value} kWh 超出上限 {Limit} kWh，已过滤",
                    stationName, mode, labels[i], Math.Round(buckets[i], 2), Math.Round(limit, 2));
                buckets[i] = 0;
            }

            buckets[i] = Math.Round(buckets[i], 2);
        }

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
    /// 把一段电能增量按时间重叠比例分摊到各时段桶。
    /// 先由 差值/跨度 得到平均功率（kWh/h），再用它与每个桶的重叠时长相乘：
    ///   - 正常 5 分钟间隔：差值全部落在同一桶内；
    ///   - 断流数小时后又恢复：差值按各小时的重叠时长自然均摊，不会整段堆在恢复的那一小时；
    ///   - 基准样本早于窗口起点时：只有落在窗口内的时间片才计入，窗口外部分自动排除。
    /// 若平均功率超过每小时上限，说明该段是读数跳变/干扰而非真实累计，返回 false 让调用方丢弃本段。
    /// </summary>
    private bool Distribute(
        double diff,
        DateTime spanStart,
        DateTime spanEnd,
        DateTime[] bucketStarts,
        DateTime windowEnd,
        double[] buckets,
        out double hourlyRate)
    {
        hourlyRate = 0;

        var spanHours = (spanEnd - spanStart).TotalHours;
        if (spanHours <= 0) return false;

        hourlyRate = diff / spanHours;
        if (hourlyRate > Math.Max(1, _options.MaxHourlyEnergyKwh)) return false;

        for (var i = 0; i < bucketStarts.Length; i++)
        {
            var bucketStart = bucketStarts[i];
            var bucketEnd = i + 1 < bucketStarts.Length ? bucketStarts[i + 1] : windowEnd;

            var overlapStart = spanStart > bucketStart ? spanStart : bucketStart;
            var overlapEnd = spanEnd < bucketEnd ? spanEnd : bucketEnd;
            if (overlapEnd <= overlapStart) continue;

            buckets[i] += hourlyRate * (overlapEnd - overlapStart).TotalHours;
        }

        return true;
    }

    /// <summary>
    /// 构造统计窗口：起止时间、横轴标签、各桶起始时间、窗口描述
    /// 桶起始时间用于把断流后恢复的累计电能增量按时间比例分摊到各时段
    /// </summary>
    private static (DateTime Start, DateTime End, string[] Labels, DateTime[] BucketStarts, string Title) BuildWindow(string mode, DateTime date)
    {
        switch (mode)
        {
            case "day":
            {
                var start = new DateTime(date.Year, date.Month, 1);
                var end = start.AddMonths(1);
                var days = DateTime.DaysInMonth(date.Year, date.Month);
                var labels = Enumerable.Range(1, days).Select(d => $"{d}日").ToArray();
                var bucketStarts = Enumerable.Range(0, days).Select(i => start.AddDays(i)).ToArray();
                return (start, end, labels, bucketStarts, $"{date.Year}年{date.Month}月 日消耗");
            }
            case "month":
            {
                var start = new DateTime(date.Year, 1, 1);
                var end = start.AddYears(1);
                var labels = Enumerable.Range(1, 12).Select(m => $"{m}月").ToArray();
                var bucketStarts = Enumerable.Range(0, 12).Select(i => start.AddMonths(i)).ToArray();
                return (start, end, labels, bucketStarts, $"{date.Year}年 月消耗");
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
                    var bucketStarts = Enumerable.Range(0, 24).Select(i => start.AddHours(i)).ToArray();
                    var labels = bucketStarts.Select(t => $"{t.Hour:00}:00").ToArray();
                    return (start, end, labels, bucketStarts, "过去24小时消耗");
                }

                var dayStart = date.Date;
                var dayEnd = dayStart.AddDays(1);
                var dayBucketStarts = Enumerable.Range(0, 24).Select(h => dayStart.AddHours(h)).ToArray();
                var dayLabels = Enumerable.Range(0, 24).Select(h => $"{h:00}:00").ToArray();
                return (dayStart, dayEnd, dayLabels, dayBucketStarts, $"{dayStart:yyyy-MM-dd} 小时消耗");
            }
        }
    }

    /// <summary>
    /// 读取窗口内的有效电能样本，并在窗口起点之前补一条基准样本，
    /// 这样窗口首段也能算出真实差值。
    /// 只取「累计电能」大于 0 的样本：设备掉电、电表清零或通讯干扰时会上传 0，
    /// 这类读数不是真实工况，参与差值计算会造出天文数字的消耗量。
    /// 断流期间（没收到数据）不写库，因此不会产生 0 样本，
    /// 断流前后的两条有效样本之间的差额由 Distribute 按时间均摊到各时段。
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
                "WHERE [站点名称] = ? AND [时间] < ? AND [累计电能] > 0 ORDER BY [时间] DESC";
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
                "WHERE [站点名称] = ? AND [时间] >= ? AND [时间] < ? AND [累计电能] > 0 ORDER BY [时间]";
            query.Parameters.AddWithValue("站点名称", stationName);
            query.Parameters.AddWithValue("时间", start);
            query.Parameters.AddWithValue("时间", end);

            using var reader = await query.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct))
            {
                if (reader[1] == DBNull.Value) continue;

                var energy = Convert.ToDouble(reader[1]);
                if (energy <= 0) continue;

                rows.Add((Convert.ToDateTime(reader[0]), energy));
            }
        }

        return rows;
    }

    private string BuildConnectionString()
        => $"Provider=SQLOLEDB;Data Source={_options.DataSource};Initial Catalog={_options.InitialCatalog};" +
           $"User ID={_options.UserId};Password={_options.Password};Connect Timeout={_options.ConnectTimeoutSeconds}";
}