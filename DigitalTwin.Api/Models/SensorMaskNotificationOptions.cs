namespace DigitalTwin.Api.Models;

public class SensorMaskNotificationOptions
{
    public string Mode { get; set; } = "Scheduled";
    public int IntervalMinutes { get; set; } = 60;
    public string[] Schedules { get; set; } = { "08:00", "20:00" };
    public int CheckIntervalSeconds { get; set; } = 30;
    public bool SendImmediately { get; set; } = false;
    public int MatchWindowMinutes { get; set; } = 2;
    public int CatchUpMinutes { get; set; } = 60;
    public bool SendAllClear { get; set; } = true;
    public int RetryCooldownMinutes { get; set; } = 10;
}