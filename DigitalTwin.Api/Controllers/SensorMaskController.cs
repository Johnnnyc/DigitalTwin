using DigitalTwin.Api.Models;
using DigitalTwin.Api.Services;
using Microsoft.AspNetCore.Mvc;

namespace DigitalTwin.Api.Controllers;

[ApiController]
[Route("api/[controller]")]
public class SensorMaskController : ControllerBase
{
    private readonly OpcUaService _opcUaService;
    private readonly OpcUaConfigService _opcUaConfigService;
    private readonly ILogger<SensorMaskController> _logger;

    public SensorMaskController(OpcUaService opcUaService, OpcUaConfigService opcUaConfigService, ILogger<SensorMaskController> logger)
    {
        _opcUaService = opcUaService;
        _opcUaConfigService = opcUaConfigService;
        _logger = logger;
    }

    [HttpGet("hengliang")]
    public async Task<IActionResult> GetHengliangStations()
    {
        var stationConfigMapping = _opcUaConfigService.GetStationConfigMappingByType("横梁");
        if (stationConfigMapping.Count == 0)
        {
            stationConfigMapping = _opcUaConfigService.GetStationConfigMapping();
        }

        var stations = await _opcUaService.ReadHengliangStationsAsync(stationConfigMapping);

        return Ok(stations.Values.OrderBy(s => s.StationId).Select(s => new
        {
            s.StationId,
            s.Position,
            StationName = stationConfigMapping.TryGetValue(s.StationId, out var cfg) ? cfg.StationName : $"单元{s.StationId}",
            Masked = s.Masked,
            Online = s.Online,
            MaskStartTime = s.MaskStartTime,
            MaskDurationText = s.MaskDurationText
        }));
    }

    [HttpGet("qiaoke")]
    public async Task<IActionResult> GetQiaokeStations()
    {
        var stationConfigMapping = _opcUaConfigService.GetStationConfigMappingByType("桥壳");
        if (stationConfigMapping.Count == 0)
        {
            return Ok(Array.Empty<object>());
        }

        var stations = await _opcUaService.ReadHengliangStationsAsync(stationConfigMapping);

        var orderedStations = stations.Values.OrderBy(s => s.StationId).ToList();

        var result = orderedStations.Select((s, index) =>
        {
            var hasCfg = stationConfigMapping.TryGetValue(s.StationId, out var cfg);
            var stationName = hasCfg ? cfg.StationName : $"单元{s.StationId}";
            return new
            {
                s.StationId,
                s.Position,
                StationName = stationName,
                Masked = s.Masked,
                Online = s.Online,
                MaskStartTime = s.MaskStartTime,
                MaskDurationText = s.MaskDurationText,
                LineName = GetLineName(stationName)
            };
        });

        return Ok(result);
    }

    private static string GetLineName(string stationName)
    {
        if (string.IsNullOrEmpty(stationName)) return "";
        if (stationName.Contains("桥壳A")) return "A";
        if (stationName.Contains("桥壳B")) return "B";
        if (stationName.Contains("桥壳C")) return "C";
        return "";
    }
}

public class PositionUpdateRequest
{
    public int StationId { get; set; }
    public int Position { get; set; }
}