using DigitalTwin.Api.Data;
using DigitalTwin.Api.Hubs;
using DigitalTwin.Api.Models;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;

namespace DigitalTwin.Api.Services;

public class DataCollectionService : BackgroundService
{
    private readonly IServiceProvider _serviceProvider;
    private readonly IHubContext<DigitalTwinHub> _hubContext;
    private readonly PlcCommunicationService _plcService;
    private readonly SerialPortService _serialPortService;
    private readonly ExhaustTcpService _exhaustTcpService;
    private readonly TablestoreService _tablestoreService;
    private readonly ILogger<DataCollectionService> _logger;
    private readonly Dictionary<int, SerialPortData> _serialDataByDeviceId = new();
    private readonly object _serialDataLock = new();
    private readonly Dictionary<int, DateTime> _lastWeldingDataTime = new();
    private readonly Dictionary<int, TemperatureHumidityData> _temperatureHumidityDataBySlaveId = new();
    private readonly object _thDataLock = new();

    // ============ 废气处理设备（独立 Modbus TCP 通道）数据缓存 ============
    // 键为站点编号（1~4，对应桥壳A/B、桥壳C、横梁、排气），而不是 Modbus 站号，
    // 这样设备回传的站点编号与页面上的四个切换按钮一一对应
    private readonly Dictionary<int, ExhaustData> _exhaustDataByStation = new();
    private readonly object _exhaustDataLock = new();
    private readonly Dictionary<int, DateTime> _lastExhaustDataTime = new();
    private readonly Dictionary<int, DateTime> _lastTHDataTime = new();
    private bool _serialPortAvailable;
    private static readonly TimeSpan SerialDataTimeout = TimeSpan.FromMinutes(2);

    public DataCollectionService(
        IServiceProvider serviceProvider,
        IHubContext<DigitalTwinHub> hubContext,
        PlcCommunicationService plcService,
        SerialPortService serialPortService,
        ExhaustTcpService exhaustTcpService,
        TablestoreService tablestoreService,
        ILogger<DataCollectionService> logger)
    {
        _serviceProvider = serviceProvider;
        _hubContext = hubContext;
        _plcService = plcService;
        _serialPortService = serialPortService;
        _exhaustTcpService = exhaustTcpService;
        _tablestoreService = tablestoreService;
        _logger = logger;

        _serialPortService.DataReceived += OnSerialDataReceived;
        _serialPortService.TemperatureHumidityDataReceived += OnTemperatureHumidityDataReceived;
        _exhaustTcpService.ExhaustDataReceived += OnExhaustDataReceived;
    }

    private void OnSerialDataReceived(object? sender, SerialPortData data)
    {
        lock (_serialDataLock)
        {
            _serialDataByDeviceId[data.DeviceId] = data;
            _lastWeldingDataTime[data.DeviceId] = DateTime.UtcNow;
        }
        _logger.LogInformation("COM3收到: 凸焊{DeviceId}单元 班产={Batch} 总产={Total} 电极={Electrode} 定位销={Pin} 焊点={Weld}",
            data.DeviceId, data.BatchCount, data.TotalProductionCount,
            data.ElectrodeReplacementCount, data.PositioningPinCount, data.WeldPointCount);
    }

    private void OnTemperatureHumidityDataReceived(object? sender, TemperatureHumidityData data)
    {
        lock (_thDataLock)
        {
            _temperatureHumidityDataBySlaveId[data.SlaveId] = data;
            _lastTHDataTime[data.SlaveId] = DateTime.UtcNow;
        }
        _logger.LogInformation("COM3收到温湿度: SlaveId={SlaveId} 温度={Temperature}°C 湿度={Humidity}%",
            data.SlaveId, data.Temperature, data.Humidity);
    }

    /// <summary>
    /// 废气处理设备数据到达回调
    /// 说明：独立 TCP 服务解析成功后触发，这里按站点编号缓存最新一帧，
    ///       实际写库/推送由采集主循环统一处理
    /// </summary>
    private void OnExhaustDataReceived(object? sender, ExhaustData data)
    {
        lock (_exhaustDataLock)
        {
            // 按站点编号缓存最新一帧数据，供主循环读取与前端切换显示
            _exhaustDataByStation[data.StationId] = data;
            // 记录该站点的最后收数时间，用于超时离线判定
            _lastExhaustDataTime[data.StationId] = DateTime.UtcNow;
        }
        _logger.LogInformation("废气TCP收到: 站点={StationId}({StationName}) 风机频率={FanFreq}Hz 设定频率={FanSet}Hz " +
                               "电流={Current}A 废气温度={Temperature}°C 累计电能={Energy}kWh " +
                               "进口压力={InletPressure}Pa 出口压力={OutletPressure}Pa 箱体温度={BoxTemp}°C",
            data.StationId, data.StationName, data.FanFrequency, data.FanSetFrequency,
            data.FanCurrent, data.ExhaustTemperature, data.EnergyKwh,
            data.InletPressure, data.OutletPressure, data.BoxTemperature);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _logger.LogInformation("数据采集服务已启动");

        _serialPortAvailable = await InitializeSerialPortAsync(stoppingToken);

        if (!_serialPortAvailable)
        {
            _logger.LogWarning("COM3 串口未打开，所有 COM3 设备将设为离线状态，参数值置为 0");
        }

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                using var scope = _serviceProvider.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

                var devices = await db.Devices
                    .Include(d => d.Parameters)
                    .ToListAsync(stoppingToken);

                if (_serialPortAvailable)
                {
                    // 1) 向温湿度传感器从站下发读取指令（读温度+湿度 2 个寄存器）
                    var thDevice = devices.FirstOrDefault(d => d.Type == "温湿度传感器");
                    byte thSlaveId = thDevice != null ? (byte)thDevice.SlaveId : (byte)11;
                    _serialPortService.SendTemperatureHumidityCommand(thSlaveId);
                    await Task.Delay(300, stoppingToken);
                }

                // 废气处理设备走独立 Modbus TCP 通道，与 COM3 串口总线完全隔离：
                // 一条连接内按站号轮询 1~4 号设备，连接参数与读取范围来自 appsettings.json
                var exhaustDevices = devices.Where(d => d.Type == "废气处理设备").ToList();
                if (exhaustDevices.Any(d => d.Protocol == PlcProtocol.ModbusTcp))
                {
                    _exhaustTcpService.ReadOnceAsync();
                }

                var tablestoreBatch = new List<(Device device, DeviceParameter param, double value, bool isAlarm)>();

                foreach (var device in devices)
                {
                    bool isCom3Device = device.Protocol == PlcProtocol.ModbusRtu && device.SerialPort == "COM3";
                    bool isWeldingStation = device.Type == "焊接工位";
                    bool isTHSensor = device.Type == "温湿度传感器";
                    bool isExhaustDevice = device.Type == "废气处理设备";

                    if (!_serialPortAvailable && isCom3Device)
                    {
                        device.Status = DeviceStatus.Offline;
                        foreach (var param in device.Parameters)
                        {
                            param.CurrentValue = 0;
                            param.LastUpdated = DateTime.UtcNow;
                        }
                        device.LastUpdated = DateTime.UtcNow;
                        continue;
                    }

                    if (isCom3Device || isExhaustDevice)
                    {
                        if (device.Status == DeviceStatus.Maintenance)
                            continue;

                        bool hasRecentData = false;

                        // 根据设备类型选择对应的数据缓存与收数时间，判断是否在超时窗口内收到过数据
                        if (isWeldingStation)
                        {
                            lock (_serialDataLock)
                            {
                                hasRecentData = _lastWeldingDataTime.TryGetValue(device.SlaveId, out var lastTime)
                                                && (DateTime.UtcNow - lastTime) < SerialDataTimeout;
                            }
                        }
                        else if (isTHSensor)
                        {
                            lock (_thDataLock)
                            {
                                hasRecentData = _lastTHDataTime.TryGetValue(device.SlaveId, out var lastTime)
                                                && (DateTime.UtcNow - lastTime) < SerialDataTimeout;
                            }
                        }
                        else if (isExhaustDevice)
                        {
                            // 废气处理设备：设备的 SlaveId 即站点编号，按站点编号匹配废气帧的收数时间
                            lock (_exhaustDataLock)
                            {
                                hasRecentData = _lastExhaustDataTime.TryGetValue(device.SlaveId, out var lastTime)
                                                && (DateTime.UtcNow - lastTime) < SerialDataTimeout;
                            }
                        }
                        else
                        {
                            lock (_serialDataLock)
                            {
                                hasRecentData = _lastWeldingDataTime.TryGetValue(device.SlaveId, out var lastTime)
                                                && (DateTime.UtcNow - lastTime) < SerialDataTimeout;
                            }
                        }

                        if (!hasRecentData)
                        {
                            if (device.Status != DeviceStatus.Offline)
                            {
                                _logger.LogWarning("{DeviceType} {DeviceName}({DeviceCode}) 超过2分钟未收到数据，自动离线",
                                    isWeldingStation ? "凸焊单元" : isTHSensor ? "温湿度传感器" : "废气处理设备",
                                    device.Name, device.Code);
                                db.DeviceStatusHistories.Add(new DeviceStatusHistory
                                {
                                    Id = Guid.NewGuid(),
                                    DeviceId = device.Id,
                                    OldStatus = device.Status,
                                    NewStatus = DeviceStatus.Offline,
                                    Reason = "超过2分钟未收到数据，自动离线",
                                    Timestamp = DateTime.UtcNow
                                });
                                device.Status = DeviceStatus.Offline;
                                foreach (var param in device.Parameters)
                                {
                                    param.CurrentValue = 0;
                                    param.LastUpdated = DateTime.UtcNow;
                                }
                            }
                            device.LastUpdated = DateTime.UtcNow;
                            continue;
                        }

                        if (device.Status == DeviceStatus.Offline)
                        {
                            _logger.LogInformation("{DeviceType} {DeviceName}({DeviceCode}) 收到数据，自动恢复在线",
                                isWeldingStation ? "凸焊单元" : isTHSensor ? "温湿度传感器" : "废气处理设备",
                                device.Name, device.Code);
                            db.DeviceStatusHistories.Add(new DeviceStatusHistory
                            {
                                Id = Guid.NewGuid(),
                                DeviceId = device.Id,
                                OldStatus = DeviceStatus.Offline,
                                NewStatus = DeviceStatus.Running,
                                Reason = "收到数据，自动恢复在线",
                                Timestamp = DateTime.UtcNow
                            });
                            device.Status = DeviceStatus.Running;
                        }
                    }
                    else
                    {
                        if (device.Status == DeviceStatus.Offline ||
                            device.Status == DeviceStatus.Maintenance)
                            continue;
                    }

                    Dictionary<string, double> values;

                    if (isCom3Device)
                    {
                        values = GetSerialPortValues(device);
                    }
                    else if (isExhaustDevice)
                    {
                        values = GetExhaustValues(device);
                    }
                    else
                    {
                        values = await _plcService.ReadParametersAsync(device, stoppingToken);
                    }

                    bool hasAlarm = false;

                    foreach (var param in device.Parameters)
                    {
                        if (!values.TryGetValue(param.Name, out var newValue))
                            continue;

                        param.CurrentValue = newValue;
                        param.LastUpdated = DateTime.UtcNow;

                        bool isAlarm = param.EnableAlarm &&
                            (newValue < param.MinThreshold || newValue > param.MaxThreshold);
                        if (isAlarm) hasAlarm = true;

                        db.ParameterDataPoints.Add(new ParameterDataPoint
                        {
                            Id = Guid.NewGuid(),
                            ParameterId = param.Id,
                            Value = newValue,
                            Timestamp = DateTime.UtcNow,
                            IsAlarm = isAlarm
                        });

                        tablestoreBatch.Add((device, param, newValue, isAlarm));
                    }

                    if (hasAlarm && device.Status != DeviceStatus.Fault)
                    {
                        db.DeviceStatusHistories.Add(new DeviceStatusHistory
                        {
                            Id = Guid.NewGuid(),
                            DeviceId = device.Id,
                            OldStatus = device.Status,
                            NewStatus = DeviceStatus.Fault,
                            Reason = "参数超限报警",
                            Timestamp = DateTime.UtcNow
                        });
                        device.Status = DeviceStatus.Fault;
                    }
                    else if (!hasAlarm && device.Status == DeviceStatus.Fault)
                    {
                        device.Status = DeviceStatus.Running;
                    }

                    device.LastUpdated = DateTime.UtcNow;
                }

                await db.SaveChangesAsync(stoppingToken);

                if (tablestoreBatch.Count > 0)
                {
                    _ = Task.Run(() => _tablestoreService.WriteBatch(tablestoreBatch), stoppingToken);
                }

                await _hubContext.Clients.All.SendAsync("DeviceDataUpdate", devices.Select(d => new
                {
                    d.Id,
                    d.Name,
                    d.Code,
                    d.Type,
                    d.Location,
                    Status = d.Status.ToString(),
                    d.LastUpdated,
                    Parameters = d.Parameters.OrderBy(p =>
                            p.Name.Contains("班产") ? 1 :
                            p.Name.Contains("总产") ? 2 :
                            p.Name.Contains("更换电极") ? 3 :
                            p.Name.Contains("定位销") ? 4 :
                            p.Name.Contains("焊点") ? 5 :
                            p.Name.Contains("温度") ? 6 :
                            p.Name.Contains("湿度") ? 7 :
                            99
                        ).Select(p => new
                    {
                        p.Id,
                        p.Name,
                        p.Unit,
                        p.CurrentValue,
                        p.MinThreshold,
                        p.MaxThreshold,
                        p.EnableAlarm,
                        p.LastUpdated
                    })
                }), stoppingToken);

                // ============ 废气处理专用推送 ============
                // 说明：废气处理页面的 DW 表需要完整的寄存器映像，
                // 而通用 DeviceDataUpdate 只带参数值，因此按站点分别推送原始帧数据，
                // 前端收到后按 StationId 分桶缓存，切换按钮只切换当前显示哪一桶
                var exhaustFrames = new List<ExhaustData>();
                lock (_exhaustDataLock)
                {
                    foreach (var kvp in _exhaustDataByStation)
                    {
                        // 只有最近 10 秒内收到过数据才算新鲜，避免离线后前端仍显示通讯正常
                        if (_lastExhaustDataTime.TryGetValue(kvp.Key, out var lastTime) &&
                            (DateTime.UtcNow - lastTime) < TimeSpan.FromSeconds(10))
                        {
                            exhaustFrames.Add(kvp.Value);
                        }
                    }
                }

                foreach (var frame in exhaustFrames)
                {
                    await _hubContext.Clients.All.SendAsync("ExhaustDataUpdate", new
                    {
                        StationId = frame.StationId,
                        StationName = frame.StationName,
                        SlaveId = frame.SlaveId,
                        // 原始寄存器映像逐字节转为数字数组下发
                        // 注意：若直接传 byte[]，SignalR 会序列化成 base64 字符串，前端无法按字节索引
                        RawBytes = frame.RawData.Select(b => (int)b).ToArray(),
                        frame.IsRemoteMode,
                        frame.IsAutoMode,
                        frame.FanRunningLocal,
                        frame.FanStoppedLocal,
                        frame.PumpRunningLocal,
                        frame.PumpStoppedLocal,
                        frame.RoomFanRunningLocal,
                        frame.RoomFanStoppedLocal,
                        frame.FanRunningRemote,
                        frame.FanStoppedRemote,
                        frame.PumpRunningRemote,
                        frame.PumpStoppedRemote,
                        frame.RoomFanRunningRemote,
                        frame.RoomFanStoppedRemote,
                        frame.FanRunning,
                        frame.FanStopped,
                        frame.PumpRunning,
                        frame.PumpStopped,
                        frame.RoomFanRunning,
                        frame.RoomFanStopped,
                        frame.PressureAlarmEnabled,
                        frame.TemperatureAlarmEnabled,
                        frame.LevelAlarm,
                        frame.FanFrequency,
                        frame.FanSetFrequency,
                        frame.FanCurrent,
                        frame.ExhaustTemperature,
                        frame.EnergyKwh,
                        frame.PressureRangeMax,
                        frame.TemperatureHighAlarm,
                        frame.FanRemoteSetFrequency,
                        frame.VoltageA,
                        frame.VoltageB,
                        frame.VoltageC,
                        frame.CurrentA,
                        frame.CurrentB,
                        frame.CurrentC,
                        frame.InletPressure,
                        frame.OutletPressure,
                        frame.BoxTemperature,
                        frame.Timestamp
                    }, stoppingToken);
                }

                await Task.Delay(2000, stoppingToken);
            }
            catch (OperationCanceledException)
            {
                _logger.LogInformation("数据采集服务停止");
                break;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "数据采集异常");
                try
                {
                    await Task.Delay(2000, stoppingToken);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
            }
        }
    }

    private async Task<bool> InitializeSerialPortAsync(CancellationToken stoppingToken)
    {
        try
        {
            using var scope = _serviceProvider.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

            var serialDevices = await db.Devices
                .Where(d => d.Protocol == PlcProtocol.ModbusRtu && d.SerialPort == "COM3")
                .ToListAsync(stoppingToken);

            if (serialDevices.Count > 0)
            {
                var device = serialDevices.First();
                bool opened = _serialPortService.Open(
                    device.SerialPort,
                    device.BaudRate,
                    device.DataBits,
                    ConvertStopBits(device.StopBits),
                    ConvertParity(device.Parity));

                if (opened)
                {
                    _logger.LogInformation("COM3 串口已打开，等待设备数据...");
                    return true;
                }
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "初始化 COM3 串口失败");
        }

        return false;
    }

    private Dictionary<string, double> GetSerialPortValues(Device device)
    {
        var values = new Dictionary<string, double>();
        bool isWeldingStation = device.Type == "焊接工位";
        bool isTHSensor = device.Type == "温湿度传感器";

        if (isWeldingStation)
        {
            lock (_serialDataLock)
            {
                if (_serialDataByDeviceId.TryGetValue(device.SlaveId, out var data))
                {
                    foreach (var kvp in data.ToParameterValues())
                    {
                        values[kvp.Key] = kvp.Value;
                    }
                }
            }
        }
        else if (isTHSensor)
        {
            lock (_thDataLock)
            {
                if (_temperatureHumidityDataBySlaveId.TryGetValue(device.SlaveId, out var thData))
                {
                    foreach (var kvp in thData.ToParameterValues())
                    {
                        values[kvp.Key] = kvp.Value;
                    }
                }
            }
        }
        else
        {
            lock (_serialDataLock)
            {
                if (_serialDataByDeviceId.TryGetValue(device.SlaveId, out var data))
                {
                    foreach (var kvp in data.ToParameterValues())
                    {
                        values[kvp.Key] = kvp.Value;
                    }
                }
            }

            lock (_thDataLock)
            {
                if (_temperatureHumidityDataBySlaveId.TryGetValue(device.SlaveId, out var thData))
                {
                    foreach (var kvp in thData.ToParameterValues())
                    {
                        values[kvp.Key] = kvp.Value;
                    }
                }
            }
        }

        return values;
    }

    /// <summary>
    /// 读取废气处理设备最新一帧参数
    /// 数据来自独立 Modbus TCP 通道的缓存，按设备的 SlaveId（即站点编号）取对应站点那一帧，
    /// 四台除尘设备各取各的数据，互不串台
    /// </summary>
    private Dictionary<string, double> GetExhaustValues(Device device)
    {
        var values = new Dictionary<string, double>();

        lock (_exhaustDataLock)
        {
            if (_exhaustDataByStation.TryGetValue(device.SlaveId, out var exhaustData) && exhaustData != null)
            {
                foreach (var kvp in exhaustData.ToParameterValues())
                {
                    values[kvp.Key] = kvp.Value;
                }
            }
        }

        return values;
    }

    private static System.IO.Ports.StopBits ConvertStopBits(StopBitsType stopBits) => stopBits switch
    {
        StopBitsType.One => System.IO.Ports.StopBits.One,
        StopBitsType.Two => System.IO.Ports.StopBits.Two,
        StopBitsType.OnePointFive => System.IO.Ports.StopBits.OnePointFive,
        _ => System.IO.Ports.StopBits.One
    };

    private static System.IO.Ports.Parity ConvertParity(ParityType parity) => parity switch
    {
        ParityType.None => System.IO.Ports.Parity.None,
        ParityType.Odd => System.IO.Ports.Parity.Odd,
        ParityType.Even => System.IO.Ports.Parity.Even,
        ParityType.Mark => System.IO.Ports.Parity.Mark,
        ParityType.Space => System.IO.Ports.Parity.Space,
        _ => System.IO.Ports.Parity.None
    };
}