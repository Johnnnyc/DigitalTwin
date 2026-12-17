using System.Net.Sockets;
using DigitalTwin.Api.Models;
using Microsoft.Extensions.Options;

namespace DigitalTwin.Api.Services;

/// <summary>
/// 废气处理设备独立 TCP 数据采集服务（被动接收模式）
/// 设计要点：
///   1. 现场设备是【主动推送】的：建立 TCP 连接后无需发送任何请求，
///      设备按固定周期自行下发 74 字节数据帧（37 个寄存器），
///      因此这里不做 Modbus 轮询，只被动接收并解析；
///   2. 与 COM3 串口总线完全隔离，废气数据不走串口，避免大帧挤占串口带宽、
///      影响凸焊单元与温湿度传感器的采集节奏；
///   3. 每帧 74 字节（37 个寄存器）：前 72 字节（18 DW / 36 个寄存器）为点位数据，
///      末尾 2 字节为站点编号（1~4），站点编号决定该帧归属哪台除尘设备；
///   4. 连接参数全部来自 appsettings.json 的 ExhaustTcp 配置节点，
///      现场只需改配置，无需改代码；
///   5. 解析、校验、模型均复用 ExhaustFrameParser，上层缓存、写库、
///      SignalR 推送、前端 DW 表均无需改动。
/// </summary>
public class ExhaustTcpService : IDisposable
{
    /// <summary>单帧字节数：37 个寄存器 × 2 字节</summary>
    public const int FrameLength = ExhaustFrameParser.RegisterCount * 2;

    /// <summary>站点编号在帧内的字节偏移（第 37 个寄存器）</summary>
    public const int StationOffset = ExhaustFrameParser.StationOffset;

    private readonly ILogger<ExhaustTcpService> _logger;
    private readonly ExhaustTcpOptions _options;
    private readonly object _lock = new();

    /// <summary>写通道独立加锁，避免多站点并发下发时命令帧互相穿插</summary>
    private readonly SemaphoreSlim _writeLock = new(1, 1);

    /// <summary>
    /// 最近一次实际下发命令的时间点（UTC）
    /// 所有站点共用同一条 TCP 连接与 PLC 接收区，因此节流按全局窗口计算：
    /// PLC 每 8 秒才读一次，窗口内任何站点的命令都顺延到下一个窗口
    /// 读写均需在 _commandLock 内进行
    /// </summary>
    private DateTime _lastCommandSentAtUtc = DateTime.MinValue;

    /// <summary>
    /// 待下发命令队列：窗口内到达的命令先排队，由后台泵在下一个 8 秒窗口自动下发，
    /// 保证 PLC 接收区里同一时刻只有一帧，避免多帧堆积被一次性读走造成解析错位
    /// 同一站点只保留最新一条命令，连续点击不会累积多帧
    /// </summary>
    private readonly List<PendingCommand> _pendingCommands = new();

    /// <summary>保护 _pendingCommands 与 _lastCommandSentAtUtc</summary>
    private readonly object _commandLock = new();

    /// <summary>命令队列有新命令到达的唤醒信号（最大计数 1，仅用于唤醒，不承载队列长度）</summary>
    private readonly SemaphoreSlim _commandSignal = new(0, 1);

    private int _pumpStarted;
    private CancellationTokenSource? _pumpCts;
    private Task? _pumpTask;

    /// <summary>排队中的一条命令</summary>
    private sealed record PendingCommand(byte CommandCode, byte StationId, DateTime EnqueuedAtUtc);

    private TcpClient? _client;
    private NetworkStream? _stream;
    private string? _connectedIp;
    private int _connectedPort;
    private bool _isConnected;

    /// <summary>各站点最近一次成功解析的数据，键为站点编号（1~4）</summary>
    private readonly Dictionary<int, ExhaustData> _lastDataByStation = new();

    /// <summary>各站点最近一次成功收数时间</summary>
    private readonly Dictionary<int, DateTime> _lastReceiveTime = new();

    private string? _lastErrorMessage;

    private CancellationTokenSource? _cts;
    private Task? _loopTask;
    private int _started;

    /// <summary>当前生效的通道配置</summary>
    public ExhaustTcpOptions Options => _options;

    /// <summary>是否已连接</summary>
    public bool IsConnected
    {
        get { lock (_lock) return _isConnected; }
    }

    /// <summary>最近一次成功解析的数据（任意站点，无数据时为 null）</summary>
    public ExhaustData? LastData
    {
        get
        {
            lock (_lock)
            {
                return _lastDataByStation.Count == 0
                    ? null
                    : _lastDataByStation.Values.OrderByDescending(d => d.Timestamp).First();
            }
        }
    }

    /// <summary>按站点编号取最近一帧数据，未采集到该站点时返回 null</summary>
    public ExhaustData? GetLastData(int stationId)
    {
        lock (_lock)
        {
            return _lastDataByStation.TryGetValue(stationId, out var data) ? data : null;
        }
    }

    /// <summary>已采集到的站点编号列表</summary>
    public IReadOnlyList<int> ActiveStations
    {
        get { lock (_lock) return _lastDataByStation.Keys.OrderBy(k => k).ToList(); }
    }

    /// <summary>最近一次失败原因，便于页面/日志定位通讯问题</summary>
    public string? LastErrorMessage
    {
        get { lock (_lock) return _lastErrorMessage; }
    }

    /// <summary>数据到达事件：每成功接收、解析并校验一帧后触发</summary>
    public event EventHandler<ExhaustData>? ExhaustDataReceived;

    public ExhaustTcpService(ILogger<ExhaustTcpService> logger, IOptions<ExhaustTcpOptions> options)
    {
        _logger = logger;
        _options = options.Value;
    }

    /// <summary>
    /// 确保接收循环已启动。设备为主动推送模式，无需发送请求，
    /// 该方法只负责拉起后台监听任务，可重复调用。
    /// </summary>
    public Task ReadOnceAsync()
    {
        EnsureStarted();
        return Task.CompletedTask;
    }

    /// <summary>启动后台接收循环（幂等，只启动一次）</summary>
    private void EnsureStarted()
    {
        if (Interlocked.CompareExchange(ref _started, 1, 0) != 0) return;

        _cts = new CancellationTokenSource();
        var token = _cts.Token;
        _loopTask = Task.Run(() => ListenLoopAsync(token), token);
        _logger.LogInformation("废气处理 TCP 接收循环已启动 {Ip}:{Port}", _options.Ip, _options.Port);
    }

    /// <summary>
    /// 外层循环：连接 → 持续接收 → 断线后按退避间隔重连
    /// </summary>
    private async Task ListenLoopAsync(CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            try
            {
                if (!await ConnectAsync(token))
                {
                    await Task.Delay(TimeSpan.FromSeconds(Math.Max(1, _options.RetryIntervalSeconds)), token);
                    continue;
                }

                await ReceiveLoopAsync(token);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (Exception ex)
            {
                lock (_lock) _lastErrorMessage = $"接收异常: {ex.Message}";
                _logger.LogWarning(ex, "废气处理 TCP 接收异常 {Ip}:{Port}", _options.Ip, _options.Port);
            }
            finally
            {
                CloseClient();
            }

            if (token.IsCancellationRequested) break;

            _logger.LogWarning("废气处理 TCP 连接断开，{Seconds} 秒后重连 {Ip}:{Port}",
                _options.RetryIntervalSeconds, _options.Ip, _options.Port);

            try
            {
                await Task.Delay(TimeSpan.FromSeconds(Math.Max(1, _options.RetryIntervalSeconds)), token);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }

    /// <summary>建立 TCP 连接</summary>
    private async Task<bool> ConnectAsync(CancellationToken token)
    {
        var ipAddress = _options.Ip;
        var port = _options.Port;

        try
        {
            var client = new TcpClient { NoDelay = true };
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(token);
            timeoutCts.CancelAfter(Math.Max(500, _options.ConnectTimeoutMs));

            await client.ConnectAsync(ipAddress, port, timeoutCts.Token);

            var stream = client.GetStream();
            lock (_lock)
            {
                _client = client;
                _stream = stream;
                _connectedIp = ipAddress;
                _connectedPort = port;
                _isConnected = true;
                _lastErrorMessage = null;
            }

            _logger.LogInformation("废气处理 TCP 已连接 {Ip}:{Port}，等待设备主动推送数据", ipAddress, port);
            return true;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            lock (_lock) _lastErrorMessage = $"TCP连接失败: {ex.Message}";
            _logger.LogWarning("废气处理 TCP 连接失败 {Ip}:{Port}：{Message}", ipAddress, port, ex.Message);
            CloseClient();
            return false;
        }
    }

    /// <summary>
    /// 接收循环：按帧长 74 字节（37 个寄存器）切分数据流，逐帧解析、校验、缓存并推送
    /// </summary>
    private async Task ReceiveLoopAsync(CancellationToken token)
    {
        NetworkStream stream;
        lock (_lock) stream = _stream!;
        if (stream == null) return;

        var buffer = new byte[FrameLength * 16];
        var filled = 0;

        while (!token.IsCancellationRequested)
        {
            var read = await stream.ReadAsync(buffer.AsMemory(filled, buffer.Length - filled), token);
            if (read <= 0)
                throw new IOException("连接被设备关闭");

            filled += read;

            // 帧对齐：站点编号非法说明数据流错位，丢弃 1 字节重新寻找帧头
            while (filled >= FrameLength)
            {
                var station = (buffer[StationOffset] << 8) | buffer[StationOffset + 1];
                if (!IsValidStation(station))
                {
                    Buffer.BlockCopy(buffer, 1, buffer, 0, filled - 1);
                    filled -= 1;
                    continue;
                }

                var raw = new byte[FrameLength];
                Buffer.BlockCopy(buffer, 0, raw, 0, FrameLength);
                HandleFrame(raw, (byte)station);

                var remain = filled - FrameLength;
                if (remain > 0)
                    Buffer.BlockCopy(buffer, FrameLength, buffer, 0, remain);
                filled = remain;
            }

            // 缓冲区写满仍未凑出合法帧，直接清空，避免后续读取越界
            if (filled >= buffer.Length)
                filled = 0;
        }
    }

    /// <summary>站点编号是否在配置允许的范围内</summary>
    private bool IsValidStation(int station)
    {
        if (station < 1 || station > 247) return false;

        var stations = _options.GetEffectiveStations();
        return stations.Length == 0 || stations.Contains((byte)station);
    }

    /// <summary>解析单帧数据，校验通过后缓存并触发推送</summary>
    private void HandleFrame(byte[] raw, byte station)
    {
        var data = ExhaustFrameParser.Parse(raw, station);
        if (data == null)
        {
            lock (_lock) _lastErrorMessage = $"站点{station}数据解析失败：字节数不足（{raw.Length} 字节）";
            _logger.LogWarning("废气处理帧解析失败，站点={Station} 字节数={Length}", station, raw.Length);
            return;
        }

        ExhaustData? last;
        lock (_lock) last = _lastDataByStation.TryGetValue(data.StationId, out var prev) ? prev : null;

        if (!ExhaustFrameParser.Validate(data, last, out var reason))
        {
            lock (_lock) _lastErrorMessage = $"站点{station}数据校验未通过: {reason}";
            _logger.LogWarning("废气处理帧校验未通过，站点={Station} 原因={Reason}", station, reason);
            return;
        }

        lock (_lock)
        {
            _lastDataByStation[data.StationId] = data;
            _lastReceiveTime[data.StationId] = DateTime.UtcNow;
            _lastErrorMessage = null;
        }

        _logger.LogDebug("废气处理 TCP 收到站点{Station} 数据：温度={Temperature}℃ 频率={FanFreq}Hz 电流={Current}A 电能={Energy}kWh",
            data.StationId, data.ExhaustTemperature, data.FanFrequency, data.FanCurrent, data.EnergyKwh);

        ExhaustDataReceived?.Invoke(this, data);
    }

    /// <summary>
    /// 下发远程控制命令
    /// 与数据接收共用同一条 TCP 连接：设备为主动推送模式，写命令不会打断接收流，
    /// PLC 侧把收到的字节按 int 数组解析，比对固定头 [99,99,99,命令码,站点号]，
    /// 匹配后按命令码置位/复位系统运行位
    /// 注意：每个值必须写成 2 字节大端整数，整帧 10 字节；只发 5 字节会让 PLC
    /// 把相邻两个值拼成一个 2 万多的数，命令必然不生效
    /// 只下发单帧：PLC 每 8 秒才读一次接收区，重复发送会让多余帧堆在缓冲区，
    /// 被 PLC 当作下一周期数据读取，反而导致解析窗口错位
    /// 排队节流：命令不丢弃，按到达顺序排队，每个 8 秒窗口只放行一帧；
    /// 窗口内其它站点的命令顺延到下一个窗口，连续点击同站点则只保留最新一条
    /// </summary>
    /// <param name="commandCode">命令码：99=故障复位，100=一键启动，101=一键停止</param>
    /// <param name="stationId">目标站点编号（1~4）</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>Ok=是否已受理；Message=受理说明或失败原因</returns>
    public Task<(bool Ok, string Message)> SendCommandAsync(byte commandCode, byte stationId, CancellationToken ct = default)
    {
        if (!IsValidStation(stationId))
        {
            _logger.LogWarning("废气处理控制命令被拒绝：站点编号 {Station} 无效", stationId);
            return Task.FromResult<(bool, string)>((false, $"站点编号 {stationId} 无效"));
        }

        EnsurePumpStarted();

        var interval = TimeSpan.FromSeconds(Math.Max(1, _options.CommandIntervalSeconds));
        var waitSeconds = 0d;

        lock (_commandLock)
        {
            var existingIndex = _pendingCommands.FindIndex(c => c.StationId == stationId);
            var command = new PendingCommand(commandCode, stationId, DateTime.UtcNow);

            int position;
            if (existingIndex >= 0)
            {
                _pendingCommands[existingIndex] = command;
                position = existingIndex;
                _logger.LogInformation("废气处理控制命令已排队（同站点命令被替换）：{Command} → 站点{Station}，队列第 {Position} 位",
                    ExhaustCommandCode.GetName(commandCode), stationId, position + 1);
            }
            else
            {
                _pendingCommands.Add(command);
                position = _pendingCommands.Count - 1;
                _logger.LogInformation("废气处理控制命令已排队：{Command} → 站点{Station}，队列第 {Position} 位",
                    ExhaustCommandCode.GetName(commandCode), stationId, position + 1);
            }

            var now = DateTime.UtcNow;
            var due = _lastCommandSentAtUtc + interval;
            var firstDelay = due > now ? (due - now).TotalSeconds : 0d;
            waitSeconds = firstDelay + position * interval.TotalSeconds;
        }

        ReleaseCommandSignal();

        var message = waitSeconds <= 0.5
            ? $"{ExhaustStations.GetName(stationId)}「{ExhaustCommandCode.GetName(commandCode)}」命令已下发"
            : $"{ExhaustStations.GetName(stationId)}「{ExhaustCommandCode.GetName(commandCode)}」命令已排队，约 {Math.Ceiling(waitSeconds)} 秒后下发";

        return Task.FromResult<(bool, string)>((true, message));
    }

    /// <summary>启动命令下发泵（幂等，只启动一次）</summary>
    private void EnsurePumpStarted()
    {
        if (Interlocked.CompareExchange(ref _pumpStarted, 1, 0) != 0) return;

        _pumpCts = new CancellationTokenSource();
        var token = _pumpCts.Token;
        _pumpTask = Task.Run(() => CommandPumpLoopAsync(token), token);
        _logger.LogInformation("废气处理控制命令下发泵已启动，下发间隔 {Seconds} 秒", _options.CommandIntervalSeconds);
    }

    /// <summary>
    /// 唤醒下发泵。信号量上限为 1 且仅用于唤醒，
    /// 若计数已满说明泵尚未处理，无需重复唤醒，此时 Release 会抛出异常，直接忽略
    /// </summary>
    private void ReleaseCommandSignal()
    {
        try { _commandSignal.Release(); }
        catch (SemaphoreFullException) { }
    }

    /// <summary>
    /// 命令下发泵：按队列顺序出队，保证任意两次实际下发之间至少间隔一个窗口，
    /// 从而让 PLC 每个读取周期只看到一帧
    /// </summary>
    private async Task CommandPumpLoopAsync(CancellationToken token)
    {
        var interval = TimeSpan.FromSeconds(Math.Max(1, _options.CommandIntervalSeconds));

        while (!token.IsCancellationRequested)
        {
            try
            {
                TimeSpan delay;
                bool hasPending;

                lock (_commandLock)
                {
                    hasPending = _pendingCommands.Count > 0;
                    var due = _lastCommandSentAtUtc + interval;
                    var now = DateTime.UtcNow;
                    delay = due > now ? due - now : TimeSpan.Zero;
                }

                if (!hasPending)
                {
                    await _commandSignal.WaitAsync(token);
                    continue;
                }

                if (delay > TimeSpan.Zero)
                {
                    await _commandSignal.WaitAsync(delay, token);
                    continue;
                }

                PendingCommand? command;
                lock (_commandLock)
                {
                    if (_pendingCommands.Count == 0) continue;
                    command = _pendingCommands[0];
                    _pendingCommands.RemoveAt(0);
                }

                await SendFrameDirectAsync(command, token);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "废气处理控制命令下发泵异常");
            }
        }
    }

    /// <summary>实际写出一帧命令，成功后刷新窗口时间戳</summary>
    private async Task SendFrameDirectAsync(PendingCommand command, CancellationToken ct)
    {
        var frame = ExhaustCommandFrame.Build(command.CommandCode, command.StationId);

        await _writeLock.WaitAsync(ct);
        try
        {
            NetworkStream? stream;
            lock (_lock) stream = _stream;

            if (stream == null || !IsConnected)
            {
                _logger.LogWarning("废气处理控制命令下发失败：TCP 未连接（{Command} → 站点{Station}）",
                    ExhaustCommandCode.GetName(command.CommandCode), command.StationId);
                return;
            }

            await stream.WriteAsync(frame.AsMemory(), ct);
            await stream.FlushAsync(ct);

            lock (_commandLock) _lastCommandSentAtUtc = DateTime.UtcNow;

            _logger.LogInformation("废气处理控制命令已下发：{Command}({Code}) → 站点{Station} int=[{Values}] 字节={Frame}",
                ExhaustCommandCode.GetName(command.CommandCode), command.CommandCode, command.StationId,
                ExhaustCommandFrame.ToDisplay(frame), ExhaustCommandFrame.ToHex(frame));
        }
        catch (Exception ex)
        {
            lock (_lock) _lastErrorMessage = $"控制命令下发失败: {ex.Message}";
            _logger.LogWarning(ex, "废气处理控制命令下发异常：{Command} → 站点{Station}",
                ExhaustCommandCode.GetName(command.CommandCode), command.StationId);
        }
        finally
        {
            _writeLock.Release();
        }
    }

    private void CloseClient()
    {
        lock (_lock)
        {
            try { _stream?.Dispose(); }
            catch (Exception ex) { _logger.LogDebug(ex, "关闭废气处理 TCP 流时出现异常"); }

            try { _client?.Close(); }
            catch (Exception ex) { _logger.LogDebug(ex, "关闭废气处理 TCP 连接时出现异常"); }

            _stream = null;
            _client = null;
            _isConnected = false;
            _connectedIp = null;
            _connectedPort = 0;
        }
    }

    public void Dispose()
    {
        try
        {
            _pumpCts?.Cancel();
            _pumpTask?.Wait(TimeSpan.FromSeconds(3));
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "停止废气处理命令下发泵时出现异常");
        }

        try
        {
            _cts?.Cancel();
            _loopTask?.Wait(TimeSpan.FromSeconds(3));
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "停止废气处理 TCP 接收循环时出现异常");
        }

        _pumpCts?.Dispose();
        _commandSignal.Dispose();
        _cts?.Dispose();
        _writeLock.Dispose();
        CloseClient();
    }
}