using ClinicBot.Domain.Enums;
using ClinicBot.Domain.Messaging;

namespace ClinicBot.Domain.Conversation;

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
    public required string Language { get; init; }
    public required OutboundPlan Plan { get; init; }
    public required IReadOnlyList<TransitionEvent> Events { get; init; }
}
