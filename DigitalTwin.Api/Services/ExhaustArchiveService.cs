using System.Data.OleDb;
using DigitalTwin.Api.Models;
using Microsoft.Extensions.Options;

namespace DigitalTwin.Api.Services;

/// <summary>
/// 除尘数据归档服务
/// 设计要点：
///   1. 每 IntervalMinutes（默认 5 分钟）把四台除尘设备的最新一帧写入
///      SQL Server「车架线」库的「除尘数据」表，用于长期趋势与报表；
///   2. 只写入在线站点：最近 OnlineTimeoutMinutes 内收到过数据的站点才写，
///      离线站点直接跳过，避免把断线后的陈旧数据当成真实工况入库；
///   3. 采用 OLE DB（SQLOLEDB）写入，与工程已有的 System.Data.OleDb 依赖一致，
///      无需额外引入 SQL Server 专用驱动，且该提供程序默认不启用加密协商，
///      适配现场「无安全协议」的 SQL Server 实例；
///   4. 运行状态判据与页面保持一致：任一运行位置位，或运行电流超过阈值，即为运行中；
///   5. 写库失败只记日志，不抛出到主机，避免数据库不可用时影响实时采集与页面推送。
/// </summary>
public class ExhaustArchiveService : BackgroundService
{
    private readonly ExhaustTcpService _exhaustTcpService;
    private readonly ExhaustArchiveOptions _options;
    private readonly ILogger<ExhaustArchiveService> _logger;
    private readonly object _initLock = new();
    private bool _tableReady;

    public ExhaustArchiveService(
        ExhaustTcpService exhaustTcpService,
        IOptions<ExhaustArchiveOptions> options,
        ILogger<ExhaustArchiveService> logger)
    {
        _exhaustTcpService = exhaustTcpService;
        _options = options.Value;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!_options.Enabled)
        {
            _logger.LogWarning("除尘数据归档已禁用（ExhaustArchive:Enabled=false），不写入 SQL Server");
            return;
        }

        var interval = TimeSpan.FromMinutes(Math.Max(1, _options.IntervalMinutes));
        _logger.LogInformation("除尘数据归档服务已启动：每 {Minutes} 分钟写入 {Table} 表（{Db}@{Server}）",
            interval.TotalMinutes, _options.TableName, _options.InitialCatalog, _options.DataSource);

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(interval, stoppingToken);
            }
            catch (OperationCanceledException)
            {
                break;
            }

            try
            {
                await ArchiveAsync(stoppingToken);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "除尘数据归档失败，将在下个周期重试");
            }
        }

        _logger.LogInformation("除尘数据归档服务停止");
    }

    /// <summary>
    /// 执行一次归档：遍历四个站点，只写入在线站点的最新一帧
    /// </summary>
    private async Task ArchiveAsync(CancellationToken stoppingToken)
    {
        var onlineWindow = TimeSpan.FromMinutes(Math.Max(1, _options.OnlineTimeoutMinutes));
        var rows = new List<ExhaustData>();

        foreach (var stationId in new[] { ExhaustStations.QiaoKeAB, ExhaustStations.QiaoKeC, ExhaustStations.HengLiang, ExhaustStations.PaiQi })
        {
            var data = _exhaustTcpService.GetLastData(stationId);
            if (data == null)
            {
                _logger.LogInformation("站点 {Station} 暂无数据，本次跳过", ExhaustStations.GetName(stationId));
                continue;
            }

            var age = DateTime.UtcNow - data.Timestamp;
            if (age > onlineWindow)
            {
                _logger.LogInformation("站点 {Station} 已离线（最后收数 {Seconds:F0} 秒前），本次跳过",
                    ExhaustStations.GetName(stationId), age.TotalSeconds);
                continue;
            }

            // 写库前的最后一道闸门：解析阶段已校验过，这里再按量程复核一次，
            // 任何一相电压/电流超过 500 或电能越界的帧都不允许进入归档表
            if (!ExhaustFrameParser.ValidateRanges(data, out var invalidReason))
            {
                _logger.LogWarning("站点 {Station} 数据越界，本次不写入归档表：{Reason}",
                    ExhaustStations.GetName(stationId), invalidReason);
                continue;
            }

            rows.Add(data);
        }

        if (rows.Count == 0)
        {
            _logger.LogWarning("本次归档没有在线站点，未写入任何数据");
            return;
        }

        EnsureTable();

        var now = DateTime.Now;
        var written = 0;

        using var conn = new OleDbConnection(BuildConnectionString());
        await conn.OpenAsync(stoppingToken);

        foreach (var data in rows)
        {
            using var cmd = conn.CreateCommand();
            cmd.CommandText = BuildInsertSql();
            AddParameters(cmd, data, now);
            await cmd.ExecuteNonQueryAsync(stoppingToken);
            written++;
        }

        _logger.LogInformation("除尘数据归档完成：写入 {Count} 条（{Stations}）",
            written, string.Join("、", rows.Select(r => GetDeviceName(r.StationId))));
    }

    /// <summary>
    /// 站点编号 → 设备名称，与种子数据中的设备名保持一致（带“除尘”后缀）
    /// </summary>
    private static string GetDeviceName(int stationId) => ExhaustStations.GetName(stationId) + "除尘";

    /// <summary>
    /// 运行状态判据：系统运行位置位，或运行电流超过阈值
    /// 与前端页面保持同一口径，避免页面显示运行中、库里却记已停止
    /// </summary>
    private string GetRunState(ExhaustData data)
    {
        bool running = data.SystemRunning || data.FanRunning || data.FanCurrent > _options.RunCurrentThreshold;
        return running ? "运行中" : "已停止";
    }

    /// <summary>
    /// 运行模式：手自动位决定自动/手动，急停时优先标注急停
    /// </summary>
    private static string GetRunMode(ExhaustData data)
    {
        if (data.EmergencyStop) return "急停";
        return data.AutoMode ? "自动" : "手动";
    }

    private string BuildConnectionString()
        => $"Provider=SQLOLEDB;Data Source={_options.DataSource};Initial Catalog={_options.InitialCatalog};" +
           $"User ID={_options.UserId};Password={_options.Password};Connect Timeout={_options.ConnectTimeoutSeconds}";

    private string BuildInsertSql()
    {
        var columns = string.Join(", ",
            "[站点名称]", "[时间]", "[运行状态]", "[运行模式]",
            "[风机运行频率]", "[风机设定频率]", "[风机运行电流]",
            "[废气温度]", "[温度高报警设定]", "[压差量程上限]",
            "[进口压力]", "[出口压力]", "[箱体温度]",
            "[A相电压]", "[B相电压]", "[C相电压]",
            "[A相电流]", "[B相电流]", "[C相电流]",
            "[累计电能]", "[蜂鸣器]", "[急停]", "[系统运行]");

        return $"INSERT INTO [{_options.TableName}] ({columns}) VALUES (" +
               string.Join(", ", Enumerable.Repeat("?", 23)) + ")";
    }

    private void AddParameters(OleDbCommand cmd, ExhaustData data, DateTime archiveTime)
    {
        cmd.Parameters.AddWithValue("站点名称", GetDeviceName(data.StationId));
        cmd.Parameters.AddWithValue("时间", archiveTime);
        cmd.Parameters.AddWithValue("运行状态", GetRunState(data));
        cmd.Parameters.AddWithValue("运行模式", GetRunMode(data));
        cmd.Parameters.AddWithValue("风机运行频率", data.FanFrequency);
        cmd.Parameters.AddWithValue("风机设定频率", data.FanSetFrequency);
        cmd.Parameters.AddWithValue("风机运行电流", data.FanCurrent);
        cmd.Parameters.AddWithValue("废气温度", data.ExhaustTemperature);
        cmd.Parameters.AddWithValue("温度高报警设定", data.TemperatureHighAlarm);
        cmd.Parameters.AddWithValue("压差量程上限", data.PressureRangeMax);
        cmd.Parameters.AddWithValue("进口压力", data.InletPressure);
        cmd.Parameters.AddWithValue("出口压力", data.OutletPressure);
        cmd.Parameters.AddWithValue("箱体温度", data.BoxTemperature);
        cmd.Parameters.AddWithValue("A相电压", data.VoltageA);
        cmd.Parameters.AddWithValue("B相电压", data.VoltageB);
        cmd.Parameters.AddWithValue("C相电压", data.VoltageC);
        cmd.Parameters.AddWithValue("A相电流", data.CurrentA);
        cmd.Parameters.AddWithValue("B相电流", data.CurrentB);
        cmd.Parameters.AddWithValue("C相电流", data.CurrentC);
        // 累计电能是电表累计读数，掉电/清零/通讯干扰时设备会上传 0，
        // 若把 0 写进库，后续恢复真实读数时差值会被算成天文数字，
        // 因此 0 或负值一律写 NULL，统计时按“该时段无有效读数”处理
        cmd.Parameters.AddWithValue("累计电能",
            data.EnergyKwh > 0 ? data.EnergyKwh : (object)DBNull.Value);
        cmd.Parameters.AddWithValue("蜂鸣器", data.Buzzer);
        cmd.Parameters.AddWithValue("急停", data.EmergencyStop);
        cmd.Parameters.AddWithValue("系统运行", data.SystemRunning);
    }

    /// <summary>
    /// 确保目标表存在，不存在则按约定结构创建
    /// Id 为自增主键，站点名称作为第一个业务列
    /// </summary>
    private void EnsureTable()
    {
        if (_tableReady) return;

        lock (_initLock)
        {
            if (_tableReady) return;

            using var conn = new OleDbConnection(BuildConnectionString());
            conn.Open();

            using (var check = conn.CreateCommand())
            {
                check.CommandText = $"SELECT OBJECT_ID(N'{_options.TableName}', N'U')";
                var objId = check.ExecuteScalar();
                if (objId != null && objId != DBNull.Value)
                {
                    EnsureColumns(conn);
                    _tableReady = true;
                    return;
                }
            }

            using (var create = conn.CreateCommand())
            {
                create.CommandText = $@"
CREATE TABLE [{_options.TableName}] (
    [Id]            INT IDENTITY(1,1) NOT NULL PRIMARY KEY,
    [站点名称]       NVARCHAR(50)  NOT NULL,
    [时间]           DATETIME      NOT NULL,
    [运行状态]       NVARCHAR(20)  NULL,
    [运行模式]       NVARCHAR(20)  NULL,
    [风机运行频率]   FLOAT         NULL,
    [风机设定频率]   FLOAT         NULL,
    [风机运行电流]   FLOAT         NULL,
    [废气温度]       FLOAT         NULL,
    [温度高报警设定] FLOAT         NULL,
    [压差量程上限]   FLOAT         NULL,
    [进口压力]       FLOAT         NULL,
    [出口压力]       FLOAT         NULL,
    [箱体温度]       FLOAT         NULL,
    [A相电压]        FLOAT         NULL,
    [B相电压]        FLOAT         NULL,
    [C相电压]        FLOAT         NULL,
    [A相电流]        FLOAT         NULL,
    [B相电流]        FLOAT         NULL,
    [C相电流]        FLOAT         NULL,
    [累计电能]       FLOAT         NULL,
    [蜂鸣器]         BIT           NULL,
    [急停]           BIT           NULL,
    [系统运行]       BIT           NULL
)";
                create.ExecuteNonQuery();
            }

            _tableReady = true;
            _logger.LogInformation("已创建归档表 {Table}", _options.TableName);
        }
    }

    /// <summary>
    /// 表已存在时补齐新增列：点位表调整后（液位报警等旧列换成蜂鸣器/急停/系统运行），
    /// 现场老表结构缺少新列会导致插入失败，这里按列名逐个检查并补加
    /// </summary>
    private void EnsureColumns(OleDbConnection conn)
    {
        var required = new (string Name, string Type)[]
        {
            ("蜂鸣器", "BIT"),
            ("急停", "BIT"),
            ("系统运行", "BIT")
        };

        foreach (var (name, type) in required)
        {
            using var check = conn.CreateCommand();
            check.CommandText = $"SELECT COUNT(*) FROM INFORMATION_SCHEMA.COLUMNS " +
                                $"WHERE TABLE_NAME = '{_options.TableName}' AND COLUMN_NAME = '{name}'";
            var count = Convert.ToInt32(check.ExecuteScalar());
            if (count > 0) continue;

            using var alter = conn.CreateCommand();
            alter.CommandText = $"ALTER TABLE [{_options.TableName}] ADD [{name}] {type} NULL";
            alter.ExecuteNonQuery();
            _logger.LogInformation("归档表 {Table} 已补充列 {Column}", _options.TableName, name);
        }
    }
}