namespace DigitalTwin.Api.Services;

/// <summary>
/// 废气处理设备数据/// 由 37 个保持寄存器解析而来：前 36 个（72 字节 = 18 DW）为点位数据，
/// 第 37 个为站点编号（1~4，分别对应桥壳A/B、桥壳C、横梁、排气）。
/// 点位约定：Bool 连续排布在 0.0~2.0，Real 从 4.0 起每 4 字节一个，最后一个 Real 位于 68.0。
/// 该模型被独立 Modbus TCP 通道与 Modbus RTU 串口通道共用，
/// 保证无论数据来源如何，上层业务与前端看到的数据结构完全一致。
/// </summary>
public class ExhaustData
{
    /// <summary>从站地址（Modbus 单元标识）</summary>
    public byte SlaveId { get; set; }

    /// <summary>
    /// 站点编号（第 37 个寄存器）：1=桥壳A/B，2=桥壳C，3=横梁，4=排气
    /// 0 表示设备未回传该点或读取失败
    /// </summary>
    public int StationId { get; set; }

    /// <summary>站点名称，由站点编号映射而来，便于日志与页面显示</summary>
    public string StationName => ExhaustStations.GetName(StationId);

    /// <summary>是否远程模式（0.0，true=远程，false=就地）</summary>
    public bool IsRemoteMode { get; set; }

    /// <summary>是否自动模式（0.1，true=自动，false=手动）</summary>
    public bool IsAutoMode { get; set; }

    /// <summary>就地·风机运行（0.2）</summary>
    public bool FanRunningLocal { get; set; }

    /// <summary>就地·风机停止（0.3）</summary>
    public bool FanStoppedLocal { get; set; }

    /// <summary>就地·水泵运行（0.4）</summary>
    public bool PumpRunningLocal { get; set; }

    /// <summary>就地·水泵停止（0.5）</summary>
    public bool PumpStoppedLocal { get; set; }

    /// <summary>就地·排风扇运行（0.6）</summary>
    public bool RoomFanRunningLocal { get; set; }

    /// <summary>就地·排风扇停止（0.7）</summary>
    public bool RoomFanStoppedLocal { get; set; }

    /// <summary>远程·风机运行（1.0）</summary>
    public bool FanRunningRemote { get; set; }

    /// <summary>远程·风机停止（1.1）</summary>
    public bool FanStoppedRemote { get; set; }

    /// <summary>远程·水泵运行（1.2）</summary>
    public bool PumpRunningRemote { get; set; }

    /// <summary>远程·水泵停止（1.3）</summary>
    public bool PumpStoppedRemote { get; set; }

    /// <summary>远程·排风扇运行（1.4）</summary>
    public bool RoomFanRunningRemote { get; set; }

    /// <summary>远程·排风扇停止（1.5）</summary>
    public bool RoomFanStoppedRemote { get; set; }

    /// <summary>压差报警是否启用（1.6）</summary>
    public bool PressureAlarmEnabled { get; set; }

    /// <summary>温度报警是否启用（1.7）</summary>
    public bool TemperatureAlarmEnabled { get; set; }

    /// <summary>液位是否报警（2.0）</summary>
    public bool LevelAlarm { get; set; }

    /// <summary>风机是否运行（就地或远程任一成立）</summary>
    public bool FanRunning { get; set; }

    /// <summary>风机是否停止（就地或远程任一成立）</summary>
    public bool FanStopped { get; set; }

    /// <summary>水泵是否运行（就地或远程任一成立）</summary>
    public bool PumpRunning { get; set; }

    /// <summary>水泵是否停止（就地或远程任一成立）</summary>
    public bool PumpStopped { get; set; }

    /// <summary>排风扇是否运行（就地或远程任一成立）</summary>
    public bool RoomFanRunning { get; set; }

    /// <summary>排风扇是否停止（就地或远程任一成立）</summary>
    public bool RoomFanStopped { get; set; }

    /// <summary>压差量程上限（Pa，4.0）</summary>
    public double PressureRangeMax { get; set; }

    /// <summary>废气温度（℃，8.0），页面核心参数“废气温度”来源</summary>
    public double ExhaustTemperature { get; set; }

    /// <summary>温度高报警设定值（℃，12.0）</summary>
    public double TemperatureHighAlarm { get; set; }

    /// <summary>风机频率设定值（Hz，16.0），页面核心参数“设定频率”来源</summary>
    public double FanSetFrequency { get; set; }

    /// <summary>风机运行频率（Hz，20.0），页面核心参数“风机频率”来源</summary>
    public double FanFrequency { get; set; }

    /// <summary>风机运行电流（A，24.0），页面核心参数“电流”来源</summary>
    public double FanCurrent { get; set; }

    /// <summary>风机频率远程设定值（Hz，28.0）</summary>
    public double FanRemoteSetFrequency { get; set; }

    /// <summary>A 相电压（V，32.0）</summary>
    public double VoltageA { get; set; }

    /// <summary>B 相电压（V，36.0）</summary>
    public double VoltageB { get; set; }

    /// <summary>C 相电压（V，40.0）</summary>
    public double VoltageC { get; set; }

    /// <summary>A 相电流（A，44.0）</summary>
    public double CurrentA { get; set; }

    /// <summary>B 相电流（A，48.0）</summary>
    public double CurrentB { get; set; }

    /// <summary>C 相电流（A，52.0）</summary>
    public double CurrentC { get; set; }

    /// <summary>累计电能（kWh，56.0），设备直接上传的电能累计值</summary>
    public double EnergyKwh { get; set; }

    /// <summary>进口压力（60.0，Real 类型）</summary>
    public double InletPressure { get; set; }

    /// <summary>出口压力（64.0，Real 类型）</summary>
    public double OutletPressure { get; set; }

    /// <summary>箱体温度（℃，68.0，Real 类型）</summary>
    public double BoxTemperature { get; set; }

    /// <summary>原始 72 字节寄存器数据映像（18 DW），用于前端 DW 表逐点显示</summary>
    public byte[] RawData { get; set; } = Array.Empty<byte>();

    /// <summary>数据接收时间</summary>
    public DateTime Timestamp { get; set; }

    /// <summary>
    /// 转换为设备参数字典，键名与废气处理设备种子数据中的参数名保持一致
    /// </summary>
    public Dictionary<string, double> ToParameterValues()
    {
        return new Dictionary<string, double>
        {
            { "风机运行频率", FanFrequency },
            { "风机设定频率", FanSetFrequency },
            { "风机运行电流", FanCurrent },
            { "废气温度", ExhaustTemperature },
            { "累计电能", EnergyKwh },
            { "压差量程上限", PressureRangeMax },
            { "温度高报警设定", TemperatureHighAlarm },
            { "A相电压", VoltageA },
            { "B相电压", VoltageB },
            { "C相电压", VoltageC },
            { "A相电流", CurrentA },
            { "B相电流", CurrentB },
            { "C相电流", CurrentC },
            { "进口压力", InletPressure },
            { "出口压力", OutletPressure },
            { "箱体温度", BoxTemperature }
        };
    }
}

/// <summary>
/// 除尘站点编号与名称的对应关系
/// 站点编号来自第 37 个寄存器，用于把同一 TCP 连接下轮询到的多台设备路由到对应页面
/// </summary>
public static class ExhaustStations
{
    /// <summary>桥壳A/B 除尘</summary>
    public const int QiaoKeAB = 1;

    /// <summary>桥壳C 除尘</summary>
    public const int QiaoKeC = 2;

    /// <summary>横梁除尘</summary>
    public const int HengLiang = 3;

    /// <summary>排气除尘</summary>
    public const int PaiQi = 4;

    /// <summary>站点编号 → 站点名称，未知编号返回“未知站点”</summary>
    public static string GetName(int stationId) => stationId switch
    {
        QiaoKeAB => "桥壳A/B",
        QiaoKeC => "桥壳C",
        HengLiang => "横梁",
        PaiQi => "排气",
        _ => "未知站点"
    };

    /// <summary>站点编号是否在有效范围内</summary>
    public static bool IsValid(int stationId) => stationId >= QiaoKeAB && stationId <= PaiQi;
}

/// <summary>
/// 废气处理设备寄存器映像解析器
/// 只做纯字节解析与合法性校验，不关心数据来自 Modbus TCP 还是 Modbus RTU，
/// 两种通道拿到寄存器数据区后都调用这里，保证解析结果完全一致。
/// 数据区按“西门子式 DW”排布：1 DW = 4 字节，DW_n 的起始字节偏移 = n * 4，
/// 数值一律大端（高字节在前），与西门子 PLC 内存字节序一致。
/// </summary>
public static class ExhaustFrameParser
{
    /// <summary>点位数据区长度：18 DW × 4 字节 = 72 字节（前 36 个寄存器）</summary>
    public const int DataLength = 72;

    /// <summary>寄存器总数：前 36 个为点位数据（18 DW），第 37 个为站点编号</summary>
    public const int RegisterCount = 37;

    /// <summary>站点编号在寄存器映像中的字节偏移：36 × 2 = 72</summary>
    public const int StationOffset = 72;

    /// <summary>
    /// 解析寄存器映像
    /// </summary>
    /// <param name="data">寄存器字节区（至少 RegisterCount × 2 字节，前 72 字节为点位数据）</param>
    /// <param name="slaveId">从站地址/单元标识</param>
    public static ExhaustData? Parse(byte[] data, byte slaveId)
    {
        if (data == null || data.Length < RegisterCount * 2)
            return null;

        // 读取 4 字节 IEEE754 浮点数（Real 类型），对应 DW 中的 Float
        float ReadReal(int byteOffset)
        {
            if (byteOffset + 4 > data.Length) return 0f;
            uint raw = (uint)((data[byteOffset] << 24) | (data[byteOffset + 1] << 16) |
                              (data[byteOffset + 2] << 8) | data[byteOffset + 3]);
            return BitConverter.ToSingle(BitConverter.GetBytes(raw), 0);
        }

        // 读取单字节中的某一位（Bool），bitNo 从 0 开始（0 为最低位）
        bool ReadBit(int byteOffset, int bitNo)
        {
            if (byteOffset >= data.Length) return false;
            return ((data[byteOffset] >> bitNo) & 0x01) == 1;
        }

        // 第 37 个寄存器：站点编号（1~4），大端 16 位无符号
        int stationId = (data[StationOffset] << 8) | data[StationOffset + 1];

        // 字节0：模式与就地侧启停位（0.0~0.7）
        bool isRemoteMode = ReadBit(0, 0);
        bool isAutoMode = ReadBit(0, 1);
        bool fanRunningLocal = ReadBit(0, 2);
        bool fanStoppedLocal = ReadBit(0, 3);
        bool pumpRunningLocal = ReadBit(0, 4);
        bool pumpStoppedLocal = ReadBit(0, 5);
        bool roomFanRunningLocal = ReadBit(0, 6);
        bool roomFanStoppedLocal = ReadBit(0, 7);

        // 字节1：远程侧启停位与报警使能位（1.0~1.7）
        bool fanRunningRemote = ReadBit(1, 0);
        bool fanStoppedRemote = ReadBit(1, 1);
        bool pumpRunningRemote = ReadBit(1, 2);
        bool pumpStoppedRemote = ReadBit(1, 3);
        bool roomFanRunningRemote = ReadBit(1, 4);
        bool roomFanStoppedRemote = ReadBit(1, 5);
        bool pressureAlarmEnabled = ReadBit(1, 6);
        bool tempAlarmEnabled = ReadBit(1, 7);

        // 字节2：液位报警（2.0）
        bool levelAlarm = ReadBit(2, 0);

        // 聚合状态：就地或远程任一侧成立即为真，与页面显示口径保持一致
        bool fanRunning = fanRunningLocal || fanRunningRemote;
        bool fanStopped = fanStoppedLocal || fanStoppedRemote;
        bool pumpRunning = pumpRunningLocal || pumpRunningRemote;
        bool pumpStopped = pumpStoppedLocal || pumpStoppedRemote;
        bool roomFanRunning = roomFanRunningLocal || roomFanRunningRemote;
        bool roomFanStopped = roomFanStoppedLocal || roomFanStoppedRemote;

        // Real 类型点位：4/8/12/16/20/24/28 与 32/36/40/44/48/52/56/60/64/68
        float pressureRangeMax = ReadReal(4);
        float exhaustTemperature = ReadReal(8);
        float temperatureHighAlarm = ReadReal(12);
        float fanSetFrequency = ReadReal(16);
        float fanFrequency = ReadReal(20);
        float fanCurrent = ReadReal(24);
        float fanRemoteSetFrequency = ReadReal(28);
        float voltageA = ReadReal(32);
        float voltageB = ReadReal(36);
        float voltageC = ReadReal(40);
        float currentA = ReadReal(44);
        float currentB = ReadReal(48);
        float currentC = ReadReal(52);
        float energyKwh = ReadReal(56);
        float inletPressure = ReadReal(60);
        float outletPressure = ReadReal(64);
        float boxTemperature = ReadReal(68);

        return new ExhaustData
        {
            SlaveId = slaveId,
            StationId = stationId,
            IsRemoteMode = isRemoteMode,
            IsAutoMode = isAutoMode,
            FanRunningLocal = fanRunningLocal,
            FanStoppedLocal = fanStoppedLocal,
            PumpRunningLocal = pumpRunningLocal,
            PumpStoppedLocal = pumpStoppedLocal,
            RoomFanRunningLocal = roomFanRunningLocal,
            RoomFanStoppedLocal = roomFanStoppedLocal,
            FanRunningRemote = fanRunningRemote,
            FanStoppedRemote = fanStoppedRemote,
            PumpRunningRemote = pumpRunningRemote,
            PumpStoppedRemote = pumpStoppedRemote,
            RoomFanRunningRemote = roomFanRunningRemote,
            RoomFanStoppedRemote = roomFanStoppedRemote,
            FanRunning = fanRunning,
            FanStopped = fanStopped,
            PumpRunning = pumpRunning,
            PumpStopped = pumpStopped,
            RoomFanRunning = roomFanRunning,
            RoomFanStopped = roomFanStopped,
            PressureAlarmEnabled = pressureAlarmEnabled,
            TemperatureAlarmEnabled = tempAlarmEnabled,
            LevelAlarm = levelAlarm,
            PressureRangeMax = Math.Round(pressureRangeMax, 1),
            ExhaustTemperature = Math.Round(exhaustTemperature, 1),
            TemperatureHighAlarm = Math.Round(temperatureHighAlarm, 1),
            FanSetFrequency = Math.Round(fanSetFrequency, 1),
            FanFrequency = Math.Round(fanFrequency, 1),
            FanCurrent = Math.Round(fanCurrent, 2),
            FanRemoteSetFrequency = Math.Round(fanRemoteSetFrequency, 1),
            VoltageA = Math.Round(voltageA, 1),
            VoltageB = Math.Round(voltageB, 1),
            VoltageC = Math.Round(voltageC, 1),
            CurrentA = Math.Round(currentA, 2),
            CurrentB = Math.Round(currentB, 2),
            CurrentC = Math.Round(currentC, 2),
            EnergyKwh = Math.Round(energyKwh, 2),
            InletPressure = Math.Round(inletPressure, 1),
            OutletPressure = Math.Round(outletPressure, 1),
            BoxTemperature = Math.Round(boxTemperature, 1),
            RawData = data.Take(DataLength).ToArray(),
            Timestamp = DateTime.UtcNow
        };
    }

    /// <summary>
    /// 数据合法性校验，过滤数值明显不合理的帧（通信干扰、设备上电瞬时值等）
    /// </summary>
    /// <param name="data">待校验帧</param>
    /// <param name="last">同一从站上一帧数据，用于跳变过滤；无历史传 null</param>
    /// <param name="reason">校验失败原因，成功时为 null</param>
    public static bool Validate(ExhaustData data, ExhaustData? last, out string? reason)
    {
        reason = null;

        if (data.SlaveId < 1 || data.SlaveId > 247)
        {
            reason = $"从站地址={data.SlaveId} 超出 Modbus 有效范围(1-247)";
            return false;
        }

        if (data.ExhaustTemperature < -20 || data.ExhaustTemperature > 120)
        {
            reason = $"废气温度 {data.ExhaustTemperature}℃ 超出合理范围(-20~120)";
            return false;
        }

        if (data.FanFrequency < 0 || data.FanFrequency > 50)
        {
            reason = $"风机频率 {data.FanFrequency}Hz 超出合理范围(0~50)";
            return false;
        }

        if (data.FanCurrent < 0 || data.FanCurrent > 500)
        {
            reason = $"风机电流 {data.FanCurrent}A 超出合理范围(0~500)";
            return false;
        }

        if (last != null)
        {
            double deltaTemp = Math.Abs(data.ExhaustTemperature - last.ExhaustTemperature);
            if (deltaTemp > 30)
            {
                reason = $"废气温度变化 {deltaTemp}℃ (上一次={last.ExhaustTemperature}℃，当前={data.ExhaustTemperature}℃)";
                return false;
            }
        }

        return true;
    }
}