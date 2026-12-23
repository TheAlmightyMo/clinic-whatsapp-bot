namespace ClinicBot.Domain.Messaging;

/// <summary>
/// Everything the reply composer is allowed to say, produced by the
/// ConversationStateMachine alongside the reply itself. The composer may reword these
/// facts; it may never introduce one. Anything it states that is not here is discarded
/// and the BotMessages text is sent instead — that is what keeps the must-never list
/// true while a model is doing the writing.
/// </summary>
public sealed record ReplyFacts(
    /// <summary>The reply class, e.g. booking_summary — tells the composer what the
    /// sentence is for (the next step), not what to invent.</summary>
    string Kind,
    string? ServiceName = null,
    decimal? Price = null,
    string? Currency = null,
    int? DurationMinutes = null,
    /// <summary>The single slot this reply is about (a summary or a confirmation).</summary>
    string? SlotLabel = null,
    /// <summary>The slots being offered, when the reply offers a choice.</summary>
    IReadOnlyList<string>? SlotLabels = null,
    string? PatientName = null,
    string? Address = null,
    string? BookingNumber = null,
    /// <summary>The one field still missing, e.g. "phone".</summary>
    string? MissingField = null,
    /// <summary>Names of the clinic's OTHER services. If the composed text mentions any
    /// of these, it is talking about the wrong treatment and is discarded.</summary>
    IReadOnlyList<string>? OtherServiceNames = null,
    /// <summary>The ready-made line stating the real booking range and inviting a specific
    /// time. The patient must always see it, so it is kept whatever the composer does.</summary>
    string? BookingRange = null);
