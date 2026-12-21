using ClinicBot.Domain.Enums;

namespace ClinicBot.Infrastructure.Queue;

/// <summary>
/// One inbound WhatsApp message lifted from a webhook, ready to persist.
/// Identity is <see cref="UserId"/> (Meta's new format); <see cref="WaId"/> may
/// be null. ARCHITECTURE.md section 3 step 4.
/// </summary>
public sealed record InboundMessage
{
    public required string PhoneNumberId { get; init; }
    public required string UserId { get; init; }
    public string? WaId { get; init; }
    public string? Username { get; init; }
    public string? ProfileName { get; init; }
    public required string WaMessageId { get; init; }
    public MessageType Type { get; init; }

    /// <summary>Visible text (text body, or an interactive reply's title); null for media.</summary>
    public string? Text { get; init; }

    /// <summary>Button/list reply id (e.g. svc:cleaning, book:now); null for free text.</summary>
    public string? ReplyId { get; init; }

    /// <summary>The raw message JSON object, stored in messages.payload (jsonb).</summary>
    public required string RawPayload { get; init; }
    public DateTimeOffset Timestamp { get; init; }
}
