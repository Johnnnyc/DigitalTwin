using System.Security.Cryptography;
using System.Text;
using DigitalTwin.Api.Models;
using Microsoft.Extensions.Options;

namespace DigitalTwin.Api.Services;

/// <summary>
/// 废气处理远程控制服务
/// 职责：
///   1. 密码防护：一键启动、一键停止、故障复位都必须先通过密码校验，
///      校验通过后签发一张短期票据（ticket），有效期内重复操作免密；
///   2. 错误锁定：连续密码错误达到上限后临时锁定，防止暴力试密码；
///   3. 联锁校验：按 PLC 侧程序段的实际条件预判命令是否会被执行，
///      条件不满足时直接拒绝，避免“点了没反应”却查不到原因；
///   4. 命令下发：委托 ExhaustTcpService 在同一条 TCP 通道上写命令帧。
/// </summary>
public class ExhaustControlService
{
    private readonly ExhaustTcpService _tcpService;
    private readonly ExhaustControlOptions _options;
    private readonly ILogger<ExhaustControlService> _logger;
    private readonly object _lock = new();

    /// <summary>已签发的免密票据：票据 → 过期时间（UTC）</summary>
    private readonly Dictionary<string, DateTime> _tickets = new();

    /// <summary>连续密码错误次数</summary>
    private int _failedAttempts;

    /// <summary>锁定截止时间（UTC），未锁定为 null</summary>
    private DateTime? _lockedUntil;

    public ExhaustControlService(
        ExhaustTcpService tcpService,
        IOptions<ExhaustControlOptions> options,
        ILogger<ExhaustControlService> logger)
    {
        _tcpService = tcpService;
        _options = options.Value;
        _logger = logger;
    }

    /// <summary>是否启用远程控制</summary>
    public bool Enabled => _options.Enabled;

    /// <summary>免密票据有效期</summary>
    public int TicketMinutes => Math.Max(1, _options.TicketMinutes);

    /// <summary>当前是否处于密码错误锁定状态</summary>
    public bool IsLocked
    {
        get
        {
            lock (_lock)
            {
                if (_lockedUntil == null) return false;
                if (DateTime.UtcNow >= _lockedUntil.Value)
                {
                    _lockedUntil = null;
                    _failedAttempts = 0;
                    return false;
                }
                return true;
            }
        }
    }

    /// <summary>锁定剩余秒数，未锁定时为 0</summary>
    public int LockRemainingSeconds
    {
        get
        {
            lock (_lock)
            {
                if (_lockedUntil == null) return 0;
                var remain = (_lockedUntil.Value - DateTime.UtcNow).TotalSeconds;
                return remain > 0 ? (int)Math.Ceiling(remain) : 0;
            }
        }
    }

    /// <summary>
    /// 校验密码并签发免密票据
    /// </summary>
    /// <param name="password">页面输入的密码</param>
    /// <param name="message">失败原因</param>
    public bool VerifyPassword(string? password, out string? ticket, out string? message)
    {
        ticket = null;
        message = null;

        if (!_options.Enabled)
        {
            message = "远程控制已关闭";
            return false;
        }

        if (IsLocked)
        {
            message = $"密码错误次数过多，请 {LockRemainingSeconds} 秒后重试";
            return false;
        }

        if (string.IsNullOrEmpty(password))
        {
            message = "请输入操作密码";
            return false;
        }

        if (!FixedTimeEquals(password, _options.Password))
        {
            lock (_lock)
            {
                _failedAttempts++;
                if (_failedAttempts >= Math.Max(1, _options.MaxAttempts))
                {
                    _lockedUntil = DateTime.UtcNow.AddMinutes(Math.Max(1, _options.LockMinutes));
                    _failedAttempts = 0;
                    message = $"密码错误次数过多，已锁定 {Math.Max(1, _options.LockMinutes)} 分钟";
                    _logger.LogWarning("废气处理控制密码连续错误，已锁定 {Minutes} 分钟", _options.LockMinutes);
                    return false;
                }

                message = $"操作密码错误，还可尝试 {Math.Max(1, _options.MaxAttempts) - _failedAttempts} 次";
            }
            _logger.LogWarning("废气处理控制密码校验失败");
            return false;
        }

        lock (_lock)
        {
            _failedAttempts = 0;
            _lockedUntil = null;

            ticket = GenerateTicket();
            _tickets[ticket] = DateTime.UtcNow.AddMinutes(Math.Max(1, _options.TicketMinutes));

            // 顺手清理过期票据，避免字典无限增长
            var expired = _tickets.Where(kv => kv.Value <= DateTime.UtcNow).Select(kv => kv.Key).ToList();
            foreach (var key in expired) _tickets.Remove(key);
        }

        _logger.LogInformation("废气处理控制密码校验通过，已签发免密票据（{Minutes} 分钟内有效）", TicketMinutes);
        return true;
    }

    /// <summary>
    /// 校验票据是否仍然有效
    /// </summary>
    public bool VerifyTicket(string? ticket, out string? message)
    {
        message = null;

        if (string.IsNullOrEmpty(ticket))
        {
            message = "请先输入操作密码";
            return false;
        }

        lock (_lock)
        {
            if (!_tickets.TryGetValue(ticket, out var expireAt))
            {
                message = "操作凭证无效，请重新输入密码";
                return false;
            }

            if (DateTime.UtcNow >= expireAt)
            {
                _tickets.Remove(ticket);
                message = "操作凭证已过期，请重新输入密码";
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// 执行一键启动 / 一键停止 / 故障复位
    /// </summary>
    /// <param name="action">start=一键启动，stop=一键停止，reset=故障复位</param>
    /// <param name="stationId">目标站点编号（1~4）</param>
    /// <param name="ct">取消令牌</param>
    public async Task<(bool Ok, string Message)> ExecuteAsync(string action, int stationId, CancellationToken ct = default)
    {
        if (!_options.Enabled)
            return (false, "远程控制已关闭");

        if (!ExhaustStations.IsValid(stationId))
            return (false, $"站点编号无效：{stationId}");

        byte code;
        switch (action?.ToLowerInvariant())
        {
            case "start": code = ExhaustCommandCode.Start; break;
            case "stop": code = ExhaustCommandCode.Stop; break;
            case "reset": code = ExhaustCommandCode.Reset; break;
            default: return (false, $"不支持的控制动作：{action}");
        }

        var current = _tcpService.GetLastData(stationId);
        if (current == null)
            return (false, $"{ExhaustStations.GetName(stationId)} 暂无数据，请确认设备通讯正常后再操作");

        // 联锁预判：与 PLC 程序段的条件保持一致
        var blockReason = CheckInterlock(code, current);
        if (blockReason != null)
            return (false, blockReason);

        var (accepted, sendMessage) = await _tcpService.SendCommandAsync(code, (byte)stationId, ct);
        return (accepted, sendMessage);
    }

    /// <summary>
    /// 联锁校验：条件与 PLC 程序段一致
    ///   故障复位：非系统运行 且 非急停 且 蜂鸣器
    ///   一键启动：非系统运行 且 非急停 且 非蜂鸣器
    ///   一键停止：系统运行
    /// </summary>
    private string? CheckInterlock(byte code, ExhaustData current)
    {
        // 过渡期：PLC 尚未上传 byte2 / byte3 状态字时，一个状态位都收不到，
        // 此时无法判断真实联锁条件，直接放行，避免按钮被永久禁用。
        // PLC 补齐状态字后该分支自然不再命中，联锁校验自动恢复。
        if (current.StatusBitsMissing)
        {
            _logger.LogWarning(
                "站点 {Station} 未收到状态字（byte2/byte3），跳过联锁预判直接下发命令 {Command}",
                current.StationId, ExhaustCommandCode.GetName(code));
            return null;
        }

        return code switch
        {
            ExhaustCommandCode.Reset when !current.CanReset =>
                current.SystemRunning ? "系统正在运行，请先执行一键停止后再复位"
                : current.EmergencyStop ? "急停按钮处于按下状态，请先旋起急停"
                : "当前无报警蜂鸣，无需复位",

            ExhaustCommandCode.Start when !current.CanStart =>
                current.SystemRunning ? "系统已在运行中，无需重复启动"
                : current.EmergencyStop ? "急停按钮处于按下状态，请先旋起急停"
                : "存在未复位报警（蜂鸣器响），请先执行故障复位",

            ExhaustCommandCode.Stop when !current.CanStop =>
                "系统当前未运行，无需停止",

            _ => null
        };
    }

    /// <summary>生成免密票据：加密随机数，避免可预测</summary>
    private static string GenerateTicket()
    {
        var bytes = new byte[24];
        RandomNumberGenerator.Fill(bytes);
        return Convert.ToHexString(bytes).ToLowerInvariant();
    }

    /// <summary>
    /// 定长比较，避免通过响应时间差异猜测密码
    /// </summary>
    private static bool FixedTimeEquals(string input, string expected)
    {
        var a = Encoding.UTF8.GetBytes(input);
        var b = Encoding.UTF8.GetBytes(expected ?? string.Empty);
        return CryptographicOperations.FixedTimeEquals(a, b);
    }
}