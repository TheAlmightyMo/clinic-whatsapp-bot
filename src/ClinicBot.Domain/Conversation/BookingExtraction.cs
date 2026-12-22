namespace ClinicBot.Domain.Conversation;

/// <summary>
/// What the LLM extracts from one inbound message. It only PROPOSES; the
/// ConversationStateMachine validates every field (the service must be a real code,
/// the time must be a real open slot — the model never invents availability). The
/// model never returns patient-facing text.
/// </summary>
public sealed record BookingExtraction(
    string Intent,          // book | prices | hours | location | my_appointment | insurance | human | emergency | medical | cancel | greeting | thanks | other
    string? Service = null, // a service CODE the model mapped the request to
    string? Date = null,    // yyyy-MM-dd in clinic-local time, or null
    string? Time = null,    // HH:mm (24h) clinic-local, or null
    string? Name = null,    // a name the patient stated in the message, or null
    string? Phone = null,   // a phone number the patient stated, or null
    double Confidence = 0.0);
