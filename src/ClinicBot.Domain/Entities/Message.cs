using ClinicBot.Domain.Enums;

namespace ClinicBot.Domain.Entities;

/// <summary>DATA_MODEL.md 2.6 — messages</summary>
public class Message
{
    public Guid Id { get; set; }
    public Guid ConversationId { get; set; }
    public MessageDirection Direction { get; set; }

    /// <summary>From Meta; for outbound messages written after sending.</summary>
    public string? WaMessageId { get; set; }
    public MessageType Type { get; set; }
    public string? Body { get; set; }

    /// <summary>Full interactive reply, or the raw Meta message, as JSON.</summary>
    public string? Payload { get; set; }
    public DeliveryStatus DeliveryStatus { get; set; } = DeliveryStatus.Queued;
    public string? ErrorCode { get; set; }
    public SentBy SentBy { get; set; } = SentBy.Bot;
    public DateTime CreatedAt { get; set; }
}
