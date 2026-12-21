using ClinicBot.Domain.Enums;

namespace ClinicBot.Domain.Entities;

/// <summary>DATA_MODEL.md 2.5 — conversations</summary>
public class Conversation
{
    public Guid Id { get; set; }
    public Guid ClinicId { get; set; }
    public Guid PatientId { get; set; }
    public ConversationState State { get; set; } = ConversationState.New;

    /// <summary>ar | en</summary>
    public string Language { get; set; } = "ar";
    public ConversationStatus Status { get; set; } = ConversationStatus.Bot;
    public HandoffReason? HandoffReason { get; set; }
    public DateTime? HandoffAt { get; set; }

    /// <summary>Reset to 0 on any successful understanding.</summary>
    public int UnknownStreak { get; set; }
    public Guid? PendingServiceId { get; set; }

    /// <summary>Last three offered slots as JSON: [{start_utc, label_ar, label_en}].</summary>
    public string? OfferedSlots { get; set; }

    /// <summary>Count of "other times" requests (max 3).</summary>
    public int SlotRound { get; set; }
    public DateTime? LastInboundAt { get; set; }
    public DateTime? LastOutboundAt { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
}
