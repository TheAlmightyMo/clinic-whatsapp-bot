using System.Text;
using System.Text.Json;
using ClinicBot.Domain.Conversation;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace ClinicBot.Infrastructure.Llm;

/// <summary>
/// The Anthropic implementation of <see cref="ILlmClient"/> (official Messages API).
/// The key comes from configuration (user-secrets / env), never code. It is used only
/// to UNDERSTAND a message — the prompt and response are extraction JSON, never
/// patient-facing text. Any failure (no key, HTTP error, timeout) returns null so the
/// caller falls back to the rules; the bot never breaks because the model is down.
/// Swapping providers means swapping only this class (instinct #3).
/// </summary>
public sealed class AnthropicLlmClient : ILlmClient
{
    private readonly HttpClient _http;
    private readonly LlmOptions _options;
    private readonly ILogger<AnthropicLlmClient> _logger;

    public AnthropicLlmClient(HttpClient http, IOptions<LlmOptions> options, ILogger<AnthropicLlmClient> logger)
    {
        _http = http;
        _options = options.Value;
        _logger = logger;
    }

    public async Task<string?> CompleteAsync(string system, string user, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(_options.ApiKey))
        {
            return null; // not configured -> rules fallback
        }

        var payload = JsonSerializer.Serialize(new
        {
            model = _options.Model,
            max_tokens = _options.MaxTokens,
            system,
            messages = new[] { new { role = "user", content = user } },
        });

        using var request = new HttpRequestMessage(HttpMethod.Post, _options.AnthropicBaseUrl)
        {
            Content = new StringContent(payload, Encoding.UTF8, "application/json"),
        };
        request.Headers.Add("x-api-key", _options.ApiKey);
        request.Headers.Add("anthropic-version", _options.AnthropicVersion);

        try
        {
            using var response = await _http.SendAsync(request, ct);
            var json = await response.Content.ReadAsStringAsync(ct);
            if (!response.IsSuccessStatusCode)
            {
                _logger.LogWarning("LLM call failed ({Status})", (int)response.StatusCode);
                return null;
            }

            return ExtractText(json);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or OperationCanceledException)
        {
            _logger.LogWarning(ex, "LLM call threw");
            return null;
        }
    }

    // Anthropic Messages response: { "content": [ { "type": "text", "text": "..." }, ... ] }
    private static string? ExtractText(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("content", out var content) || content.ValueKind != JsonValueKind.Array)
            {
                return null;
            }

            var sb = new StringBuilder();
            foreach (var block in content.EnumerateArray())
            {
                if (block.TryGetProperty("type", out var type) && type.GetString() == "text"
                    && block.TryGetProperty("text", out var text) && text.ValueKind == JsonValueKind.String)
                {
                    sb.Append(text.GetString());
                }
            }

            return sb.Length == 0 ? null : sb.ToString();
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
