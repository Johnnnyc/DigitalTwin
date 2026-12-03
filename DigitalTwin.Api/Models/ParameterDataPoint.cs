namespace DigitalTwin.Api.Models;

public class ParameterDataPoint
{
    public Guid Id { get; set; }
    public Guid ParameterId { get; set; }
    public double Value { get; set; }
    public DateTime Timestamp { get; set; }
    public bool IsAlarm { get; set; }
    public DeviceParameter Parameter { get; set; } = null!;
}