namespace DigitalTwin.Api.Models;

public class Device
{
    public Guid Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Code { get; set; } = string.Empty;
    public string Type { get; set; } = string.Empty;
    public string Location { get; set; } = string.Empty;
    public DeviceStatus Status { get; set; }

    public PlcProtocol Protocol { get; set; }
    public string IpAddress { get; set; } = "127.0.0.1";
    public int Port { get; set; } = 502;
    public byte SlaveId { get; set; } = 1;

    public string SerialPort { get; set; } = "COM1";
    public int BaudRate { get; set; } = 9600;
    public int DataBits { get; set; } = 8;
    public StopBitsType StopBits { get; set; } = StopBitsType.One;
    public ParityType Parity { get; set; } = ParityType.None;

    public DateTime CreatedAt { get; set; }
    public DateTime LastUpdated { get; set; }
    public List<DeviceParameter> Parameters { get; set; } = new();
    public List<DeviceStatusHistory> History { get; set; } = new();
}

public enum DeviceStatus
{
    Offline,
    Running,
    Idle,
    Fault,
    Maintenance
}

public enum PlcProtocol
{
    ModbusTcp,
    SiemensS7,
    MitsubishiMc,
    ModbusRtu
}

public enum StopBitsType
{
    One,
    Two,
    OnePointFive
}

public enum ParityType
{
    None,
    Odd,
    Even,
    Mark,
    Space
}