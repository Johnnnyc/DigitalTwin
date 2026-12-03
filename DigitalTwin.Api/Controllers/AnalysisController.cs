using DigitalTwin.Api.Services;
using Microsoft.AspNetCore.Mvc;

namespace DigitalTwin.Api.Controllers;

[ApiController]
[Route("api/[controller]")]
public class AnalysisController : ControllerBase
{
    private readonly AnalysisService _analysisService;

    public AnalysisController(AnalysisService analysisService)
    {
        _analysisService = analysisService;
    }

    [HttpGet("dashboard")]
    public async Task<IActionResult> GetDashboard()
    {
        var result = await _analysisService.GetDashboardSummary();
        return Ok(result);
    }

    [HttpGet("trend/{deviceId:guid}")]
    public async Task<IActionResult> GetTrend(Guid deviceId, [FromQuery] string parameter = "温度", [FromQuery] int hours = 24)
    {
        var result = await _analysisService.GetDeviceTrend(deviceId, parameter, hours);
        return Ok(result);
    }

    [HttpGet("alarms")]
    public async Task<IActionResult> GetAlarms([FromQuery] int hours = 24)
    {
        var result = await _analysisService.GetAlarmHistory(hours);
        return Ok(result);
    }
}