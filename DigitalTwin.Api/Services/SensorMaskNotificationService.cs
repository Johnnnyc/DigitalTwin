using DigitalTwin.Api.Hubs;
using DigitalTwin.Api.Models;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Options;

namespace DigitalTwin.Api.Services;

public class SensorMaskNotificationService : BackgroundService
{
    private readonly OpcUaService _opcUaService;
    private readonly OpcUaConfigService _opcUaConfigService;
    private readonly IHubContext<DigitalTwinHub> _hubContext;
    private readonly DingTalkService _dingTalkService;
    private readonly SensorMaskNotificationOptions _options;
    private readonly ILogger<SensorMaskNotificationService> _logger;

    private DateTime _lastSendTime = DateTime.MinValue;
    private DateTime _lastAttemptTime = DateTime.MinValue;
    private readonly HashSet<string> _sentSchedulesToday = new();
    private readonly object _scheduleLock = new();
    private DateOnly _lastDate = DateOnly.FromDateTime(DateTime.Now);

    public SensorMaskNotificationService(
        OpcUaService opcUaService,
        OpcUaConfigService opcUaConfigService,
        IHubContext<DigitalTwinHub> hubContext,
        DingTalkService dingTalkService,
        IOptions<SensorMaskNotificationOptions> options,
        ILogger<SensorMaskNotificationService> logger)
    {
        _opcUaService = opcUaService;
        _opcUaConfigService = opcUaConfigService;
        _hubContext = hubContext;
        _dingTalkService = dingTalkService;
        _options = options.Value;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _logger.LogInformation("传感器屏蔽通知服务已启动，模式: {Mode}，检查间隔: {Interval}s",
            _options.Mode, _options.CheckIntervalSeconds);

        if (_options.SendImmediately)
        {
            _logger.LogInformation("配置为立即推送，开始首次检查");
            try
            {
                await CheckAndNotifyAsync(stoppingToken);
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "首次检查失败，后续将按定时任务继续执行");
            }
        }

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var now = DateTime.Now;
                var today = DateOnly.FromDateTime(now);

                if (today != _lastDate)
                {
                    lock (_scheduleLock)
                    {
                        _sentSchedulesToday.Clear();
                    }
                    _lastDate = today;
                    _logger.LogInformation("新的一天，已清空定时推送记录，日期: {Date}", today);
                }

                if (ShouldTrigger(now))
                {
                    await CheckAndNotifyAsync(stoppingToken);
                }

                await Task.Delay(TimeSpan.FromSeconds(_options.CheckIntervalSeconds), stoppingToken);
            }
            catch (OperationCanceledException)
            {
                _logger.LogInformation("传感器屏蔽通知服务停止");
                break;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "传感器屏蔽通知服务异常，将在 {Interval}s 后重试",
                    _options.CheckIntervalSeconds);

                try
                {
                    await Task.Delay(TimeSpan.FromSeconds(_options.CheckIntervalSeconds), stoppingToken);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
            }
        }
    }

    private bool ShouldTrigger(DateTime now)
    {
        return _options.Mode switch
        {
            "Interval" => ShouldTriggerByInterval(now),
            "Scheduled" => ShouldTriggerBySchedule(now),
            "IntervalAndScheduled" => ShouldTriggerByInterval(now) || ShouldTriggerBySchedule(now),
            "Immediate" => false,
            _ => false
        };
    }

    private bool ShouldTriggerByInterval(DateTime now)
    {
        if (_options.IntervalMinutes <= 0)
            return false;

        if (IsInRetryCooldown(now))
            return false;

        var elapsed = now - _lastSendTime;
        return elapsed.TotalMinutes >= _options.IntervalMinutes;
    }

    private bool ShouldTriggerBySchedule(DateTime now)
    {
        if (IsInRetryCooldown(now))
            return false;

        lock (_scheduleLock)
        {
            foreach (var schedule in _options.Schedules)
            {
                if (_sentSchedulesToday.Contains(schedule)
                    || !TimeOnly.TryParse(schedule.Trim(), out var scheduleTime))
                {
                    continue;
                }

                var scheduledAt = now.Date.Add(scheduleTime.ToTimeSpan());

                if (now >= scheduledAt.AddMinutes(-_options.MatchWindowMinutes)
                    && now <= scheduledAt.AddMinutes(_options.CatchUpMinutes))
                {
                    return true;
                }
            }
        }

        return false;
    }

    private bool IsInRetryCooldown(DateTime now)
    {
        if (_options.RetryCooldownMinutes <= 0)
            return false;

        return (now - _lastAttemptTime).TotalMinutes < _options.RetryCooldownMinutes;
    }

    private async Task CheckAndNotifyAsync(CancellationToken cancellationToken)
    {
        var now = DateTime.Now;
        _lastAttemptTime = now;
        _logger.LogInformation("触发传感器屏蔽检查，时间: {Time}", now);

        var (allStations, maskedStations) = await ReadAllStationStatusesAsync(cancellationToken);
        var onlineCount = allStations.Count(s => s.Online);
        _logger.LogInformation("站点状态: 共{Total}个, 在线{Online}个, 屏蔽{Masked}个",
            allStations.Count, onlineCount, maskedStations.Count);

        if (maskedStations.Count == 0 && allStations.Count == 0)
        {
            _logger.LogWarning("未读取到任何站点状态（OPC UA 配置或连接异常），本次不发送，稍后重试");
            return;
        }

        bool sent;

        if (maskedStations.Count > 0)
        {
            sent = await SendMaskNotificationAsync(maskedStations, cancellationToken);
            _logger.LogInformation("屏蔽状态通知发送结果: {Result}，共 {Count} 个传感器处于屏蔽状态",
                sent ? "成功" : "失败", maskedStations.Count);
        }
        else if (onlineCount == 0)
        {
            _logger.LogWarning("所有站点均离线，发送OPC UA断连告警");
            sent = await SendOpcUaDisconnectedAlertAsync(allStations, cancellationToken);
        }
        else if (_options.SendAllClear)
        {
            _logger.LogInformation("无屏蔽站点，发送一切正常通知");
            sent = await SendAllClearMessageAsync(allStations, onlineCount, cancellationToken);
        }
        else
        {
            _logger.LogInformation("当前无传感器处于屏蔽状态，已配置跳过通知");
            sent = true;
        }

        if (sent)
        {
            _lastSendTime = now;
            MarkScheduleAsSent(now);
        }
        else
        {
            _logger.LogWarning("通知未送达，将在 {Cooldown} 分钟后自动重试", _options.RetryCooldownMinutes);
        }
    }

    private void MarkScheduleAsSent(DateTime now)
    {
        lock (_scheduleLock)
        {
            foreach (var schedule in _options.Schedules)
            {
                if (TimeOnly.TryParse(schedule.Trim(), out var scheduleTime)
                    && now >= now.Date.Add(scheduleTime.ToTimeSpan()).AddMinutes(-_options.MatchWindowMinutes))
                {
                    _sentSchedulesToday.Add(schedule);
                }
            }
        }
    }

    private async Task<(List<StationSensorStatus> AllStations, List<StationSensorStatus> MaskedStations)> ReadAllStationStatusesAsync(CancellationToken cancellationToken)
    {
        var allStations = new List<StationSensorStatus>();
        var readStationIds = new HashSet<int>();

        var allConfigMapping = _opcUaConfigService.GetStationConfigMapping();
        if (allConfigMapping.Count == 0)
        {
            _logger.LogWarning("没有可用的站点配置，无法检查屏蔽状态");
            return (allStations, allStations);
        }

        var hengliangMapping = _opcUaConfigService.GetStationConfigMappingByType("横梁");
        var qiaokeMapping = _opcUaConfigService.GetStationConfigMappingByType("桥壳");

        var hengliangTargetMapping = hengliangMapping.Count > 0 ? hengliangMapping : allConfigMapping;

        if (hengliangTargetMapping.Count > 0)
        {
            var hengliangStations = await _opcUaService.ReadHengliangStationsAsync(
                hengliangTargetMapping, cancellationToken);
            var values = hengliangStations.Values.ToList();

            foreach (var s in values)
            {
                readStationIds.Add(s.StationId);
            }

            allStations.AddRange(values);
        }

        if (qiaokeMapping.Count > 0)
        {
            var qiaokeOnlyMapping = qiaokeMapping
                .Where(kvp => !readStationIds.Contains(kvp.Key))
                .ToDictionary(kvp => kvp.Key, kvp => kvp.Value);

            if (qiaokeOnlyMapping.Count > 0)
            {
                var qiaokeStations = await _opcUaService.ReadHengliangStationsAsync(
                    qiaokeOnlyMapping, cancellationToken);
                allStations.AddRange(qiaokeStations.Values);
            }
        }

        var maskedStations = allStations.Where(s => s.Masked).ToList();
        return (allStations, maskedStations);
    }

    private async Task<bool> SendMaskNotificationAsync(
        List<StationSensorStatus> maskedStations,
        CancellationToken cancellationToken)
    {
        var stationConfigMapping = _opcUaConfigService.GetStationConfigMapping();

        var notificationData = maskedStations
            .OrderBy(s => s.StationId)
            .Select(s =>
            {
                stationConfigMapping.TryGetValue(s.StationId, out var cfg);
                return new
                {
                    s.StationId,
                    StationName = cfg?.StationName ?? $"单元{s.StationId}",
                    s.Masked,
                    s.Online,
                    s.MaskStartTime,
                    s.MaskDurationText
                };
            });

        try
        {
            await _hubContext.Clients.All.SendAsync(
                "SensorMaskNotification", notificationData, cancellationToken);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "SignalR 推送屏蔽通知失败，不影响钉钉发送");
        }

        var markdownText = BuildDingTalkMarkdown(maskedStations, stationConfigMapping);
        return await _dingTalkService.SendMarkdownAsync(
            "传感器屏蔽状态报告", markdownText, cancellationToken);
    }

    private async Task<bool> SendAllClearMessageAsync(
        List<StationSensorStatus> allStations,
        int onlineCount,
        CancellationToken cancellationToken)
    {
        var stationConfigMapping = _opcUaConfigService.GetStationConfigMapping();
        var markdownText = BuildAllClearMarkdown(allStations, onlineCount, stationConfigMapping);
        return await _dingTalkService.SendMarkdownAsync(
            "传感器状态报告-一切正常", markdownText, cancellationToken);
    }

    private async Task<bool> SendOpcUaDisconnectedAlertAsync(
        List<StationSensorStatus> allStations,
        CancellationToken cancellationToken)
    {
        var stationConfigMapping = _opcUaConfigService.GetStationConfigMapping();
        var markdownText = BuildOpcUaDisconnectedMarkdown(allStations, stationConfigMapping);
        return await _dingTalkService.SendMarkdownAsync(
            "OPC UA断连告警", markdownText, cancellationToken);
    }

    private static string BuildAllClearMarkdown(
        List<StationSensorStatus> allStations,
        int onlineCount,
        Dictionary<int, OpcUaEndpointConfig> stationConfigMapping)
    {
        var now = DateTime.Now;
        var offlineCount = allStations.Count - onlineCount;
        var sb = new System.Text.StringBuilder();

        sb.AppendLine("---");
        sb.AppendLine("#### ✅ 传感器状态报告");
        sb.AppendLine("---");
        sb.AppendLine();
        sb.AppendLine(
            $"> 时间 **{now:yyyy-MM-dd HH:mm}** ｜ 当前无传感器处于屏蔽状态");
        sb.AppendLine();
        sb.AppendLine($"- 总单元数：**{allStations.Count}**");
        sb.AppendLine($"- 在线：**{onlineCount}** 🟢");
        if (offlineCount > 0)
        {
            sb.AppendLine($"- 离线：**{offlineCount}** 🔴");
            sb.AppendLine();
            var offlineStations = allStations.Where(s => !s.Online).OrderBy(s => s.StationId);
            foreach (var s in offlineStations)
            {
                stationConfigMapping.TryGetValue(s.StationId, out var cfg);
                var name = cfg?.StationName ?? $"单元{s.StationId}";
                sb.AppendLine($"- 🔴 {name}（离线）");
            }
        }
        sb.AppendLine();
        sb.AppendLine("---");
        sb.AppendLine("**📋 系统运行正常，无需处理。**");

        return sb.ToString();
    }

    private static string BuildOpcUaDisconnectedMarkdown(
        List<StationSensorStatus> allStations,
        Dictionary<int, OpcUaEndpointConfig> stationConfigMapping)
    {
        var now = DateTime.Now;
        var sb = new System.Text.StringBuilder();

        sb.AppendLine("---");
        sb.AppendLine("#### 🚨 OPC UA 断连告警");
        sb.AppendLine("---");
        sb.AppendLine();
        sb.AppendLine(
            $"> 时间 **{now:yyyy-MM-dd HH:mm}** ｜ 所有 {allStations.Count} 个站点均离线");
        sb.AppendLine();
        sb.AppendLine("| 单元名称 | 状态 |");
        sb.AppendLine("| :--- | :---: |");

        foreach (var s in allStations.OrderBy(s => s.StationId))
        {
            stationConfigMapping.TryGetValue(s.StationId, out var cfg);
            var name = cfg?.StationName ?? $"单元{s.StationId}";
            sb.AppendLine($"| {name} | 🔴 离线 |");
        }

        sb.AppendLine();
        sb.AppendLine("---");
        sb.AppendLine("**⚠️ 无法获取传感器屏蔽状态，请检查 OPC UA 服务器连接！**");

        return sb.ToString();
    }

    private static string BuildDingTalkMarkdown(
        List<StationSensorStatus> maskedStations,
        Dictionary<int, OpcUaEndpointConfig> stationConfigMapping)
    {
        var now = DateTime.Now;
        var sb = new System.Text.StringBuilder();

        sb.AppendLine("---");
        sb.AppendLine("#### ⚠️ 传感器屏蔽状态报告");
        sb.AppendLine("---");
        sb.AppendLine();
        sb.AppendLine(
            $"> 时间 **{now:yyyy-MM-dd HH:mm}** ｜ 当前屏蔽 **{maskedStations.Count}** 个单元");
        sb.AppendLine();
        sb.AppendLine("| 单元名称 | 已屏蔽时长 | 状态 |");
        sb.AppendLine("| :--- | :---: | :---: |");

        foreach (var s in maskedStations.OrderBy(s => s.StationId))
        {
            stationConfigMapping.TryGetValue(s.StationId, out var cfg);
            var name = cfg?.StationName ?? $"单元{s.StationId}";
            var duration = s.MaskDurationText ?? "—";
            var statusIcon = s.Online ? "🟢" : "🔴";
            var statusText = s.Online ? "在线" : "离线";
            sb.AppendLine($"| {name} | {duration} | {statusIcon} {statusText} |");
        }

        sb.AppendLine();
        sb.AppendLine("---");
        sb.AppendLine(
            $"**📋 共计 {maskedStations.Count} 个单元处于屏蔽状态，请及时处理。**");

        return sb.ToString();
    }
}