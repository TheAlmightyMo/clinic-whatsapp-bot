namespace ClinicBot.Infrastructure;

/// <summary>Binds the "Bot" configuration section (ARCHITECTURE.md section 10).</summary>
public sealed class BotOptions
{
    public const string SectionName = "Bot";

    public string? ClinicSlug { get; set; }
    public int ReminderOffsetMinutes { get; set; } = 1440;
    public string? Interpreter { get; set; }
}
