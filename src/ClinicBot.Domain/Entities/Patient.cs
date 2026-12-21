namespace ClinicBot.Domain.Entities;

/// <summary>
/// DATA_MODEL.md 2.4 — patients. Identity amended 2026-12-21: the patient is
/// keyed on the webhook's <see cref="UserId"/>; <see cref="WaId"/> is optional
/// (Meta's new identity format omits the phone number) and <see cref="Username"/>
/// is a display label only.
/// </summary>
public class Patient
{
    public Guid Id { get; set; }
    public Guid ClinicId { get; set; }

    /// <summary>
    /// Webhook user identity (contacts[0].user_id / messages[0].from_user_id),
    /// e.g. EG.1161603973157445. This is the key.
    /// </summary>
    public string UserId { get; set; } = null!;

    /// <summary>E.164 digits without '+', when Meta sends it; may be null in the new format.</summary>
    public string? WaId { get; set; }

    /// <summary>contacts[0].profile.username — display label only, not a key.</summary>
    public string? Username { get; set; }

    /// <summary>contacts[0].profile.name from Meta.</summary>
    public string? ProfileName { get; set; }

    /// <summary>ar | en</summary>
    public string PreferredLanguage { get; set; } = "ar";
    public DateTime FirstSeenAt { get; set; }
    public DateTime LastSeenAt { get; set; }
}
