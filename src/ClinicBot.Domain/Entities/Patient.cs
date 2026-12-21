namespace ClinicBot.Domain.Entities;

/// <summary>DATA_MODEL.md 2.4 — patients</summary>
public class Patient
{
    public Guid Id { get; set; }
    public Guid ClinicId { get; set; }

    /// <summary>E.164 digits without '+', e.g. 971501234567.</summary>
    public string WaId { get; set; } = null!;
    public string? ProfileName { get; set; }

    /// <summary>ar | en</summary>
    public string PreferredLanguage { get; set; } = "ar";
    public DateTime FirstSeenAt { get; set; }
    public DateTime LastSeenAt { get; set; }
}
