namespace DigitalTwin.Api.Models;

public class DeviceStatusHistory
{
    public Guid Id { get; set; }
    public Guid DeviceId { get; set; }
    public DeviceStatus OldStatus { get; set; }
    public DeviceStatus NewStatus { get; set; }
    public string Reason { get; set; } = string.Empty;
    public DateTime Timestamp { get; set; }
}