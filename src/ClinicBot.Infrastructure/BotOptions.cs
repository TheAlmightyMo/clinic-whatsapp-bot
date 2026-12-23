namespace ClinicBot.Infrastructure;

/// <summary>Binds the "Bot" configuration section (ARCHITECTURE.md section 10).</summary>
public sealed class BotOptions
{
    public const string SectionName = "Bot";

    public string? ClinicSlug { get; set; }
    public int ReminderOffsetMinutes { get; set; } = 1440;
    public string? Interpreter { get; set; }

    /// <summary>
    /// The clinic's OWN WhatsApp number, in international format without a +, told when a
    /// booking is made and when a conversation is handed to a human. Null or empty turns
    /// the notifications off: without it the clinic only learns by opening the dashboard,
    /// which is what an owner hears as "so I have to keep watching it".
    /// </summary>
    public string? NotifyClinicNumber { get; set; }
}
