namespace ClinicBot.Domain.Conversation;

/// <summary>
/// A slot the bot offered the patient, stored in conversations.offered_slots so a
/// later tap can be validated against exactly what was shown (CONVERSATION_SPEC.md
/// 11.7, E9), even after a restart.
/// </summary>
public sealed record OfferedSlot(
    DateTime StartUtc,
    string LabelAr,
    string LabelEn,
    string ShortAr,
    string ShortEn);
