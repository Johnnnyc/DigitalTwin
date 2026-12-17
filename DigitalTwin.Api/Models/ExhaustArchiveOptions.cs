namespace DigitalTwin.Api.Models;

/// <summary>
/// 除尘数据归档配置（写入 SQL Server 车架线库的除尘数据表）
/// 对应 appsettings.json 中的 ExhaustArchive 节点
/// </summary>
public class ExhaustArchiveOptions
{
    /// <summary>是否启用归档写入，false 时完全不连接 SQL Server</summary>
    public bool Enabled { get; set; } = false;

    /// <summary>SQL Server 地址与端口</summary>
    public string DataSource { get; set; } = "10.57.77.234,1433";

    /// <summary>目标数据库名</summary>
    public string InitialCatalog { get; set; } = "车架线";

    /// <summary>登录用户名</summary>
    public string UserId { get; set; } = "sa";

    /// <summary>登录密码</summary>
    public string Password { get; set; } = "";

    /// <summary>目标表名</summary>
    public string TableName { get; set; } = "除尘数据";

    /// <summary>归档间隔（分钟），默认 5 分钟</summary>
    public int IntervalMinutes { get; set; } = 5;

    /// <summary>
    /// 在线判定时长（分钟）：最近该时长内收到过数据的站点才算在线，
    /// 离线站点不写入归档表，避免把停机或断线时的陈旧数据写进库
    /// </summary>
    public int OnlineTimeoutMinutes { get; set; } = 2;

    /// <summary>
    /// 运行电流阈值（A）：运行电流大于该值即判定为运行中，
    /// 用于现场运行位未置位但设备实际已在运行的场景
    /// </summary>
    public double RunCurrentThreshold { get; set; } = 50;

    /// <summary>
    /// 每小时耗电上限（kWh）：电能统计时单个小时桶超过该值视为异常读数并过滤，
    /// 日/月模式按桶时长等比放大（日桶=该值×24，月桶=该值×当月小时数）。
    /// 现场风机满负荷约 100kWh/h，取 500 作为宽松上限
    /// </summary>
    public double MaxHourlyEnergyKwh { get; set; } = 500;

    /// <summary>连接超时（秒）</summary>
    public int ConnectTimeoutSeconds { get; set; } = 15;
}