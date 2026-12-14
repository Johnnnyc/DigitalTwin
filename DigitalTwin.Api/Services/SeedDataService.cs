using DigitalTwin.Api.Data;
using DigitalTwin.Api.Models;
using Microsoft.EntityFrameworkCore;

namespace DigitalTwin.Api.Services;

public class SeedDataService
{
    // 废气处理设备独立 Modbus TCP 通道的默认连接参数，实际值由 appsettings.json 的 ExhaustTcp 节点覆盖
    private const string DefaultExhaustTcpIp = "192.168.4.13";
    private const int DefaultExhaustTcpPort = 502;

    /// <summary>
    /// 四台除尘设备的定义：站点编号（第 37 个寄存器回传值）→ 设备编码/名称/安装位置
    /// 站点编号同时作为设备的 SlaveId，采集时按它把帧路由到对应设备
    /// </summary>
    private static readonly (int StationId, string Code, string Name, string Location)[] ExhaustStations =
    {
        (1, "EXH-1", "桥壳A/B除尘", "桥壳A/B线"),
        (2, "EXH-2", "桥壳C除尘",   "桥壳C线"),
        (3, "EXH-3", "横梁除尘",    "横梁线"),
        (4, "EXH-4", "排气除尘",    "排气段")
    };

    public static async Task InitializeAsync(AppDbContext db, IConfiguration? configuration = null)
    {
        await CleanupLegacyDevicesAsync(db);
        await InitializeWeldingStationsAsync(db);
        await InitializeTemperatureHumiditySensorAsync(db);
        await InitializeExhaustDevicesAsync(db, configuration);
    }

    private static async Task CleanupLegacyDevicesAsync(AppDbContext db)
    {
        var validTHCodes = new HashSet<string> { "TH-1", "TH-2", "TH-3", "TH-4", "TH-5", "TH-6", "TH-7", "TH-8", "TH-9", "TH-10", "TH-18", "TH-20", "TH-S-01" };
        var validExhaustCodes = new HashSet<string>(ExhaustStations.Select(s => s.Code));

        var allDevices = await db.Devices.ToListAsync();
        var legacyDevices = allDevices
            .Where(d =>
            {
                if (d.Type == "温湿度传感器")
                    return d.Code != "TH-S-01";

                if (d.Type == "焊接工位")
                    return !validTHCodes.Contains(d.Code ?? "") || (d.Location ?? "").Contains("车间");

                // 除尘设备固定为四台，编码不在新集合内的历史设备一律清理
                if (d.Type == "废气处理设备")
                    return !validExhaustCodes.Contains(d.Code ?? "");

                return true;
            })
            .ToList();

        if (legacyDevices.Count > 0)
        {
            db.Devices.RemoveRange(legacyDevices);
            await db.SaveChangesAsync();
        }
    }

    private static async Task InitializeWeldingStationsAsync(AppDbContext db)
    {
        var existingCodes = await db.Devices
            .Where(d => d.Type == "焊接工位")
            .Select(d => d.Code)
            .ToListAsync();

        var devices = new[]
        {
            new { Name = "凸焊1单元",  Code = "TH-1",  Location = "凸焊线", SlaveId = (byte)1 },
            new { Name = "凸焊2单元",  Code = "TH-2",  Location = "凸焊线", SlaveId = (byte)2 },
            new { Name = "凸焊3单元",  Code = "TH-3",  Location = "凸焊线", SlaveId = (byte)3 },
            new { Name = "凸焊4单元",  Code = "TH-4",  Location = "凸焊线", SlaveId = (byte)4 },
            new { Name = "凸焊5单元",  Code = "TH-5",  Location = "凸焊线", SlaveId = (byte)5 },
            new { Name = "凸焊6单元",  Code = "TH-6",  Location = "凸焊线", SlaveId = (byte)6 },
            new { Name = "凸焊7单元",  Code = "TH-7",  Location = "凸焊线", SlaveId = (byte)7 },
            new { Name = "凸焊8单元",  Code = "TH-8",  Location = "凸焊线", SlaveId = (byte)8 },
            new { Name = "凸焊9单元",  Code = "TH-9",  Location = "凸焊线", SlaveId = (byte)9 },
            new { Name = "凸焊10单元", Code = "TH-10", Location = "凸焊线", SlaveId = (byte)10 },
            new { Name = "凸焊18单元", Code = "TH-18", Location = "凸焊线", SlaveId = (byte)18 },
            new { Name = "凸焊20单元", Code = "TH-20", Location = "凸焊线", SlaveId = (byte)20 }
        };

        foreach (var item in devices)
        {
            if (existingCodes.Contains(item.Code))
                continue;

            var device = new Device
            {
                Id = Guid.NewGuid(),
                Name = item.Name,
                Code = item.Code,
                Type = "焊接工位",
                Location = item.Location,
                Status = DeviceStatus.Running,
                Protocol = PlcProtocol.ModbusRtu,
                IpAddress = "",
                Port = 0,
                SlaveId = item.SlaveId,
                SerialPort = "COM3",
                BaudRate = 9600,
                DataBits = 8,
                StopBits = StopBitsType.One,
                Parity = ParityType.None,
                CreatedAt = DateTime.UtcNow,
                LastUpdated = DateTime.UtcNow
            };

            device.Parameters.Add(new DeviceParameter
            {
                Id = Guid.NewGuid(),
                DeviceId = device.Id,
                Name = $"站点{item.SlaveId}_班产计数",
                Unit = "件",
                MinThreshold = 0,
                MaxThreshold = 1000,
                EnableAlarm = false,
                RegisterAddress = "",
                RegisterType = ModbusRegisterType.HoldingRegister,
                DataType = PlcDataType.UInt16,
                LastUpdated = DateTime.UtcNow
            });

            device.Parameters.Add(new DeviceParameter
            {
                Id = Guid.NewGuid(),
                DeviceId = device.Id,
                Name = $"站点{item.SlaveId}_总产计数",
                Unit = "件",
                MinThreshold = 0,
                MaxThreshold = 99999,
                EnableAlarm = false,
                RegisterAddress = "",
                RegisterType = ModbusRegisterType.HoldingRegister,
                DataType = PlcDataType.UInt16,
                LastUpdated = DateTime.UtcNow
            });

            device.Parameters.Add(new DeviceParameter
            {
                Id = Guid.NewGuid(),
                DeviceId = device.Id,
                Name = $"站点{item.SlaveId}_更换电极计数",
                Unit = "次",
                MinThreshold = 0,
                MaxThreshold = 500,
                EnableAlarm = true,
                RegisterAddress = "",
                RegisterType = ModbusRegisterType.HoldingRegister,
                DataType = PlcDataType.UInt16,
                LastUpdated = DateTime.UtcNow
            });

            device.Parameters.Add(new DeviceParameter
            {
                Id = Guid.NewGuid(),
                DeviceId = device.Id,
                Name = $"站点{item.SlaveId}_定位销计数",
                Unit = "次",
                MinThreshold = 0,
                MaxThreshold = 10000,
                EnableAlarm = false,
                RegisterAddress = "",
                RegisterType = ModbusRegisterType.HoldingRegister,
                DataType = PlcDataType.UInt16,
                LastUpdated = DateTime.UtcNow
            });

            device.Parameters.Add(new DeviceParameter
            {
                Id = Guid.NewGuid(),
                DeviceId = device.Id,
                Name = $"站点{item.SlaveId}_焊点计数",
                Unit = "点",
                MinThreshold = 0,
                MaxThreshold = 99999,
                EnableAlarm = false,
                RegisterAddress = "",
                RegisterType = ModbusRegisterType.HoldingRegister,
                DataType = PlcDataType.UInt16,
                LastUpdated = DateTime.UtcNow
            });

            db.Devices.Add(device);
        }

        await db.SaveChangesAsync();
    }

    private static async Task InitializeTemperatureHumiditySensorAsync(AppDbContext db)
    {
        var existing = await db.Devices
            .FirstOrDefaultAsync(d => d.Code == "THS-F1");

        if (existing != null)
            return;

        var device = new Device
        {
            Id = Guid.NewGuid(),
            Name = "温湿度传感器 F1",
            Code = "THS-F1",
            Type = "温湿度传感器",
            Location = "车间环境",
            Status = DeviceStatus.Running,
            Protocol = PlcProtocol.ModbusRtu,
            IpAddress = "",
            Port = 0,
            SlaveId = 1,
            SerialPort = "COM3",
            BaudRate = 9600,
            DataBits = 8,
            StopBits = StopBitsType.One,
            Parity = ParityType.None,
            CreatedAt = DateTime.UtcNow,
            LastUpdated = DateTime.UtcNow
        };

        device.Parameters.Add(new DeviceParameter
        {
            Id = Guid.NewGuid(),
            DeviceId = device.Id,
            Name = "站点1_温度",
            Unit = "°C",
            MinThreshold = -10,
            MaxThreshold = 50,
            EnableAlarm = true,
            RegisterAddress = "",
            RegisterType = ModbusRegisterType.HoldingRegister,
            DataType = PlcDataType.Float32,
            LastUpdated = DateTime.UtcNow
        });

        device.Parameters.Add(new DeviceParameter
        {
            Id = Guid.NewGuid(),
            DeviceId = device.Id,
            Name = "站点1_湿度",
            Unit = "%RH",
            MinThreshold = 20,
            MaxThreshold = 80,
            EnableAlarm = true,
            RegisterAddress = "",
            RegisterType = ModbusRegisterType.HoldingRegister,
            DataType = PlcDataType.Float32,
            LastUpdated = DateTime.UtcNow
        });

        db.Devices.Add(device);
        await db.SaveChangesAsync();
    }

    /// <summary>
    /// 初始化四台除尘设备
    /// 说明：四台设备共用一条独立 Modbus TCP 连接，按站号 1~4 轮询，
    ///       设备回传的第 37 个寄存器即站点编号，与这里的 SlaveId 一一对应，
    ///       因此每台设备的 SlaveId 就是站点编号，采集时据此把数据路由到对应设备。
    ///       数据区按 18 DW（72 字节）组织，参数名与 ExhaustFrameParser 的映射保持一致。
    /// </summary>
    private static async Task InitializeExhaustDevicesAsync(AppDbContext db, IConfiguration? configuration)
    {
        var exhaustIp = configuration?["ExhaustTcp:Ip"] ?? DefaultExhaustTcpIp;
        var exhaustPort = configuration?.GetValue<int?>("ExhaustTcp:Port") ?? DefaultExhaustTcpPort;

        foreach (var station in ExhaustStations)
        {
            var existing = await db.Devices
                .Include(d => d.Parameters)
                .FirstOrDefaultAsync(d => d.Code == station.Code);

            if (existing != null)
            {
                await SyncExhaustDeviceAsync(db, existing, station.StationId, exhaustIp, exhaustPort);
                continue;
            }

            var device = BuildExhaustDevice(station.StationId, station.Code, station.Name, station.Location, exhaustIp, exhaustPort);
            db.Devices.Add(device);
        }

        await db.SaveChangesAsync();
    }

    /// <summary>
    /// 已存在的除尘设备同步为最新配置：TCP 通道参数、站点编号（SlaveId）与点位地址
    /// </summary>
    private static async Task SyncExhaustDeviceAsync(AppDbContext db, Device existing, int stationId, string exhaustIp, int exhaustPort)
    {
        bool changed = false;

        if (existing.Protocol != PlcProtocol.ModbusTcp)
        {
            existing.Protocol = PlcProtocol.ModbusTcp;
            changed = true;
        }
        if (existing.IpAddress != exhaustIp)
        {
            existing.IpAddress = exhaustIp;
            changed = true;
        }
        if (existing.Port != exhaustPort)
        {
            existing.Port = exhaustPort;
            changed = true;
        }
        if (existing.SlaveId != (byte)stationId)
        {
            existing.SlaveId = (byte)stationId;
            changed = true;
        }
        if (existing.SerialPort != "")
        {
            existing.SerialPort = "";
            changed = true;
        }

        // 点位表已按 36 寄存器/72 字节点位数据重排，同步更新已存参数地址，避免沿用旧偏移读错数据
        var layoutAddresses = new Dictionary<string, string>
        {
            { "风机运行频率", "20.0" },
            { "风机设定频率", "16.0" },
            { "风机运行电流", "24.0" },
            { "废气温度", "8.0" },
            { "累计电能", "56.0" },
            { "压差量程上限", "4.0" },
            { "温度高报警设定", "12.0" },
            { "A相电压", "32.0" },
            { "B相电压", "36.0" },
            { "C相电压", "40.0" },
            { "A相电流", "44.0" },
            { "B相电流", "48.0" },
            { "C相电流", "52.0" },
            { "进口压力", "60.0" },
            { "出口压力", "64.0" },
            { "箱体温度", "68.0" }
        };

        // 旧版本按 100A 设定电流类报警上限，现场风机电流实测 160~170A，统一放宽到 500A
        var layoutMaxThresholds = new Dictionary<string, double>
        {
            { "风机运行电流", 500 },
            { "A相电流", 500 },
            { "B相电流", 500 },
            { "C相电流", 500 },
            { "累计电能", 9999999 }
        };

        // 废气温度停机工况实测为负值，下限与解析器校验范围（-20℃）保持一致
        var layoutMinThresholds = new Dictionary<string, double>
        {
            { "废气温度", -20 }
        };

        foreach (var param in existing.Parameters)
        {
            // 旧版本把 DW14 误认为有功功率，实际设备上传的是电能累计值，这里同步改名
            if (param.Name == "有功功率")
            {
                param.Name = "累计电能";
                param.Unit = "kWh";
                param.MaxThreshold = 999999;
                param.EnableAlarm = false;
                changed = true;
            }

            // 现场风机电流实测 160~170A，旧阈值 100A 会把整帧判为异常，这里统一放宽到 500A
            if (layoutMaxThresholds.TryGetValue(param.Name, out var maxThreshold) && param.MaxThreshold != maxThreshold)
            {
                param.MaxThreshold = maxThreshold;
                changed = true;
            }

            if (layoutMinThresholds.TryGetValue(param.Name, out var minThreshold) && param.MinThreshold != minThreshold)
            {
                param.MinThreshold = minThreshold;
                changed = true;
            }

            if (layoutAddresses.TryGetValue(param.Name, out var address) && param.RegisterAddress != address)
            {
                param.RegisterAddress = address;
                changed = true;
            }
        }

        // 点位表新增的 18 DW 三个点位：老库中不存在时补建，保证设备参数与解析器一致
        var newParameterSpecs = new (string Name, string Unit, double Min, double Max, bool Alarm, string Address)[]
        {
            ("进口压力", "Pa", 0, 10000, false, "60.0"),
            ("出口压力", "Pa", 0, 10000, false, "64.0"),
            ("箱体温度", "℃", -20, 120, true, "68.0")
        };

        foreach (var spec in newParameterSpecs)
        {
            if (existing.Parameters.Any(p => p.Name == spec.Name)) continue;

            // 新参数的主键已预先生成，若直接挂到已跟踪设备的导航集合，EF 会按“已存在实体”标记为 Modified
            // 从而对不存在的行发 UPDATE 并抛出并发异常，这里必须通过 DbSet 显式加入以标记为 Added
            db.DeviceParameters.Add(NewParameter(existing.Id, spec.Name, spec.Unit,
                spec.Min, spec.Max, spec.Alarm, spec.Address));
            changed = true;
        }

        if (changed)
        {
            existing.LastUpdated = DateTime.UtcNow;
            await db.SaveChangesAsync();
        }
    }

    /// <summary>
    /// 构建一台除尘设备及其全部参数，点位地址严格对应 18 DW 点位表
    /// </summary>
    private static Device BuildExhaustDevice(int stationId, string code, string name, string location, string exhaustIp, int exhaustPort)
    {
        var device = new Device
        {
            Id = Guid.NewGuid(),
            Name = name,
            Code = code,
            Type = "废气处理设备",
            Location = location,
            Status = DeviceStatus.Running,
            Protocol = PlcProtocol.ModbusTcp,
            IpAddress = exhaustIp,   // 除尘设备 PLC 的 IP
            Port = exhaustPort,      // Modbus TCP 标准端口
            SlaveId = (byte)stationId, // 站点编号，同时也是轮询时的 Modbus 站号
            SerialPort = "",           // 不占用串口，与 COM3 总线彻底分离
            BaudRate = 9600,
            DataBits = 8,
            StopBits = StopBitsType.One,
            Parity = ParityType.None,
            CreatedAt = DateTime.UtcNow,
            LastUpdated = DateTime.UtcNow
        };

        // ---- 核心参数：页面顶部“核心参数”卡片对应的 5 个点位 ----

        // 风机运行频率：DW5（字节偏移 20，Real 类型），报警上限 50Hz
        device.Parameters.Add(NewParameter(device.Id, "风机运行频率", "Hz", 0, 50, true, "20.0"));

        // 风机设定频率：DW4（字节偏移 16，Real 类型）
        device.Parameters.Add(NewParameter(device.Id, "风机设定频率", "Hz", 0, 50, false, "16.0"));

        // 风机运行电流：DW6（字节偏移 24，Real 类型），现场实际约 160~170A，上限按 500A 设定
        device.Parameters.Add(NewParameter(device.Id, "风机运行电流", "A", 0, 500, true, "24.0"));

        // 废气温度：DW2（字节偏移 8，Real 类型），超过 70℃ 报警；停机工况实测为负值，下限按 -20℃
        device.Parameters.Add(NewParameter(device.Id, "废气温度", "℃", -20, 70, true, "8.0"));

        // 累计电能：DW14（字节偏移 56，Real 类型），设备直接上传的电能累计值，现场已超过百万级
        device.Parameters.Add(NewParameter(device.Id, "累计电能", "kWh", 0, 9999999, false, "56.0"));

        // ---- 辅助参数：量程与设定值 ----

        // 压差量程上限：DW1（字节偏移 4，Real 类型）
        device.Parameters.Add(NewParameter(device.Id, "压差量程上限", "Pa", 0, 10000, false, "4.0"));

        // 温度高报警设定：DW3（字节偏移 12，Real 类型）
        device.Parameters.Add(NewParameter(device.Id, "温度高报警设定", "℃", 0, 120, false, "12.0"));

        // ---- 电参量：三相电压/电流 ----

        device.Parameters.Add(NewParameter(device.Id, "A相电压", "V", 0, 450, true, "32.0"));
        device.Parameters.Add(NewParameter(device.Id, "B相电压", "V", 0, 450, true, "36.0"));
        device.Parameters.Add(NewParameter(device.Id, "C相电压", "V", 0, 450, true, "40.0"));
        device.Parameters.Add(NewParameter(device.Id, "A相电流", "A", 0, 500, true, "44.0"));
        device.Parameters.Add(NewParameter(device.Id, "B相电流", "A", 0, 500, true, "48.0"));
        device.Parameters.Add(NewParameter(device.Id, "C相电流", "A", 0, 500, true, "52.0"));

        // ---- 新增点位：18 DW 扩展段（DW15~DW17） ----

        // 进口压力：DW15（字节偏移 60，Real 类型）
        device.Parameters.Add(NewParameter(device.Id, "进口压力", "Pa", 0, 10000, false, "60.0"));

        // 出口压力：DW16（字节偏移 64，Real 类型）
        device.Parameters.Add(NewParameter(device.Id, "出口压力", "Pa", 0, 10000, false, "64.0"));

        // 箱体温度：DW17（字节偏移 68，Real 类型），与废气温度同口径按 -20~120℃ 判定
        device.Parameters.Add(NewParameter(device.Id, "箱体温度", "℃", -20, 120, true, "68.0"));

        return device;
    }

    /// <summary>
    /// 创建一个废气参数，寄存器地址按点位表的“字节偏移.位号”填写
    /// </summary>
    private static DeviceParameter NewParameter(Guid deviceId, string name, string unit,
        double minThreshold, double maxThreshold, bool enableAlarm, string registerAddress)
    {
        return new DeviceParameter
        {
            Id = Guid.NewGuid(),
            DeviceId = deviceId,
            Name = name,
            Unit = unit,
            MinThreshold = minThreshold,
            MaxThreshold = maxThreshold,
            EnableAlarm = enableAlarm,
            RegisterAddress = registerAddress,
            RegisterType = ModbusRegisterType.HoldingRegister,
            DataType = PlcDataType.Float32,
            LastUpdated = DateTime.UtcNow
        };
    }
}