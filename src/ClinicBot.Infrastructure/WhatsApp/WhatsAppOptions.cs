namespace ClinicBot.Infrastructure.WhatsApp;

/// <summary>
/// Binds the "WhatsApp" configuration section (ARCHITECTURE.md section 10).
/// Secret values (AccessToken, AppSecret, VerifyToken) come from dotnet
/// user-secrets or environment variables, never from committed config.
/// </summary>
public sealed class WhatsAppOptions
{
    public const string SectionName = "WhatsApp";

    public string? ApiVersion { get; set; }
    public string? PhoneNumberId { get; set; }
    public string? BusinessAccountId { get; set; }
    public string? AccessToken { get; set; }
    public string? AppSecret { get; set; }
    public string? VerifyToken { get; set; }
}
