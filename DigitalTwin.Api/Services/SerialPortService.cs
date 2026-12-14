using System.IO.Ports;

namespace DigitalTwin.Api.Services;

public class SerialPortService : IDisposable
{
    private readonly ILogger<SerialPortService> _logger;
    private SerialPort? _serialPort;
    private readonly object _lock = new();
    private bool _isConnected;
    private byte[] _receiveBuffer = new byte[1024];
    private int _bufferPosition = 0;

    private readonly Dictionary<int, SerialPortData> _lastWeldingData = new();
    private readonly Dictionary<int, TemperatureHumidityData> _lastTHData = new();
    private bool _expectingTHResponse = false;
    private DateTime _thCommandSentTime = DateTime.MinValue;
    private const int THResponseTimeoutMs = 500;
    private const int MaxWeldingCount = 50000;
    private const double MaxTemperatureJump = 50.0;
    private const double MaxHumidityJump = 50.0;
    private const double MinTemperature = -20.0;
    private const double MaxTemperature = 80.0;
    private const double MinHumidity = 0.0;
    private const double MaxHumidity = 100.0;

    public event EventHandler<SerialPortData>? DataReceived;
    public event EventHandler<TemperatureHumidityData>? TemperatureHumidityDataReceived;

    public bool IsConnected => _isConnected;

    public SerialPortService(ILogger<SerialPortService> logger)
    {
        _logger = logger;
    }

    public bool Open(string portName = "COM3", int baudRate = 9600, int dataBits = 8, 
                     StopBits stopBits = StopBits.One, Parity parity = Parity.None)
    {
        lock (_lock)
        {
            try
            {
                if (_serialPort?.IsOpen == true)
                {
                    _serialPort.Close();
                    _serialPort.Dispose();
                }

                _serialPort = new SerialPort(portName, baudRate, parity, dataBits, stopBits)
                {
                    ReadTimeout = 1000,
                    WriteTimeout = 1000,
                    ReceivedBytesThreshold = 20
                };

                _serialPort.DataReceived += OnDataReceived;
                _serialPort.ErrorReceived += OnErrorReceived;
                _serialPort.Open();

                _isConnected = true;
                _bufferPosition = 0;
                _logger.LogInformation("串口 {Port} 已打开: {BaudRate}bps, {DataBits}数据位, {StopBits}停止位, {Parity}校验",
                    portName, baudRate, dataBits, stopBits, parity);
                return true;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "打开串口 {Port} 失败", portName);
                _isConnected = false;
                return false;
            }
        }
    }

    public void Close()
    {
        lock (_lock)
        {
            try
            {
                if (_serialPort != null)
                {
                    _serialPort.DataReceived -= OnDataReceived;
                    _serialPort.ErrorReceived -= OnErrorReceived;
                    if (_serialPort.IsOpen)
                        _serialPort.Close();
                    _serialPort.Dispose();
                    _serialPort = null;
                }
                _isConnected = false;
                _bufferPosition = 0;
                _logger.LogInformation("串口已关闭");
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "关闭串口失败");
            }
        }
    }

    public void SendTemperatureHumidityCommand(byte slaveId = 0x01)
    {
        byte[] command = BuildModbusReadCommand(slaveId, 0x0000, 0x0002);
        lock (_lock)
        {
            if (_serialPort?.IsOpen == true)
            {
                _serialPort.Write(command, 0, command.Length);
                _expectingTHResponse = true;
                _thCommandSentTime = DateTime.Now;
                _logger.LogDebug("已发送温湿度读取指令: SlaveId={SlaveId}, Hex={Hex}",
                    slaveId, BitConverter.ToString(command));
            }
            else
            {
                _logger.LogWarning("串口未打开，无法发送温湿度读取指令");
            }
        }
    }
    private static byte[] BuildModbusReadCommand(byte slaveId, ushort startAddress, ushort registerCount)
    {
        var command = new byte[8];
        command[0] = slaveId;
        command[1] = 0x03;
        command[2] = (byte)(startAddress >> 8);
        command[3] = (byte)(startAddress & 0xFF);
        command[4] = (byte)(registerCount >> 8);
        command[5] = (byte)(registerCount & 0xFF);

        ushort crc = CalculateCrc16(command, 6);
        command[6] = (byte)(crc & 0xFF);
        command[7] = (byte)(crc >> 8);

        return command;
    }

    private static ushort CalculateCrc16(byte[] data, int length)
    {
        ushort crc = 0xFFFF;
        for (int i = 0; i < length; i++)
        {
            crc ^= data[i];
            for (int j = 0; j < 8; j++)
            {
                if ((crc & 0x0001) != 0)
                {
                    crc = (ushort)((crc >> 1) ^ 0xA001);
                }
                else
                {
                    crc >>= 1;
                }
            }
        }
        return crc;
    }

    private void OnDataReceived(object sender, SerialDataReceivedEventArgs e)
    {
        try
        {
            var port = (SerialPort)sender;
            int bytesToRead = port.BytesToRead;

            if (bytesToRead <= 0)
                return;

            byte[] buffer = new byte[bytesToRead];
            int bytesRead = port.Read(buffer, 0, bytesToRead);

            _logger.LogDebug("COM3 收到 {Bytes} 字节: {Hex}", bytesRead,
                string.Join(" ", buffer.Take(bytesRead).Select(b => $"0x{b:X2}")));

            lock (_lock)
            {
                Array.Copy(buffer, 0, _receiveBuffer, _bufferPosition, bytesRead);
                _bufferPosition += bytesRead;

                // 检查温湿度响应超时，如果超时则清除期待标志
                if (_expectingTHResponse && (DateTime.Now - _thCommandSentTime).TotalMilliseconds > THResponseTimeoutMs)
                {
                    _expectingTHResponse = false;
                    _logger.LogDebug("温湿度响应超时，清除期待标志");
                }

                while (_bufferPosition >= 3)
                {
                    byte byte0 = _receiveBuffer[0];
                    byte byte1 = _receiveBuffer[1];
                    byte byte2 = _receiveBuffer[2];

                    // ==================== 温湿度帧 ====================
                    // 首字节=01, 第二字节=03, 第三字节=04 → 固定9字节
                    if (byte0 == 0x01 && byte1 == 0x03 && byte2 == 0x04)
                    {
                        if (_bufferPosition < 9)
                        {
                            _logger.LogDebug("温湿度帧数据不足9字节(当前={Bytes})，等待更多数据", _bufferPosition);
                            break;
                        }

                        int crcCalcLength = 7;
                        ushort expectedCrc = CalculateCrc16(_receiveBuffer, crcCalcLength);
                        ushort receivedCrc = (ushort)(_receiveBuffer[7] | (_receiveBuffer[8] << 8));

                        if (expectedCrc == receivedCrc)
                        {
                            var thData = ParseTemperatureHumidityData(_receiveBuffer);
                            if (thData != null && ValidateTemperatureHumidityData(thData))
                            {
                                _lastTHData[thData.SlaveId] = thData;
                                TemperatureHumidityDataReceived?.Invoke(this, thData);
                                _logger.LogDebug("温湿度解析成功: SlaveId={SlaveId}, 温度={Temperature}°C, 湿度={Humidity}%",
                                    thData.SlaveId, thData.Temperature, thData.Humidity);
                                _expectingTHResponse = false;
                                RemoveProcessedBytes(9);
                                continue;
                            }
                        }
                        _logger.LogWarning("温湿度帧CRC/校验失败，滑动丢弃1字节");
                        RemoveProcessedBytes(1);
                        continue;
                    }

                    // ==================== 凸焊帧 ====================
                    // 首字节=00, 第二字节=1~10 或 18 或 20 → 固定20字节
                    if (byte0 == 0x00 && ((byte1 >= 1 && byte1 <= 10) || byte1 == 18 || byte1 == 20))
                    {
                        if (_bufferPosition < 20)
                        {
                            _logger.LogDebug("凸焊帧数据不足20字节(当前={Bytes})，等待更多数据", _bufferPosition);
                            break;
                        }

                        var data = ParseSerialData(_receiveBuffer);
                        RemoveProcessedBytes(20);

                        if (data != null && ((data.DeviceId >= 1 && data.DeviceId <= 10) || data.DeviceId == 18 || data.DeviceId == 20))
                        {
                            _logger.LogDebug("凸焊{DeviceId}原始解析: 班产={Batch}, 总产={Total}, 电极={Electrode}, 定位销={Pin}, 焊点={Weld}",
                                data.DeviceId, data.BatchCount, data.TotalProductionCount, data.ElectrodeReplacementCount,
                                data.PositioningPinCount, data.WeldPointCount);

                            if (ValidateWeldingData(data))
                            {
                                _lastWeldingData[data.DeviceId] = data;
                                DataReceived?.Invoke(this, data);
                                _logger.LogDebug("✅ 凸焊{DeviceId}数据已提交", data.DeviceId);
                            }
                            else
                            {
                                _logger.LogWarning("⚠️  凸焊{DeviceId}验证未通过", data.DeviceId);
                            }
                        }
                        continue;
                    }

                    // ==================== 未知帧头 ====================
                    // 跳到下一个可能的帧头字节(0x00凸焊 / 0x01温湿度 / 0x02废气)，避免滑进数据区误判
                    int skipToHeader = 1;
                    for (int i = 1; i < _bufferPosition; i++)
                    {
                        if (_receiveBuffer[i] == 0x00 || _receiveBuffer[i] == 0x01 || _receiveBuffer[i] == 0x02)
                        {
                            skipToHeader = i;
                            break;
                        }
                    }
                    _logger.LogWarning("未知帧头0x{Byte:X2}(byte1=0x{B1:X2},byte2=0x{B2:X2})，跳过{Skip}字节到下一帧头",
                        byte0, byte1, byte2, skipToHeader);
                    RemoveProcessedBytes(skipToHeader);
                }
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "串口数据接收异常");
        }
    }

    private void RemoveProcessedBytes(int count)
    {
        if (_bufferPosition > count)
        {
            Array.Copy(_receiveBuffer, count, _receiveBuffer, 0, _bufferPosition - count);
        }
        _bufferPosition -= count;
        if (_bufferPosition < 0) _bufferPosition = 0;
    }

    private SerialPortData? ParseSerialData(byte[] buffer)
    {
        ushort deviceId;
        int dataStartIndex;

        if (buffer[0] == 0x00)
        {
            deviceId = buffer[1];
            dataStartIndex = 2;
        }
        else
        {
            deviceId = buffer[0];
            dataStartIndex = 1;
        }

        ushort RawParse(int offset)
        {
            return BitConverter.ToUInt16(new byte[] { buffer[dataStartIndex + offset + 1], buffer[dataStartIndex + offset] }, 0);
        }

        ushort Sanitize(ushort raw)
        {
            short signed = (short)raw;
            if (signed < 0)
            {
                return 0;
            }
            if (raw > MaxWeldingCount)
            {
                return 0;
            }
            return raw;
        }

        ushort rawBatch = RawParse(0);
        ushort rawTotal = RawParse(2);
        ushort rawElec = RawParse(4);
        ushort rawPin = RawParse(6);
        ushort rawWeld = RawParse(8);

        _logger.LogInformation("凸焊{DeviceId}原始字节解析: 班产={R1}({H1}), 总产={R2}({H2}), 电极={R3}({H3}), 定位销={R4}({H4}), 焊点={R5}({H5})",
            deviceId,
            rawBatch, "0x" + rawBatch.ToString("X4"),
            rawTotal, "0x" + rawTotal.ToString("X4"),
            rawElec, "0x" + rawElec.ToString("X4"),
            rawPin, "0x" + rawPin.ToString("X4"),
            rawWeld, "0x" + rawWeld.ToString("X4"));

        return new SerialPortData
        {
            DeviceId = deviceId,
            BatchCount = Sanitize(rawBatch),
            TotalProductionCount = Sanitize(rawTotal),
            ElectrodeReplacementCount = Sanitize(rawElec),
            PositioningPinCount = Sanitize(rawPin),
            WeldPointCount = Sanitize(rawWeld),
            RawData = buffer.Take(20).ToArray(),
            Timestamp = DateTime.UtcNow
        };
    }

    private bool ValidateWeldingData(SerialPortData data)
    {
        if (!((data.DeviceId >= 1 && data.DeviceId <= 10) || data.DeviceId == 18 || data.DeviceId == 20))
            return false;

        if (!_lastWeldingData.TryGetValue(data.DeviceId, out var last))
        {
            return true;
        }

        if (data.TotalProductionCount < last.TotalProductionCount)
        {
            _logger.LogWarning("凸焊{DeviceId}总产计数回退: {Prev} → {Curr}（设备重启），接受",
                data.DeviceId, last.TotalProductionCount, data.TotalProductionCount);
            return true;
        }

        int deltaBatch = data.BatchCount - last.BatchCount;
        int deltaTotal = data.TotalProductionCount - last.TotalProductionCount;
        int deltaElectrode = data.ElectrodeReplacementCount - last.ElectrodeReplacementCount;
        int deltaPin = data.PositioningPinCount - last.PositioningPinCount;
        int deltaWeld = data.WeldPointCount - last.WeldPointCount;

        const int MaxJumpPerInterval = 500;
        if (deltaBatch > MaxJumpPerInterval || deltaTotal > MaxJumpPerInterval ||
            deltaElectrode > MaxJumpPerInterval || deltaPin > MaxJumpPerInterval ||
            deltaWeld > MaxJumpPerInterval)
        {
            _logger.LogWarning("凸焊{DeviceId}跳变过大: 班产Δ={ΔB},总产Δ={ΔT},电极Δ={ΔE},定位销Δ={ΔP},焊点Δ={ΔW}，丢弃",
                data.DeviceId, deltaBatch, deltaTotal, deltaElectrode, deltaPin, deltaWeld);
            return false;
        }

        return true;
    }

    private bool ValidateTemperatureHumidityData(TemperatureHumidityData data)
    {
        if (data.SlaveId < 1 || data.SlaveId > 247)
        {
            _logger.LogWarning("温湿度数据异常: SlaveId={SlaveId} 超出Modbus有效范围(1-247)，丢弃", data.SlaveId);
            return false;
        }

        if (data.Temperature < MinTemperature || data.Temperature > MaxTemperature)
        {
            _logger.LogWarning("温湿度数据异常: 温度超出合理范围 {Temp}°C ({Min}~{Max})，丢弃",
                data.Temperature, MinTemperature, MaxTemperature);
            return false;
        }
        if (data.Humidity < MinHumidity || data.Humidity > MaxHumidity)
        {
            _logger.LogWarning("温湿度数据异常: 湿度超出合理范围 {Humi}% ({Min}~{Max})，丢弃",
                data.Humidity, MinHumidity, MaxHumidity);
            return false;
        }

        if (_lastTHData.TryGetValue(data.SlaveId, out var last))
        {
            double deltaTemp = Math.Abs(data.Temperature - last.Temperature);
            double deltaHumi = Math.Abs(data.Humidity - last.Humidity);

            if (deltaTemp > MaxTemperatureJump)
            {
                _logger.LogWarning("温湿度数据跳变过大: 温度变化 {Delta}°C (上一次={Last}°, 当前={Curr}°)，丢弃",
                    deltaTemp, last.Temperature, data.Temperature);
                return false;
            }
            if (deltaHumi > MaxHumidityJump)
            {
                _logger.LogWarning("温湿度数据跳变过大: 湿度变化 {Delta}% (上一次={Last}%, 当前={Curr}%)，丢弃",
                    deltaHumi, last.Humidity, data.Humidity);
                return false;
            }
        }

        return true;
    }

    private TemperatureHumidityData? ParseTemperatureHumidityData(byte[] buffer)
    {
        ushort humiRaw = (ushort)((buffer[3] << 8) | buffer[4]);
        ushort tempRaw = (ushort)((buffer[5] << 8) | buffer[6]);

        return new TemperatureHumidityData
        {
            SlaveId = buffer[0],
            Temperature = tempRaw / 10.0,
            Humidity = humiRaw / 10.0,
            RawData = buffer.Take(9).ToArray(),
            Timestamp = DateTime.UtcNow
        };
    }

    private void OnErrorReceived(object sender, SerialErrorReceivedEventArgs e)
    {
        _logger.LogWarning("串口错误: {Error}", e.EventType);
    }

    public void Dispose()
    {
        Close();
    }
}

public class SerialPortData
{
    public ushort DeviceId { get; set; }
    public ushort BatchCount { get; set; }
    public ushort TotalProductionCount { get; set; }
    public ushort ElectrodeReplacementCount { get; set; }
    public ushort PositioningPinCount { get; set; }
    public ushort WeldPointCount { get; set; }
    public byte[] RawData { get; set; } = Array.Empty<byte>();
    public DateTime Timestamp { get; set; }

    public Dictionary<string, double> ToParameterValues()
    {
        return new Dictionary<string, double>
        {
            { $"站点{DeviceId}_班产计数", BatchCount },
            { $"站点{DeviceId}_总产计数", TotalProductionCount },
            { $"站点{DeviceId}_更换电极计数", ElectrodeReplacementCount },
            { $"站点{DeviceId}_定位销计数", PositioningPinCount },
            { $"站点{DeviceId}_焊点计数", WeldPointCount }
        };
    }
}

public class TemperatureHumidityData
{
    public byte SlaveId { get; set; }
    public double Temperature { get; set; }
    public double Humidity { get; set; }
    public byte[] RawData { get; set; } = Array.Empty<byte>();
    public DateTime Timestamp { get; set; }

    public Dictionary<string, double> ToParameterValues()
    {
        return new Dictionary<string, double>
        {
            { $"站点{SlaveId}_温度", Temperature },
            { $"站点{SlaveId}_湿度", Humidity }
        };
    }
}

