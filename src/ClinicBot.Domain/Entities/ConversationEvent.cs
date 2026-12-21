using ClinicBot.Domain.Enums;

namespace ClinicBot.Domain.Entities;

/// <summary>DATA_MODEL.md 2.10 — conversation_events (the timeline)</summary>
public class ConversationEvent
{
    public Guid Id { get; set; }
    public Guid ConversationId { get; set; }
    public ConversationEventType Type { get; set; }
    public string? FromState { get; set; }
    public string? ToState { get; set; }

    /// <summary>Detail as JSON, e.g. {"service":"cleaning","slot":"..."}.</summary>
    public string? Detail { get; set; }
    public DateTime CreatedAt { get; set; }
}
