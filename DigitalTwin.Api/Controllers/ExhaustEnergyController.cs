using DigitalTwin.Api.Services;
using Microsoft.AspNetCore.Mvc;

namespace DigitalTwin.Api.Controllers;

/// <summary>
/// 除尘电能消耗统计接口，供页面柱状图使用
/// </summary>
[ApiController]
[Route("api/[controller]")]
public class ExhaustEnergyController : ControllerBase
{
    private readonly ExhaustEnergyService _energyService;

    public ExhaustEnergyController(ExhaustEnergyService energyService)
    {
        _energyService = energyService;
    }

    /// <summary>
    /// 查询电能消耗柱状图数据
    /// </summary>
    /// <param name="station">站点编号：1=桥壳A/B，2=桥壳C，3=横梁，4=排气</param>
    /// <param name="mode">hour=过去24小时小时消耗，day=日消耗，month=月消耗</param>
    /// <param name="date">基准日期 yyyy-MM-dd，缺省为今天</param>
    [HttpGet]
    public async Task<IActionResult> Get(
        [FromQuery] int station = 1,
        [FromQuery] string mode = "hour",
        [FromQuery] string? date = null,
        CancellationToken ct = default)
    {
        if (!ExhaustStations.IsValid(station))
            return BadRequest($"站点编号无效：{station}");

        if (mode != "hour" && mode != "day" && mode != "month")
            return BadRequest($"统计模式无效：{mode}");

        var baseDate = DateTime.TryParse(date, out var parsed) ? parsed : DateTime.Today;

        try
        {
            var result = await _energyService.GetSeriesAsync(station, mode, baseDate, ct);
            return Ok(result);
        }
        catch (Exception ex)
        {
            return StatusCode(500, $"查询电能数据失败：{ex.Message}");
        }
    }
}