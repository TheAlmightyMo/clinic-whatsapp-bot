namespace ClinicBot.Domain.Messaging;

/// <summary>A message the bot intends to send (CONVERSATION_SPEC.md section 4).</summary>
public abstract record OutboundMessage;

public sealed record TextMessage(string Body) : OutboundMessage;

public sealed record ReplyButton(string Id, string Title);

public sealed record ButtonMessage(
    string? Header,
    string Body,
    string? Footer,
    IReadOnlyList<ReplyButton> Buttons) : OutboundMessage;

public sealed record ListRow(string Id, string Title, string? Description);

public sealed record ListSection(string? Title, IReadOnlyList<ListRow> Rows);

public sealed record ListMessage(
    string? Header,
    string Body,
    string? Footer,
    string ButtonText,
    IReadOnlyList<ListSection> Sections) : OutboundMessage;

/// <summary>
/// The outbound messages for one inbound message. At most three (CONVERSATION_SPEC.md
/// section 3.2); the state machine never plans more.
/// </summary>
public sealed record OutboundPlan(IReadOnlyList<OutboundMessage> Messages)
{
    public static readonly OutboundPlan Empty = new(Array.Empty<OutboundMessage>());

    public static OutboundPlan Of(params OutboundMessage[] messages) => new(messages);
}
