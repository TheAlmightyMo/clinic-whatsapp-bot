namespace ClinicBot.Infrastructure.Llm;

/// <summary>
/// Binds the "Llm" configuration section (ARCHITECTURE.md section 10). The API key
/// comes from user-secrets / env only, never from code or appsettings
/// (CONSTITUTION art. 2). Used only when Bot:Interpreter selects an LLM.
/// </summary>
public sealed class LlmOptions
{
    public const string SectionName = "Llm";

    /// <summary>Which provider's client to use behind ILlmClient: gemini | anthropic.</summary>
    public string Provider { get; set; } = "gemini";

    /// <summary>API key for the selected provider. No key -> the client returns null and
    /// the bot falls back to the rule-based interpreter.</summary>
    public string? ApiKey { get; set; }

    /// <summary>Model id — read from config, never hard-coded in the client. For Gemini
    /// the free-tier Flash-Lite; confirm the current id in the docs.</summary>
    public string Model { get; set; } = "gemini-flash-lite-latest";

    public int MaxTokens { get; set; } = 400;
    public int TimeoutSeconds { get; set; } = 20;

    // --- Gemini (native generateContent endpoint; NOT the OpenAI-compatible layer,
    // where the newer AQ. keys do not work reliably) ---
    public string GeminiBaseUrl { get; set; } = "https://generativelanguage.googleapis.com/v1beta/models";

    // --- Anthropic ---
    public string AnthropicBaseUrl { get; set; } = "https://api.anthropic.com/v1/messages";
    public string AnthropicVersion { get; set; } = "2023-06-01";
}
