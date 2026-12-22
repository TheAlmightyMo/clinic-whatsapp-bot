namespace ClinicBot.Infrastructure.Llm;

/// <summary>
/// Binds the "Llm" configuration section (ARCHITECTURE.md section 10). The API key
/// comes from user-secrets / env only, never from code or appsettings
/// (CONSTITUTION art. 2). Used only when Bot:Interpreter = claude.
/// </summary>
public sealed class LlmOptions
{
    public const string SectionName = "Llm";

    /// <summary>Anthropic API key. No key -> the LLM client returns null and the bot
    /// falls back to the rule-based interpreter.</summary>
    public string? ApiKey { get; set; }

    public string Model { get; set; } = "claude-haiku-5-5";
    public string BaseUrl { get; set; } = "https://api.anthropic.com/v1/messages";
    public string AnthropicVersion { get; set; } = "2023-06-01";
    public int MaxTokens { get; set; } = 400;
    public int TimeoutSeconds { get; set; } = 20;
}
