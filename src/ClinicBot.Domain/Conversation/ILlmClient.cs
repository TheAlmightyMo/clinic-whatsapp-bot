namespace ClinicBot.Domain.Conversation;

/// <summary>
/// The provider-agnostic seam for a large language model. One layer, swappable
/// without touching the conversation flow (ARCHITECTURE.md: Bot:Interpreter = claude).
/// It is used ONLY to understand an inbound message — never to write patient-facing
/// text (CONSTITUTION art. 8: that lives in BotMessages) and never to decide a slot
/// (the ConversationStateMachine + SlotService are the only authority). An
/// implementation returns the model's raw text (expected to be JSON) or null on any
/// failure, so the caller can fall back to the rules.
/// </summary>
public interface ILlmClient
{
    /// <summary>Single-shot completion: a system instruction and the user turn in,
    /// the model's text out. Null means the call failed (timeout, error, no key).</summary>
    Task<string?> CompleteAsync(string system, string user, CancellationToken ct = default);
}
