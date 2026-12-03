namespace DigitalTwin.Api.Models;

public class DeviceParameter
{
    public Guid Id { get; set; }
    public Guid DeviceId { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Unit { get; set; } = string.Empty;
    public double CurrentValue { get; set; }
    public double MinThreshold { get; set; }
    public double MaxThreshold { get; set; }
    public bool EnableAlarm { get; set; }

    public string RegisterAddress { get; set; } = string.Empty;
    public ModbusRegisterType RegisterType { get; set; }
    public PlcDataType DataType { get; set; }

    public DateTime LastUpdated { get; set; }
    public Device Device { get; set; } = null!;
    public List<ParameterDataPoint> DataPoints { get; set; } = new();
}

public enum ModbusRegisterType
{
    HoldingRegister,
    InputRegister,
    Coil,
    DiscreteInput
}

public enum PlcDataType
{
    Int16,
    UInt16,
    Int32,
    UInt32,
    Float32,
    Bool
}