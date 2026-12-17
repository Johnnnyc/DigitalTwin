namespace DigitalTwin.Api.Models;

/// <summary>
/// 废气处理设备独立 Modbus TCP 通道配置
/// 对应 appsettings.json 中的 ExhaustTcp 节点
/// </summary>
public class ExhaustTcpOptions
{
    /// <summary>PLC 的 IP 地址</summary>
    public string Ip { get; set; } = "192.168.4.13";

    /// <summary>Modbus TCP 端口，标准 502</summary>
    public int Port { get; set; } = 502;

    /// <summary>默认单元标识（站号），Stations 未配置时使用</summary>
    public int Station { get; set; } = 2;

    /// <summary>
    /// 需要轮询的单元标识（站号）列表，1~4 分别对应桥壳A/B、桥壳C、横梁、排气
    /// 为空时退化为只轮询 Station
    /// </summary>
    public int[] Stations { get; set; } = new[] { 1, 2, 3, 4 };

    /// <summary>起始寄存器地址，点位表从 DW0 开始，因此为 0</summary>
    public int RegisterStart { get; set; } = 0;

    /// <summary>
    /// 读取的寄存器数量：37 个 int，前 36 个为点位数据（72 字节 = 18 DW），
    /// 第 37 个为站点编号（1~4）
    /// </summary>
    public int RegisterCount { get; set; } = 37;

    /// <summary>连接超时（毫秒）</summary>
    public int ConnectTimeoutMs { get; set; } = 3000;

    /// <summary>
    /// 控制命令最小下发间隔（秒）
    /// PLC 每 8 秒才读取一次接收区，间隔内无论点击多少次都只下发一帧，
    /// 避免多帧堆在缓冲区被一次性读走导致解析窗口错位
    /// </summary>
    public int CommandIntervalSeconds { get; set; } = 8;

    /// <summary>单次读取超时（毫秒）</summary>
    public int ReceiveTimeoutMs { get; set; } = 3000;

    /// <summary>连接失败后的退避间隔（秒），避免每轮采集都做一次完整超时等待</summary>
    public int RetryIntervalSeconds { get; set; } = 15;

    /// <summary>连续失败达到该次数后，该站点进入长退避</summary>
    public int FailCountBeforeBackoff { get; set; } = 3;

    /// <summary>长退避间隔（秒），用于现场未接入的站点，避免每轮都等满超时</summary>
    public int LongBackoffSeconds { get; set; } = 60;

    /// <summary>
    /// 实际生效的轮询站号列表：Stations 有效则用 Stations，否则用 Station
    /// </summary>
    public byte[] GetEffectiveStations()
    {
        var list = (Stations ?? Array.Empty<int>())
            .Where(s => s >= 1 && s <= 247)
            .Distinct()
            .ToList();

        if (list.Count == 0 && Station >= 1 && Station <= 247)
            list.Add(Station);

        return list.Select(s => (byte)s).ToArray();
    }
}