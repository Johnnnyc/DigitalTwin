namespace DigitalTwin.Api.Models;

public class OpcUaEndpointConfig
{
    public int Id { get; set; }
    public string StationName { get; set; } = string.Empty;
    public string EndpointUrl { get; set; } = string.Empty;
    public string Username { get; set; } = string.Empty;
    public string Password { get; set; } = string.Empty;
    public string NodeId { get; set; } = string.Empty;
    public string Type { get; set; } = string.Empty;
    public bool Enabled { get; set; } = true;
}