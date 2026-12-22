using ClinicBot.Domain.Enums;
using ClinicBot.Domain.Messaging;

namespace ClinicBot.Domain.Conversation;

/// <summary>
/// A booking the state machine decided on but cannot persist (it is pure). Non-null
/// on a <see cref="TransitionResult"/> means "write this appointment": the caller
/// assigns the booking_number, inserts the appointment + reminder, and fills the
/// {booking_number} placeholder the plan still carries.
/// </summary>
public sealed record BookingRequest(
    Guid ServiceId,
    DateTime StartUtc,
    DateTime EndUtc,
    decimal PriceAmount,
    string Currency);

/// <summary>An event the state machine wants written to conversation_events.</summary>
public sealed record TransitionEvent(
    ConversationEventType Type,
    string? FromState = null,
    string? ToState = null,
    string? Detail = null);

/// <summary>
/// The outcome of one turn through <see cref="ConversationStateMachine"/>: the new
/// conversation fields, the messages to send, and the events to log. The state
/// machine only decides — the caller applies, sends and persists.
/// </summary>
public sealed record TransitionResult
{
    public required ConversationState State { get; init; }
    public required ConversationStatus Status { get; init; }
    public HandoffReason? HandoffReason { get; init; }
    public required int UnknownStreak { get; init; }
    public Guid? PendingServiceId { get; init; }

    /// <summary>Non-null means "replace conversations.offered_slots with this" (and SlotRound).</summary>
    public IReadOnlyList<OfferedSlot>? OfferedSlots { get; init; }
    public int SlotRound { get; init; }

    /// <summary>Non-null means the caller must create this appointment (T13).</summary>
    public BookingRequest? Booking { get; init; }

    /// <summary>Non-null means the caller must mark that booking cancelled. The bot has
    /// told the patient it is cancelled, so the row must not stay live and must not
    /// surface from a later "my appointment" lookup.</summary>
    public string? CancelsBookingNumber { get; init; }
    public required string Language { get; init; }
    public required OutboundPlan Plan { get; init; }

    /// <summary>
    /// What the reply is allowed to say, for the reply composer. Null means "send the
    /// BotMessages wording as planned" — the composer only runs where the state machine
    /// has published facts, and anything it states beyond them is discarded.
    /// </summary>
    public ReplyFacts? Facts { get; init; }
    public required IReadOnlyList<TransitionEvent> Events { get; init; }
}
