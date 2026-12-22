using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using ClinicBot.Domain.Messaging;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace ClinicBot.Infrastructure.WhatsApp;

/// <summary>
/// The real sender (ARCHITECTURE.md section 10, CONSTITUTION art. 1): POSTs each
/// outbound message to the official WhatsApp Cloud API. The access token comes from
/// configuration (user-secrets / env), never from code. Numbers are masked in logs
/// (art. 10). Returns the wa_message_id on success or Meta's error code on failure,
/// so the caller records delivery_status without throwing.
/// </summary>
public sealed class HttpWhatsAppSender : IWhatsAppSender
{
    private readonly HttpClient _http;
    private readonly WhatsAppOptions _options;
    private readonly ILogger<HttpWhatsAppSender> _logger;

    public HttpWhatsAppSender(HttpClient http, IOptions<WhatsAppOptions> options, ILogger<HttpWhatsAppSender> logger)
    {
        _http = http;
        _options = options.Value;
        _logger = logger;
    }

    public async Task<SendResult> SendAsync(
        string recipientUserId, string? recipientWaId, OutboundMessage message, CancellationToken ct = default)
    {
        // A sender with a phone is addressed by wa_id (`to`); one with only a
        // business-scoped user_id (new privacy identity) by `recipient` (BSUID).
        var hasPhone = !string.IsNullOrEmpty(recipientWaId);
        var recipient = hasPhone ? recipientWaId! : recipientUserId;
        var version = string.IsNullOrWhiteSpace(_options.ApiVersion) ? "v21.0" : _options.ApiVersion;
        var url = $"https://graph.facebook.com/{version}/{_options.PhoneNumberId}/messages";
        var body = WhatsAppPayload.Build(recipient, isBusinessScopedUserId: !hasPhone, message);

        using var request = new HttpRequestMessage(HttpMethod.Post, url)
        {
            Content = new StringContent(body, Encoding.UTF8, "application/json"),
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _options.AccessToken);

        try
        {
            using var response = await _http.SendAsync(request, ct);
            var json = await response.Content.ReadAsStringAsync(ct);

            if (response.IsSuccessStatusCode)
            {
                var id = ExtractMessageId(json);
                _logger.LogInformation("Sent {Type} to {To} ({Id})", message.GetType().Name, Mask(recipient), id);
                return new SendResult(true, id, null);
            }

            var code = ExtractErrorCode(json);
            _logger.LogWarning("WhatsApp send failed ({Status}) to {To}: error {Code}", (int)response.StatusCode, Mask(recipient), code);
            return new SendResult(false, null, code);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            _logger.LogWarning(ex, "WhatsApp send threw to {To}", Mask(recipient));
            return new SendResult(false, null, "network_error");
        }
    }

    private static string? ExtractMessageId(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            return doc.RootElement.TryGetProperty("messages", out var messages)
                && messages.ValueKind == JsonValueKind.Array && messages.GetArrayLength() > 0
                && messages[0].TryGetProperty("id", out var id)
                ? id.GetString()
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static string? ExtractErrorCode(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.TryGetProperty("error", out var error) && error.TryGetProperty("code", out var code))
            {
                return code.ValueKind == JsonValueKind.Number ? code.GetRawText() : code.GetString();
            }
        }
        catch (JsonException)
        {
            // fall through
        }

        return "unknown";
    }

    private static string Mask(string id) => id.Length <= 4 ? "***" : "***" + id[^4..];
}
