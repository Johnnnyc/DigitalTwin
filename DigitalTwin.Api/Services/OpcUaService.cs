using System.Collections.Concurrent;
using Opc.Ua;
using Opc.Ua.Client;
using Opc.Ua.Configuration;
using StatusCode = Opc.Ua.StatusCode;
using DigitalTwin.Api.Models;

namespace DigitalTwin.Api.Services;

public class OpcUaService : IDisposable
{
    private readonly ILogger<OpcUaService> _logger;
    private readonly OpcUaConfigService? _configService;
    private readonly ConcurrentDictionary<string, Session> _sessions = new();
    private readonly ConcurrentDictionary<string, SemaphoreSlim> _endpointReadLocks = new();
    private readonly ConcurrentDictionary<string, SemaphoreSlim> _reconnectGates = new();
    private readonly ConcurrentDictionary<string, CachedNodeValue> _valueCache = new();
    private readonly Dictionary<int, DateTime> _maskStartTimes = new();
    private readonly object _maskLock = new();
    private readonly object _reconnectLock = new();
    private readonly HashSet<string> _reconnecting = new();
    private readonly int _operationTimeoutMs;
    private readonly int _cacheTtlMs;
    private readonly int _maxConcurrentEndpointReads;
    private List<OpcUaEndpointConfig> _endpointConfigs = new();

    public OpcUaService(
        ILogger<OpcUaService> logger,
        OpcUaConfigService? configService = null,
        IConfiguration? configuration = null)
    {
        _logger = logger;
        _configService = configService;
        _operationTimeoutMs = Math.Clamp(
            configuration?.GetValue<int?>("OpcUa:OperationTimeoutMs") ?? 15000, 1000, 120000);
        _cacheTtlMs = Math.Clamp(
            configuration?.GetValue<int?>("OpcUa:CacheTtlMs") ?? 2500, 0, 60000);
        _maxConcurrentEndpointReads = Math.Clamp(
            configuration?.GetValue<int?>("OpcUa:MaxConcurrentEndpointReads") ?? 8, 1, 32);
    }

    public void LoadEndpointConfigs(List<OpcUaEndpointConfig> configs)
    {
        _endpointConfigs = configs;
        _logger.LogInformation("已加载 {Count} 个OPC UA端点配置", configs.Count);
    }

    public async Task<bool> ConnectAsync(CancellationToken cancellationToken = default)
    {
        if (_configService == null || _configService.EndpointConfigs.Count == 0)
        {
            _logger.LogWarning("没有可用的OPC UA配置");
            return false;
        }

        var enabledConfigs = _configService.EndpointConfigs.Where(c => c.Enabled).ToList();
        if (enabledConfigs.Count == 0)
        {
            _logger.LogWarning("没有启用的OPC UA端点配置");
            return false;
        }

        // 按服务器地址分组，同一个服务器只连接一次
        var serverGroups = enabledConfigs.GroupBy(c => c.EndpointUrl).ToList();
        _logger.LogInformation("发现 {ServerCount} 个唯一OPC UA服务器，共 {ConfigCount} 个站点配置",
            serverGroups.Count, enabledConfigs.Count);

        // 打印所有服务器地址
        foreach (var group in serverGroups)
        {
            var stationNames = string.Join(", ", group.Select(c => $"{c.StationName}(ID:{c.Id})"));
            _logger.LogInformation("服务器: {Endpoint} -> 站点: [{Stations}]", group.Key, stationNames);
        }

        int successCount = 0;

        foreach (var group in serverGroups)
        {
            var endpointUrl = group.Key;
            var stationNames = string.Join(", ", group.Select(c => c.StationName));

            if (string.IsNullOrEmpty(endpointUrl))
            {
                _logger.LogWarning("端点配置服务器地址为空，跳过站点: {Stations}", stationNames);
                continue;
            }

            // 如果已经连接过这个服务器，跳过
            if (_sessions.ContainsKey(endpointUrl))
            {
                _logger.LogDebug("服务器已连接，跳过: {Endpoint}", endpointUrl);
                successCount++;
                continue;
            }

            try
            {
                _logger.LogInformation("开始连接OPC UA服务器: {Endpoint} (站点: {Stations})", endpointUrl, stationNames);

                // 测试网络连通性
                try
                {
                    var uri = new Uri(endpointUrl);
                    using var tcpClient = new System.Net.Sockets.TcpClient();
                    var connectTask = tcpClient.ConnectAsync(uri.Host, uri.Port);
                    if (await System.Threading.Tasks.Task.WhenAny(connectTask, System.Threading.Tasks.Task.Delay(5000)) == connectTask)
                    {
                        await connectTask;
                        _logger.LogInformation("网络连通性测试成功: {Host}:{Port}", uri.Host, uri.Port);
                        tcpClient.Close();
                    }
                    else
                    {
                        _logger.LogError("网络连通性测试超时: {Host}:{Port}，请检查网络或防火墙设置", uri.Host, uri.Port);
                        continue;
                    }
                }
                catch (Exception netEx)
                {
                    _logger.LogError(netEx, "网络连通性测试失败: {Endpoint}", endpointUrl);
                    continue;
                }

                var appConfig = new ApplicationConfiguration()
                {
                    ApplicationName = "DigitalTwinOpcUaClient",
                    ApplicationUri = Utils.Format("urn:{0}:DigitalTwinOpcUaClient", System.Net.Dns.GetHostName()),
                    ApplicationType = ApplicationType.Client,
                    SecurityConfiguration = new SecurityConfiguration
                    {
                        ApplicationCertificate = new CertificateIdentifier { StoreType = CertificateStoreType.Directory, StorePath = "%CommonApplicationData%\\OPC Foundation\\CertificateStores\\MachineDefault" },
                        TrustedIssuerCertificates = new CertificateTrustList { StoreType = CertificateStoreType.Directory, StorePath = "%CommonApplicationData%\\OPC Foundation\\CertificateStores\\UA Certificate Authorities" },
                        TrustedPeerCertificates = new CertificateTrustList { StoreType = CertificateStoreType.Directory, StorePath = "%CommonApplicationData%\\OPC Foundation\\CertificateStores\\UA Applications" },
                        RejectedCertificateStore = new CertificateTrustList { StoreType = CertificateStoreType.Directory, StorePath = "%CommonApplicationData%\\OPC Foundation\\CertificateStores\\RejectedCertificates" },
                        AutoAcceptUntrustedCertificates = true,
                        AddAppCertToTrustedStore = true
                    },
                    TransportQuotas = new TransportQuotas { OperationTimeout = _operationTimeoutMs },
                    ClientConfiguration = new ClientConfiguration { DefaultSessionTimeout = 60000 },
                    TraceConfiguration = new TraceConfiguration()
                };

                await appConfig.Validate(ApplicationType.Client).ConfigureAwait(false);
                _logger.LogDebug("配置验证通过: {Endpoint}", endpointUrl);

                if (appConfig.SecurityConfiguration.AutoAcceptUntrustedCertificates)
                {
                    appConfig.CertificateValidator.CertificateValidation += (s, e) =>
                    {
                        _logger.LogDebug("证书验证: {Error}", e.Error?.StatusCode);
                        e.Accept = (e.Error.StatusCode.Code == Opc.Ua.StatusCodes.BadCertificateUntrusted);
                    };
                }

                var application = new ApplicationInstance
                {
                    ApplicationName = "DigitalTwinOpcUaClient",
                    ApplicationType = ApplicationType.Client,
                    ApplicationConfiguration = appConfig
                };

                await application.CheckApplicationInstanceCertificate(false, 2048).ConfigureAwait(false);
                _logger.LogDebug("证书检查通过: {Endpoint}", endpointUrl);

                _logger.LogInformation("正在发现端点: {Endpoint}", endpointUrl);
                var selectedEndpoint = CoreClientUtils.SelectEndpoint(endpointUrl, false, _operationTimeoutMs);
                _logger.LogInformation("端点选择成功: {Endpoint}, 安全策略: {SecurityPolicy}", endpointUrl, selectedEndpoint?.SecurityPolicyUri);

                var endpointConfig = EndpointConfiguration.Create(appConfig);
                var endpoint = new ConfiguredEndpoint(null, selectedEndpoint, endpointConfig);

                _logger.LogInformation("正在创建会话: {Endpoint}", endpointUrl);
                var session = await Session.Create(
                    appConfig,
                    endpoint,
                    false,
                    "DigitalTwinSession",
                    60000,
                    null,
                    null,
                    cancellationToken).ConfigureAwait(false);

                _sessions[endpointUrl] = session;
                RegisterKeepAliveHandler(endpointUrl, session);
                successCount++;

                _logger.LogInformation("OPC UA 服务器已连接: {Endpoint} (包含站点: {Stations})", endpointUrl, stationNames);
            }
            catch (Opc.Ua.ServiceResultException sre)
            {
                _logger.LogError(sre, "OPC UA 连接失败 (ServiceResultException): {Endpoint} (站点: {Stations}), 状态码: {StatusCode}, 错误信息: {Message}", 
                    endpointUrl, stationNames, sre.StatusCode, sre.Message);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "OPC UA 连接失败: {Endpoint} (站点: {Stations}), 异常类型: {ExceptionType}", 
                    endpointUrl, stationNames, ex.GetType().Name);
            }
        }

        _logger.LogInformation("OPC UA 连接完成: 成功连接 {Success}/{Total} 个服务器", successCount, serverGroups.Count);
        return successCount > 0;
    }

    private async Task<bool> EnsureConnectedAsync(string endpointUrl, CancellationToken cancellationToken = default)
    {
        if (_sessions.TryGetValue(endpointUrl, out var session) && session != null && session.Connected)
        {
            return true;
        }

        var gate = _reconnectGates.GetOrAdd(endpointUrl, _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_sessions.TryGetValue(endpointUrl, out session) && session != null && session.Connected)
            {
                return true;
            }

            _logger.LogWarning("OPC UA服务器未连接或已断开: {Endpoint}，尝试重新连接", endpointUrl);

            if (_sessions.ContainsKey(endpointUrl))
            {
                InvalidateSession(endpointUrl);
            }

            var config = _configService?.EndpointConfigs.FirstOrDefault(c => c.EndpointUrl == endpointUrl);
            if (config == null)
            {
                _logger.LogError("找不到端点配置: {Endpoint}", endpointUrl);
                return false;
            }

            var enabledConfigs = _configService!.EndpointConfigs.Where(c => c.Enabled && c.EndpointUrl == endpointUrl).ToList();
            if (enabledConfigs.Count == 0)
            {
                _logger.LogError("端点未启用: {Endpoint}", endpointUrl);
                return false;
            }

            try
            {
                _logger.LogInformation("开始重新连接OPC UA服务器: {Endpoint}", endpointUrl);

                var appConfig = new ApplicationConfiguration()
                {
                    ApplicationName = "DigitalTwinOpcUaClient",
                    ApplicationUri = Utils.Format("urn:{0}:DigitalTwinOpcUaClient", System.Net.Dns.GetHostName()),
                    ApplicationType = ApplicationType.Client,
                    SecurityConfiguration = new SecurityConfiguration
                    {
                        ApplicationCertificate = new CertificateIdentifier { StoreType = CertificateStoreType.Directory, StorePath = "%CommonApplicationData%\\OPC Foundation\\CertificateStores\\MachineDefault" },
                        TrustedIssuerCertificates = new CertificateTrustList { StoreType = CertificateStoreType.Directory, StorePath = "%CommonApplicationData%\\OPC Foundation\\CertificateStores\\UA Certificate Authorities" },
                        TrustedPeerCertificates = new CertificateTrustList { StoreType = CertificateStoreType.Directory, StorePath = "%CommonApplicationData%\\OPC Foundation\\CertificateStores\\UA Applications" },
                        RejectedCertificateStore = new CertificateTrustList { StoreType = CertificateStoreType.Directory, StorePath = "%CommonApplicationData%\\OPC Foundation\\CertificateStores\\RejectedCertificates" },
                        AutoAcceptUntrustedCertificates = true,
                        AddAppCertToTrustedStore = true
                    },
                    TransportQuotas = new TransportQuotas { OperationTimeout = _operationTimeoutMs },
                    ClientConfiguration = new ClientConfiguration { DefaultSessionTimeout = 60000 },
                    TraceConfiguration = new TraceConfiguration()
                };

                await appConfig.Validate(ApplicationType.Client).ConfigureAwait(false);

                if (appConfig.SecurityConfiguration.AutoAcceptUntrustedCertificates)
                {
                    appConfig.CertificateValidator.CertificateValidation += (s, e) =>
                    {
                        e.Accept = (e.Error.StatusCode.Code == Opc.Ua.StatusCodes.BadCertificateUntrusted);
                    };
                }

                var application = new ApplicationInstance
                {
                    ApplicationName = "DigitalTwinOpcUaClient",
                    ApplicationType = ApplicationType.Client,
                    ApplicationConfiguration = appConfig
                };

                await application.CheckApplicationInstanceCertificate(false, 2048).ConfigureAwait(false);

                var selectedEndpoint = CoreClientUtils.SelectEndpoint(endpointUrl, false, _operationTimeoutMs);
                var endpointConfig = EndpointConfiguration.Create(appConfig);
                var endpoint = new ConfiguredEndpoint(null, selectedEndpoint, endpointConfig);

                var newSession = await Session.Create(
                    appConfig,
                    endpoint,
                    false,
                    "DigitalTwinSession",
                    60000,
                    null,
                    null,
                    cancellationToken).ConfigureAwait(false);

                _sessions[endpointUrl] = newSession;
                RegisterKeepAliveHandler(endpointUrl, newSession);
                _logger.LogInformation("OPC UA服务器重连成功: {Endpoint}", endpointUrl);
                return true;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "OPC UA服务器重连失败: {Endpoint}", endpointUrl);
                return false;
            }
        }
        finally
        {
            gate.Release();
        }
    }

    public async Task<Dictionary<int, StationSensorStatus>> ReadHengliangStationsAsync(
        Dictionary<int, OpcUaEndpointConfig> stationConfigMapping,
        CancellationToken cancellationToken = default)
    {
        var collected = new ConcurrentDictionary<int, StationSensorStatus>();

        if (stationConfigMapping.Count == 0)
        {
            return new Dictionary<int, StationSensorStatus>();
        }

        var groups = stationConfigMapping
            .GroupBy(kvp => kvp.Value.EndpointUrl ?? string.Empty)
            .ToList();

        using var throttle = new SemaphoreSlim(_maxConcurrentEndpointReads);

        var tasks = groups.Select(async group =>
        {
            var endpointUrl = group.Key;
            var items = group.ToList();

            if (string.IsNullOrEmpty(endpointUrl))
            {
                foreach (var kvp in items)
                {
                    collected[kvp.Key] = CreateOfflineStatus(kvp.Key);
                }
                return;
            }

            Dictionary<int, bool?> values;
            await throttle.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                values = await ReadEndpointNodesAsync(endpointUrl, items, cancellationToken).ConfigureAwait(false);
            }
            finally
            {
                throttle.Release();
            }

            foreach (var kvp in items)
            {
                collected[kvp.Key] = BuildStatus(kvp.Key, values.TryGetValue(kvp.Key, out var v) ? v : null);
            }
        });

        await Task.WhenAll(tasks).ConfigureAwait(false);

        return new Dictionary<int, StationSensorStatus>(collected);
    }

    private async Task<Dictionary<int, bool?>> ReadEndpointNodesAsync(
        string endpointUrl,
        List<KeyValuePair<int, OpcUaEndpointConfig>> items,
        CancellationToken cancellationToken)
    {
        var values = new Dictionary<int, bool?>();
        var missing = new List<KeyValuePair<int, OpcUaEndpointConfig>>();

        foreach (var kvp in items)
        {
            if (TryGetCachedValue(endpointUrl, kvp.Value.NodeId, out var cached))
            {
                values[kvp.Key] = cached;
            }
            else
            {
                missing.Add(kvp);
            }
        }

        if (missing.Count == 0)
        {
            return values;
        }

        var gate = _endpointReadLocks.GetOrAdd(endpointUrl, _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var stillMissing = new List<KeyValuePair<int, OpcUaEndpointConfig>>();
            foreach (var kvp in missing)
            {
                if (TryGetCachedValue(endpointUrl, kvp.Value.NodeId, out var cached))
                {
                    values[kvp.Key] = cached;
                }
                else
                {
                    stillMissing.Add(kvp);
                }
            }

            if (stillMissing.Count == 0)
            {
                return values;
            }

            var batch = await ReadBatchAsync(endpointUrl, stillMissing, cancellationToken).ConfigureAwait(false);

            foreach (var kvp in stillMissing)
            {
                if (batch.TryGetValue(kvp.Key, out var value) && value.HasValue)
                {
                    values[kvp.Key] = value.Value;
                    _valueCache[BuildCacheKey(endpointUrl, kvp.Value.NodeId)] = new CachedNodeValue
                    {
                        Value = value.Value,
                        Timestamp = DateTime.UtcNow
                    };
                }
                else
                {
                    values[kvp.Key] = null;
                }
            }
        }
        finally
        {
            gate.Release();
        }

        return values;
    }

    private async Task<Dictionary<int, bool?>> ReadBatchAsync(
        string endpointUrl,
        List<KeyValuePair<int, OpcUaEndpointConfig>> items,
        CancellationToken cancellationToken)
    {
        try
        {
            return await ReadBatchOnceAsync(endpointUrl, items, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _logger.LogWarning("批量读取 {Endpoint} 失败: {Error}，尝试重连后重试", endpointUrl, ex.Message);
            InvalidateSession(endpointUrl);

            if (!await EnsureConnectedAsync(endpointUrl, cancellationToken).ConfigureAwait(false))
            {
                return new Dictionary<int, bool?>();
            }

            try
            {
                return await ReadBatchOnceAsync(endpointUrl, items, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception retryEx)
            {
                _logger.LogError(retryEx, "重连后批量读取 {Endpoint} 仍然失败", endpointUrl);
                return new Dictionary<int, bool?>();
            }
        }
    }

    private async Task<Dictionary<int, bool?>> ReadBatchOnceAsync(
        string endpointUrl,
        List<KeyValuePair<int, OpcUaEndpointConfig>> items,
        CancellationToken cancellationToken)
    {
        var values = new Dictionary<int, bool?>();

        if (!await EnsureConnectedAsync(endpointUrl, cancellationToken).ConfigureAwait(false))
        {
            return values;
        }

        if (!_sessions.TryGetValue(endpointUrl, out var session) || session == null)
        {
            return values;
        }

        var readValueIds = new ReadValueIdCollection();
        foreach (var kvp in items)
        {
            if (string.IsNullOrWhiteSpace(kvp.Value.NodeId))
            {
                continue;
            }
            readValueIds.Add(new ReadValueId
            {
                NodeId = new NodeId(kvp.Value.NodeId),
                AttributeId = Attributes.Value
            });
        }

        if (readValueIds.Count == 0)
        {
            return values;
        }

        var (results, _) = await Task.Run(() =>
        {
            session.Read(
                null,
                0,
                TimestampsToReturn.Neither,
                readValueIds,
                out var dataValues,
                out var diagnostics);
            return (dataValues, diagnostics);
        }, cancellationToken).ConfigureAwait(false);

        var index = 0;
        foreach (var kvp in items)
        {
            if (string.IsNullOrWhiteSpace(kvp.Value.NodeId))
            {
                values[kvp.Key] = null;
                continue;
            }

            bool? value = null;
            if (results != null && index < results.Count)
            {
                var dataValue = results[index];
                if (dataValue != null && StatusCode.IsGood(dataValue.StatusCode))
                {
                    value = dataValue.Value as bool?;
                }
                else if (dataValue != null)
                {
                    LogBadNodeStatus(endpointUrl, kvp.Key, kvp.Value.NodeId, dataValue.StatusCode);
                }
            }

            values[kvp.Key] = value;
            index++;
        }

        return values;
    }

    private readonly ConcurrentDictionary<string, DateTime> _badNodeLogTimes = new();

    private void LogBadNodeStatus(string endpointUrl, int stationId, string nodeId, StatusCode statusCode)
    {
        var key = BuildCacheKey(endpointUrl, nodeId);
        var now = DateTime.UtcNow;

        if (_badNodeLogTimes.TryGetValue(key, out var last) && (now - last).TotalMinutes < 5)
        {
            return;
        }

        _badNodeLogTimes[key] = now;
        _logger.LogWarning("节点读取异常: 站点={StationId} 端点={Endpoint} 节点={NodeId} 状态={Status}",
            stationId, endpointUrl, nodeId, statusCode);
    }

    private bool TryGetCachedValue(string endpointUrl, string nodeId, out bool value)
    {
        value = false;

        if (_cacheTtlMs <= 0 || string.IsNullOrWhiteSpace(nodeId))
        {
            return false;
        }

        if (!_valueCache.TryGetValue(BuildCacheKey(endpointUrl, nodeId), out var cached) || cached == null)
        {
            return false;
        }

        if ((DateTime.UtcNow - cached.Timestamp).TotalMilliseconds >= _cacheTtlMs)
        {
            return false;
        }

        value = cached.Value;
        return true;
    }

    private static string BuildCacheKey(string endpointUrl, string nodeId)
    {
        return $"{endpointUrl}|{nodeId}";
    }

    private void InvalidateSession(string endpointUrl)
    {
        if (_sessions.TryRemove(endpointUrl, out var oldSession))
        {
            try
            {
                oldSession?.Dispose();
            }
            catch (Exception ex)
            {
                _logger.LogDebug("清理旧会话失败: {Error}", ex.Message);
            }
        }
    }

    private static StationSensorStatus CreateOfflineStatus(int stationId)
    {
        return new StationSensorStatus
        {
            StationId = stationId,
            Position = stationId,
            Masked = false,
            Online = false
        };
    }

    private StationSensorStatus BuildStatus(int stationId, bool? value)
    {
        if (!value.HasValue)
        {
            return CreateOfflineStatus(stationId);
        }

        bool masked = value.Value;
        DateTime? maskStartTime = null;
        string? maskDurationText = null;

        lock (_maskLock)
        {
            if (masked)
            {
                if (!_maskStartTimes.TryGetValue(stationId, out var startTime))
                {
                    startTime = DateTime.Now;
                    _maskStartTimes[stationId] = startTime;
                }
                maskStartTime = startTime;

                var duration = DateTime.Now - startTime;
                if (duration.TotalMinutes < 60)
                    maskDurationText = $"{(int)duration.TotalMinutes}分钟";
                else if (duration.TotalHours < 24)
                    maskDurationText = $"{(int)duration.TotalHours}小时{(int)duration.Minutes}分钟";
                else
                    maskDurationText = $"{(int)duration.TotalDays}天{(int)duration.Hours}小时";
            }
            else
            {
                _maskStartTimes.Remove(stationId);
            }
        }

        return new StationSensorStatus
        {
            StationId = stationId,
            Position = stationId,
            Masked = masked,
            Online = true,
            MaskStartTime = maskStartTime,
            MaskDurationText = maskDurationText
        };
    }

    private void RegisterKeepAliveHandler(string endpointUrl, Session session)
    {
        session.KeepAlive += (sender, e) =>
        {
            if (e.CurrentState != ServerState.Running)
            {
                _logger.LogWarning("OPC UA KeepAlive 异常: {Endpoint}, 状态: {State}", endpointUrl, e.CurrentState);
                _ = Task.Run(() => ReconnectSessionAsync(endpointUrl));
            }
        };
        _logger.LogDebug("已注册 KeepAlive 监控: {Endpoint}", endpointUrl);
    }

    private async Task ReconnectSessionAsync(string endpointUrl)
    {
        lock (_reconnectLock)
        {
            if (!_reconnecting.Add(endpointUrl))
            {
                _logger.LogDebug("已在重连中，跳过: {Endpoint}", endpointUrl);
                return;
            }
        }

        try
        {
            _logger.LogInformation("开始自动重连OPC UA 服务器: {Endpoint}", endpointUrl);

            if (_sessions.TryGetValue(endpointUrl, out var oldSession))
            {
                try
                {
                    if (oldSession.Connected)
                    {
                        _logger.LogInformation("会话仍然连接，跳过重连: {Endpoint}", endpointUrl);
                        return;
                    }
                }
                catch { }

                try { oldSession.Dispose(); } catch { }
                _sessions.TryRemove(endpointUrl, out _);
            }

            var config = _configService.EndpointConfigs.FirstOrDefault(c => c.EndpointUrl == endpointUrl && c.Enabled);
            if (config == null)
            {
                _logger.LogError("自动重连失败：找不到端点配置: {Endpoint}", endpointUrl);
                return;
            }

            var appConfig = new ApplicationConfiguration()
            {
                ApplicationName = "DigitalTwinOpcUaClient",
                ApplicationUri = Utils.Format("urn:{0}:DigitalTwinOpcUaClient", System.Net.Dns.GetHostName()),
                ApplicationType = ApplicationType.Client,
                SecurityConfiguration = new SecurityConfiguration
                {
                    ApplicationCertificate = new CertificateIdentifier { StoreType = CertificateStoreType.Directory, StorePath = "%CommonApplicationData%\\OPC Foundation\\CertificateStores\\MachineDefault" },
                    TrustedIssuerCertificates = new CertificateTrustList { StoreType = CertificateStoreType.Directory, StorePath = "%CommonApplicationData%\\OPC Foundation\\CertificateStores\\UA Certificate Authorities" },
                    TrustedPeerCertificates = new CertificateTrustList { StoreType = CertificateStoreType.Directory, StorePath = "%CommonApplicationData%\\OPC Foundation\\CertificateStores\\UA Applications" },
                    RejectedCertificateStore = new CertificateTrustList { StoreType = CertificateStoreType.Directory, StorePath = "%CommonApplicationData%\\OPC Foundation\\CertificateStores\\RejectedCertificates" },
                    AutoAcceptUntrustedCertificates = true,
                    AddAppCertToTrustedStore = true
                },
                TransportQuotas = new TransportQuotas { OperationTimeout = _operationTimeoutMs },
                ClientConfiguration = new ClientConfiguration { DefaultSessionTimeout = 60000 },
                TraceConfiguration = new TraceConfiguration()
            };

            await appConfig.Validate(ApplicationType.Client).ConfigureAwait(false);

            if (appConfig.SecurityConfiguration.AutoAcceptUntrustedCertificates)
            {
                appConfig.CertificateValidator.CertificateValidation += (s, e) =>
                {
                    e.Accept = (e.Error.StatusCode.Code == Opc.Ua.StatusCodes.BadCertificateUntrusted);
                };
            }

            var application = new ApplicationInstance
            {
                ApplicationName = "DigitalTwinOpcUaClient",
                ApplicationType = ApplicationType.Client,
                ApplicationConfiguration = appConfig
            };

            await application.CheckApplicationInstanceCertificate(false, 2048).ConfigureAwait(false);

            var selectedEndpoint = CoreClientUtils.SelectEndpoint(endpointUrl, false, _operationTimeoutMs);
            var endpointConfig = EndpointConfiguration.Create(appConfig);
            var endpoint = new ConfiguredEndpoint(null, selectedEndpoint, endpointConfig);

            var newSession = await Session.Create(
                appConfig,
                endpoint,
                false,
                "DigitalTwinSession",
                60000,
                null,
                null,
                CancellationToken.None).ConfigureAwait(false);

            _sessions[endpointUrl] = newSession;
            RegisterKeepAliveHandler(endpointUrl, newSession);

            _logger.LogInformation("OPC UA 服务器自动重连成功: {Endpoint}", endpointUrl);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "OPC UA 服务器自动重连失败: {Endpoint}", endpointUrl);
        }
        finally
        {
            lock (_reconnectLock)
            {
                _reconnecting.Remove(endpointUrl);
            }
        }
    }

    public void Dispose()
    {
        foreach (var session in _sessions.Values)
        {
            session?.Dispose();
        }
        _sessions.Clear();
        _valueCache.Clear();
        _maskStartTimes.Clear();
    }
}

internal sealed class CachedNodeValue
{
    public bool Value { get; set; }
    public DateTime Timestamp { get; set; }
}

public class StationSensorStatus
{
    public int StationId { get; set; }
    public int Position { get; set; }
    public bool Masked { get; set; }
    public bool Online { get; set; }
    public DateTime? MaskStartTime { get; set; }
    public string? MaskDurationText { get; set; }
}