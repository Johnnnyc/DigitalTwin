namespace DigitalTwin.Api.Services;

/// <summary>
/// 废气处理设备数据
/// 由 37 个保持寄存器解析而来：前 36 个（72 字节 = 18 DW）为点位数据，
/// 第 37 个为站点编号（1~4，分别对应桥壳A/B、桥壳C、横梁、排气）。
/// 点位约定：Bool 集中在 2.0~3.2（报警复位、系统运行、急停、蜂鸣器等状态位），
/// Real 从 4.0 起每 4 字节一个，最后一个 Real 位于 68.0。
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

    /// <summary>蜂鸣器（2.0，true=报警蜂鸣中）</summary>
    public bool Buzzer { get; set; }

    /// <summary>报警复位（2.1，PLC 侧复位按钮位）</summary>
    public bool AlarmReset { get; set; }

    /// <summary>喷粉启停（2.2）</summary>
    public bool PowderRunning { get; set; }

    /// <summary>急停（2.3，true=急停按下）</summary>
    public bool EmergencyStop { get; set; }

    /// <summary>系统运行（2.4，一键启停的核心状态位）</summary>
    public bool SystemRunning { get; set; }

    /// <summary>
    /// 手自动原始位（2.5）：true=手动，false=自动（现场约定：该位为 0 时是自动模式）
    /// 保留原始位便于判断状态字是否上传，展示语义请用 <see cref="AutoMode"/>
    /// </summary>
    public bool ManualMode { get; set; }

    /// <summary>
    /// 运行模式（由 2.5 手自动位取反得到）：true=自动，false=手动
    /// </summary>
    public bool AutoMode => !ManualMode;

    /// <summary>截止阀（2.6）</summary>
    public bool CutOffValveOpen { get; set; }

    /// <summary>消防阀（2.7）</summary>
    public bool FireValveOpen { get; set; }

    /// <summary>风机运行（3.0）</summary>
    public bool FanRunning { get; set; }

    /// <summary>冷却风扇运行（3.1）</summary>
    public bool CoolingFanRunning { get; set; }

    /// <summary>排风扇运行（3.2）</summary>
    public bool ExhaustFanRunning { get; set; }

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

    /// <summary>
    /// 报警状态汇总：蜂鸣器响、急停按下任一成立即视为存在报警
    /// 与 PLC 侧联锁口径一致（报警复位要求「非系统运行 且 非急停 且 蜂鸣器」）
    /// </summary>
    public bool HasAlarm => Buzzer || EmergencyStop;

    /// <summary>
    /// 是否收到过任一状态位（byte2 / byte3）
    /// PLC 尚未上传状态字时这些位全为 0，据此区分「设备确实停机」与「状态位未上传」
    /// </summary>
    public bool HasAnyStatusBit =>
        Buzzer || AlarmReset || PowderRunning || EmergencyStop || SystemRunning ||
        ManualMode || CutOffValveOpen || FireValveOpen ||
        FanRunning || CoolingFanRunning || ExhaustFanRunning;

    /// <summary>
    /// 设备是否有运行读数（频率或电流大于 0），用于判断状态字是否缺失
    /// </summary>
    public bool HasRunReading => FanFrequency > 1 || FanCurrent > 1;

    /// <summary>
    /// 状态字缺失：一个状态位都没有，但设备明显在运行
    /// 说明 PLC 侧还没有上传 byte2 / byte3，此时无法做联锁预判，
    /// 过渡期直接放行命令，待 PLC 补齐状态字后自动恢复联锁校验
    /// </summary>
    public bool StatusBitsMissing => !HasAnyStatusBit && HasRunReading;

    /// <summary>
    /// 是否允许一键启动：PLC 侧要求「非系统运行 且 非急停 且 非蜂鸣器」
    /// </summary>
    public bool CanStart => !SystemRunning && !EmergencyStop && !Buzzer;

    /// <summary>
    /// 是否允许一键停止：PLC 侧要求「系统运行」为真
    /// </summary>
    public bool CanStop => SystemRunning;

    /// <summary>
    /// 是否允许故障复位：PLC 侧要求「非系统运行 且 非急停 且 蜂鸣器」
    /// </summary>
    public bool CanReset => !SystemRunning && !EmergencyStop && Buzzer;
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

        // 字节2：报警与系统状态位（2.0~2.7）
        bool buzzer = ReadBit(2, 0);
        bool alarmReset = ReadBit(2, 1);
        bool powderRunning = ReadBit(2, 2);
        bool emergencyStop = ReadBit(2, 3);
        bool systemRunning = ReadBit(2, 4);
        bool manualMode = ReadBit(2, 5);
        bool cutOffValveOpen = ReadBit(2, 6);
        bool fireValveOpen = ReadBit(2, 7);

        // 字节3：设备运行状态位（3.0~3.2）
        bool fanRunning = ReadBit(3, 0);
        bool coolingFanRunning = ReadBit(3, 1);
        bool exhaustFanRunning = ReadBit(3, 2);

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
            Buzzer = buzzer,
            AlarmReset = alarmReset,
            PowderRunning = powderRunning,
            EmergencyStop = emergencyStop,
            SystemRunning = systemRunning,
            ManualMode = manualMode,
            CutOffValveOpen = cutOffValveOpen,
            FireValveOpen = fireValveOpen,
            FanRunning = fanRunning,
            CoolingFanRunning = coolingFanRunning,
            ExhaustFanRunning = exhaustFanRunning,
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

    /// <summary>三相电压/电流的物理上限（V / A），任何一相超过该值都视为干扰帧</summary>
    public const double MaxPhaseElectricValue = 500;

    /// <summary>
    /// 累计电能合理上限（kWh）：风机满负荷约 100kWh/h，该值相当于连续运行上百年，超过即为异常读数
    /// </summary>
    public const double MaxEnergyKwh = 100_000_000;

    /// <summary>
    /// 逐点量程校验：过滤数值明显不合理的帧（通信干扰、字节错位、设备上电瞬时值等）
    /// 任一关键点位越界即整帧丢弃，绝不缓存、不入库，避免把天文数字写进归档表与历史曲线
    /// </summary>
    /// <param name="data">待校验帧</param>
    /// <param name="reason">校验失败原因，成功时为 null</param>
    public static bool ValidateRanges(ExhaustData data, out string? reason)
    {
        reason = null;

        if (data.SlaveId < 1 || data.SlaveId > 247)
        {
            reason = $"从站地址={data.SlaveId} 超出 Modbus 有效范围(1-247)";
            return false;
        }

        if (!IsFinite(data.ExhaustTemperature) || data.ExhaustTemperature < -20 || data.ExhaustTemperature > 120)
        {
            reason = $"废气温度 {data.ExhaustTemperature}℃ 超出合理范围(-20~120)";
            return false;
        }

        if (!IsFinite(data.FanFrequency) || data.FanFrequency < 0 || data.FanFrequency > 50)
        {
            reason = $"风机频率 {data.FanFrequency}Hz 超出合理范围(0~50)";
            return false;
        }

        if (!IsFinite(data.FanCurrent) || data.FanCurrent < 0 || data.FanCurrent > MaxPhaseElectricValue)
        {
            reason = $"风机电流 {data.FanCurrent}A 超出合理范围(0~{MaxPhaseElectricValue})";
            return false;
        }

        // 三相电压/电流：现场为 220V/380V 系统、电流百安级，
        // 任何一相超过 500 都只可能是干扰帧（实测出现过 451.3、76323784 这类错值）
        if (!IsValidPhase("A相电压", data.VoltageA, out reason)) return false;
        if (!IsValidPhase("B相电压", data.VoltageB, out reason)) return false;
        if (!IsValidPhase("C相电压", data.VoltageC, out reason)) return false;
        if (!IsValidPhase("A相电流", data.CurrentA, out reason)) return false;
        if (!IsValidPhase("B相电流", data.CurrentB, out reason)) return false;
        if (!IsValidPhase("C相电流", data.CurrentC, out reason)) return false;

        // 累计电能是电表累计读数，只允许非负且不超过合理上限
        if (!IsFinite(data.EnergyKwh) || data.EnergyKwh < 0 || data.EnergyKwh > MaxEnergyKwh)
        {
            reason = $"累计电能 {data.EnergyKwh}kWh 超出合理范围(0~{MaxEnergyKwh})";
            return false;
        }

        return true;
    }

    /// <summary>
    /// 数据合法性校验，过滤数值明显不合理的帧（通信干扰、设备上电瞬时值等）
    /// </summary>
    /// <param name="data">待校验帧</param>
    /// <param name="last">同一从站上一帧数据，用于跳变过滤；无历史传 null</param>
    /// <param name="reason">校验失败原因，成功时为 null</param>
    public static bool Validate(ExhaustData data, ExhaustData? last, out string? reason)
    {
        if (!ValidateRanges(data, out reason)) return false;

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

    /// <summary>三相电压/电流单点校验：必须为有限值且落在 0~500 之内</summary>
    private static bool IsValidPhase(string name, double value, out string? reason)
    {
        reason = null;

        if (!IsFinite(value) || value < 0 || value > MaxPhaseElectricValue)
        {
            reason = $"{name} {value} 超出合理范围(0~{MaxPhaseElectricValue})";
            return false;
        }

        return true;
    }

    /// <summary>是否为有限数值：NaN/Infinity 多由字节错位解析而来，必须排除</summary>
    private static bool IsFinite(double value) => !double.IsNaN(value) && !double.IsInfinity(value);
}