namespace DigitalTwin.Api.Models;

/// <summary>
/// 废气处理设备远程控制命令码
/// 与 PLC 侧约定一致：命令帧为 5 个 int 值 [99,99,99,命令码,站点号]，
/// 每个 int 占 2 字节（小端，低字节在前），整帧共 10 字节
/// PLC 收到后按命令码置位/复位对应状态位
/// </summary>
public static class ExhaustCommandCode
{
    /// <summary>固定帧头第 0~2 个 int，PLC 侧逐 int 比对 99</summary>
    public const byte HeaderValue = 99;

    /// <summary>故障复位（PLC 侧复位「报警复位」位）</summary>
    public const byte Reset = 99;

    /// <summary>一键启动（PLC 侧把「系统运行」置 1）</summary>
    public const byte Start = 100;

    /// <summary>一键停止（PLC 侧把「系统运行」置 0）</summary>
    public const byte Stop = 101;

    /// <summary>命令帧 int 个数：3 个固定头 + 1 个命令码 + 1 个站点号</summary>
    public const int IntCount = 5;

    /// <summary>命令帧字节数：5 个 int × 2 字节 = 10 字节</summary>
    public const int FrameLength = IntCount * 2;

    /// <summary>命令码 → 中文名称，用于日志与接口返回</summary>
    public static string GetName(byte code) => code switch
    {
        Reset => "故障复位",
        Start => "一键启动",
        Stop => "一键停止",
        _ => "未知命令"
    };
}

/// <summary>
/// 远程控制命令帧构造器
/// 帧格式：[99,99,99,命令码,站点号]，按 PLC 侧 int 数组解析，共 5 个 int / 10 字节
/// 说明：PLC 侧把收到的字节按 2 字节一个 int 解析，因此每个值必须写成
/// 2 字节小端整数（低字节在前），否则 PLC 会把数值放大 256 倍
/// </summary>
public static class ExhaustCommandFrame
{
    /// <summary>
    /// 构造控制命令帧
    /// </summary>
    /// <param name="commandCode">命令码：99=故障复位，100=一键启动，101=一键停止</param>
    /// <param name="stationId">站点编号（1~4）</param>
    public static byte[] Build(byte commandCode, byte stationId)
    {
        return new[]
        {
            ExhaustCommandCode.HeaderValue, (byte)0x00,
            ExhaustCommandCode.HeaderValue, (byte)0x00,
            ExhaustCommandCode.HeaderValue, (byte)0x00,
            commandCode, (byte)0x00,
            stationId, (byte)0x00
        };
    }

    /// <summary>命令帧转为十进制字符串（如 "99 99 99 100 2"），与 PLC 侧 int 数组直接对照</summary>
    public static string ToDisplay(byte[] frame) => string.Join(" ", ToIntValues(frame));

    /// <summary>命令帧转为十六进制字符串，便于日志排查</summary>
    public static string ToHex(byte[] frame) => string.Join(" ", frame.Select(b => b.ToString("X2")));

    /// <summary>命令帧按 2 字节小端还原为 int 数组，用于日志与自检</summary>
    public static int[] ToIntValues(byte[] frame)
    {
        var values = new int[frame.Length / 2];
        for (var i = 0; i < values.Length; i++)
            values[i] = frame[i * 2] | (frame[i * 2 + 1] << 8);
        return values;
    }
}