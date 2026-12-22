using System.Text;
using System.Text.Json;
using ClinicBot.Domain.Conversation;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace ClinicBot.Infrastructure.Llm;

/// <summary>
/// The Gemini implementation of <see cref="ILlmClient"/>, using the NATIVE
/// generateContent endpoint with the x-goog-api-key header — not the
/// OpenAI-compatible layer, where the newer AQ. auth keys do not work reliably. The
/// key and model id come from configuration (user-secrets / env), never code. Like
/// every ILlmClient it only understands a message (prompt and response are
/// extraction JSON, never patient-facing text); any failure returns null so the
/// caller falls back to the rules. Swapping providers means swapping only this class.
/// </summary>
public sealed class GeminiLlmClient : ILlmClient
{
    private readonly HttpClient _http;
    private readonly LlmOptions _options;
    private readonly ILogger<GeminiLlmClient> _logger;

    public GeminiLlmClient(HttpClient http, IOptions<LlmOptions> options, ILogger<GeminiLlmClient> logger)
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

        var url = $"{_options.GeminiBaseUrl.TrimEnd('/')}/{_options.Model}:generateContent";
        var payload = JsonSerializer.Serialize(new
        {
            systemInstruction = new { parts = new[] { new { text = system } } },
            contents = new[] { new { role = "user", parts = new[] { new { text = user } } } },
            generationConfig = new { maxOutputTokens = _options.MaxTokens, temperature = 0.0 },
        });

        using var request = new HttpRequestMessage(HttpMethod.Post, url)
        {
            Content = new StringContent(payload, Encoding.UTF8, "application/json"),
        };
        request.Headers.Add("x-goog-api-key", _options.ApiKey);

        try
        {
            using var response = await _http.SendAsync(request, ct);
            var json = await response.Content.ReadAsStringAsync(ct);
            if (!response.IsSuccessStatusCode)
            {
                _logger.LogWarning("Gemini call failed ({Status})", (int)response.StatusCode);
                return null;
            }

            return ExtractText(json);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or OperationCanceledException)
        {
            _logger.LogWarning(ex, "Gemini call threw");
            return null;
        }
    }

    // Native response: { "candidates":[ { "content": { "parts":[ {"text":"..."} ] } } ] }
    private static string? ExtractText(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("candidates", out var candidates)
                || candidates.ValueKind != JsonValueKind.Array || candidates.GetArrayLength() == 0)
            {
                return null;
            }

            if (!candidates[0].TryGetProperty("content", out var content)
                || !content.TryGetProperty("parts", out var parts) || parts.ValueKind != JsonValueKind.Array)
            {
                return null;
            }

            var sb = new StringBuilder();
            foreach (var part in parts.EnumerateArray())
            {
                if (part.TryGetProperty("text", out var text) && text.ValueKind == JsonValueKind.String)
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
