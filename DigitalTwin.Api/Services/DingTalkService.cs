using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace DigitalTwin.Api.Services;

public class DingTalkWebhookConfig
{
    public string WebhookUrl { get; set; } = "";
    public string Secret { get; set; } = "";
}

public class DingTalkService
{
    private static readonly HttpClient HttpClient = new() { Timeout = TimeSpan.FromSeconds(15) };

    private readonly List<DingTalkWebhookConfig> _webhooks;
    private readonly int _retryCount;
    private readonly int _retryDelaySeconds;
    private readonly ILogger<DingTalkService> _logger;

    public DingTalkService(IConfiguration configuration, ILogger<DingTalkService> logger)
    {
        _retryCount = Math.Clamp(configuration.GetValue<int?>("DingTalk:RetryCount") ?? 3, 1, 10);
        _retryDelaySeconds = Math.Clamp(configuration.GetValue<int?>("DingTalk:RetryDelaySeconds") ?? 3, 1, 60);
        _logger = logger;

        _webhooks = LoadWebhooks(configuration);
        _logger.LogInformation("钉钉服务已初始化，配置了 {Count} 个Webhook目标", _webhooks.Count);
    }

    public async Task<bool> SendMarkdownAsync(string title, string markdownText, CancellationToken cancellationToken = default)
    {
        if (_webhooks.Count == 0)
        {
            _logger.LogWarning("钉钉Webhook未配置或使用默认值，跳过发送");
            return false;
        }

        var json = JsonSerializer.Serialize(new
        {
            msgtype = "markdown",
            markdown = new
            {
                title,
                text = markdownText
            }
        });

        var anySuccess = false;

        foreach (var webhook in _webhooks)
        {
            if (cancellationToken.IsCancellationRequested)
            {
                break;
            }

            var sent = await SendToWebhookAsync(webhook, json, title, cancellationToken);
            if (sent)
            {
                anySuccess = true;
            }
        }

        return anySuccess;
    }

    private async Task<bool> SendToWebhookAsync(
        DingTalkWebhookConfig webhook,
        string json,
        string title,
        CancellationToken cancellationToken)
    {
        var webhookUrl = webhook.WebhookUrl;
        var secret = webhook.Secret;

        for (var attempt = 1; attempt <= _retryCount; attempt++)
        {
            var retryable = true;

            try
            {
                var url = BuildRequestUrl(webhookUrl, secret);

                using var content = new StringContent(json, Encoding.UTF8, "application/json");
                using var response = await HttpClient.PostAsync(url, content, cancellationToken);
                var responseBody = await response.Content.ReadAsStringAsync(cancellationToken);

                if (!response.IsSuccessStatusCode)
                {
                    _logger.LogWarning("钉钉消息发送失败 [{Webhook}](第{Attempt}/{MaxAttempts}次): HTTP {StatusCode} {Response}",
                        MaskUrl(webhookUrl), attempt, _retryCount, (int)response.StatusCode, responseBody);
                }
                else
                {
                    var (errorCode, errorMessage) = ParseResponse(responseBody);

                    if (errorCode == 0)
                    {
                        _logger.LogInformation("钉钉消息发送成功 [{Webhook}]: {Title}",
                            MaskUrl(webhookUrl), title);
                        return true;
                    }

                    _logger.LogWarning("钉钉消息被拒绝 [{Webhook}](第{Attempt}/{MaxAttempts}次): errcode={ErrorCode} errmsg={ErrorMessage}",
                        MaskUrl(webhookUrl), attempt, _retryCount, errorCode, errorMessage);

                    retryable = IsRetryableErrorCode(errorCode);
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                _logger.LogWarning("钉钉消息发送已取消 [{Webhook}]: {Title}",
                    MaskUrl(webhookUrl), title);
                return false;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "钉钉消息发送异常 [{Webhook}](第{Attempt}/{MaxAttempts}次): {Title}",
                    MaskUrl(webhookUrl), attempt, _retryCount, title);
            }

            if (!retryable || attempt == _retryCount)
            {
                break;
            }

            try
            {
                await Task.Delay(TimeSpan.FromSeconds(_retryDelaySeconds * attempt), cancellationToken);
            }
            catch (OperationCanceledException)
            {
                return false;
            }
        }

        _logger.LogError("钉钉消息最终发送失败 [{Webhook}]，已重试 {MaxAttempts} 次: {Title}",
            MaskUrl(webhookUrl), _retryCount, title);
        return false;
    }

    private static List<DingTalkWebhookConfig> LoadWebhooks(IConfiguration configuration)
    {
        var webhooks = new List<DingTalkWebhookConfig>();

        var webhooksSection = configuration.GetSection("DingTalk:Webhooks");
        if (webhooksSection.Exists())
        {
            var children = webhooksSection.GetChildren();
            foreach (var child in children)
            {
                var url = child.GetValue<string>("WebhookUrl") ?? "";
                if (!string.IsNullOrWhiteSpace(url) && !url.Contains("YOUR_ACCESS_TOKEN"))
                {
                    webhooks.Add(new DingTalkWebhookConfig
                    {
                        WebhookUrl = url,
                        Secret = child.GetValue<string>("Secret") ?? ""
                    });
                }
            }
        }

        if (webhooks.Count == 0)
        {
            var legacyUrl = configuration.GetValue<string>("DingTalk:WebhookUrl") ?? "";
            if (!string.IsNullOrWhiteSpace(legacyUrl) && !legacyUrl.Contains("YOUR_ACCESS_TOKEN"))
            {
                webhooks.Add(new DingTalkWebhookConfig
                {
                    WebhookUrl = legacyUrl,
                    Secret = configuration.GetValue<string>("DingTalk:Secret") ?? ""
                });
            }
        }

        return webhooks;
    }

    private static string BuildRequestUrl(string webhookUrl, string secret)
    {
        if (string.IsNullOrEmpty(secret))
        {
            return webhookUrl;
        }

        var timestamp = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds().ToString();
        var sign = GenerateSign(timestamp, secret);
        var separator = webhookUrl.Contains('?') ? "&" : "?";
        return $"{webhookUrl}{separator}timestamp={timestamp}&sign={Uri.EscapeDataString(sign)}";
    }

    private static string MaskUrl(string url)
    {
        if (string.IsNullOrEmpty(url))
            return url;

        var idx = url.IndexOf("access_token=", StringComparison.OrdinalIgnoreCase);
        if (idx < 0)
            return url;

        var tokenStart = idx + "access_token=".Length;
        var tokenEnd = url.IndexOf('&', tokenStart);
        if (tokenEnd < 0)
            tokenEnd = url.Length;

        var token = url[tokenStart..tokenEnd];
        var masked = token.Length <= 8 ? "***" : token[..4] + "***" + token[^4..];
        return url[..tokenStart] + masked + url[tokenEnd..];
    }

    private static (int ErrorCode, string ErrorMessage) ParseResponse(string responseBody)
    {
        try
        {
            using var document = JsonDocument.Parse(responseBody);
            var root = document.RootElement;

            var errorCode = root.TryGetProperty("errcode", out var codeElement)
                && codeElement.TryGetInt32(out var code)
                    ? code
                    : -1;

            var errorMessage = root.TryGetProperty("errmsg", out var messageElement)
                ? messageElement.ToString()
                : responseBody;

            return (errorCode, errorMessage);
        }
        catch (JsonException)
        {
            return (-1, responseBody);
        }
    }

    private static bool IsRetryableErrorCode(int errorCode)
    {
        return errorCode switch
        {
            0 => false,
            310000 => false,
            300001 => false,
            _ => true
        };
    }

    private static string GenerateSign(string timestamp, string secret)
    {
        var stringToSign = $"{timestamp}\n{secret}";
        var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(secret));
        var hash = hmac.ComputeHash(Encoding.UTF8.GetBytes(stringToSign));
        return Convert.ToBase64String(hash);
    }
}