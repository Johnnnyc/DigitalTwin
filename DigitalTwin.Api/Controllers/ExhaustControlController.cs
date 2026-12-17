using DigitalTwin.Api.Services;
using Microsoft.AspNetCore.Mvc;

namespace DigitalTwin.Api.Controllers;

/// <summary>
/// 废气处理远程控制接口
/// 一键启动 / 一键停止 / 故障复位 均需先通过密码校验拿到免密票据，
/// 校验接口与下发接口分开，避免把密码随每次命令反复传输
/// </summary>
[ApiController]
[Route("api/exhaust/control")]
public class ExhaustControlController : ControllerBase
{
    private readonly ExhaustControlService _controlService;
    private readonly ExhaustTcpService _tcpService;

    public ExhaustControlController(ExhaustControlService controlService, ExhaustTcpService tcpService)
    {
        _controlService = controlService;
        _tcpService = tcpService;
    }

    /// <summary>
    /// 控制可用性查询：页面加载时调用，用于决定按钮是否可点、是否显示密码提示
    /// </summary>
    [HttpGet("status")]
    public IActionResult GetStatus()
    {
        return Ok(new
        {
            enabled = _controlService.Enabled,
            locked = _controlService.IsLocked,
            lockRemainingSeconds = _controlService.LockRemainingSeconds,
            ticketMinutes = _controlService.TicketMinutes,
            tcpConnected = _tcpService.IsConnected
        });
    }

    /// <summary>
    /// 密码校验：通过后返回 ticket，后续下发命令带上该 ticket 即可免密
    /// </summary>
    [HttpPost("auth")]
    public IActionResult Auth([FromBody] AuthRequest req)
    {
        if (!_controlService.VerifyPassword(req?.Password, out var ticket, out var message))
            return Ok(new { ok = false, message });

        return Ok(new
        {
            ok = true,
            ticket,
            ticketMinutes = _controlService.TicketMinutes,
            message = $"密码校验通过，{_controlService.TicketMinutes} 分钟内操作无需再次输入密码"
        });
    }

    /// <summary>
    /// 执行控制命令：start=一键启动，stop=一键停止，reset=故障复位
    /// </summary>
    [HttpPost("execute")]
    public async Task<IActionResult> Execute([FromBody] ExecuteRequest req, CancellationToken ct)
    {
        if (!_controlService.VerifyTicket(req?.Ticket, out var message))
            return Ok(new { ok = false, message, needAuth = true });

        var (ok, msg) = await _controlService.ExecuteAsync(req!.Action, req.Station, ct);
        return Ok(new { ok, message = msg });
    }

    public class AuthRequest
    {
        public string? Password { get; set; }
    }

    public class ExecuteRequest
    {
        /// <summary>免密票据，由 /auth 接口返回</summary>
        public string? Ticket { get; set; }

        /// <summary>控制动作：start / stop / reset</summary>
        public string Action { get; set; } = "";

        /// <summary>目标站点编号（1~4）</summary>
        public int Station { get; set; }
    }
}