namespace ClinicBot.Infrastructure.Calendar;

/// <summary>
/// Binds the "Google" configuration section (ARCHITECTURE.md section 10). The service
/// account JSON is a secret — it comes from user-secrets or env, never the repo — and
/// may be the full JSON or a path to a file holding it.
/// </summary>
public sealed class GoogleOptions
{
    public const string SectionName = "Google";

    /// <summary>The calendar's id (its email), shared with the service account.</summary>
    public string? CalendarId { get; set; }

    /// <summary>The service-account key: the full JSON, or a path to a .json file.</summary>
    public string? ServiceAccountJson { get; set; }
}
