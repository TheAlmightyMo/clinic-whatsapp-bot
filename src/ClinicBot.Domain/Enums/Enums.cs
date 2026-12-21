namespace ClinicBot.Domain.Enums;

// Single source of truth in code for the enumerations in DATA_MODEL.md section 3.
// All of these are stored as text in the database (see the value converters in
// the Infrastructure layer). ConversationState is stored with its exact PascalCase
// name; every other enum is stored in snake_case / lower-case as the spec lists.

/// <summary>conversations.state</summary>
public enum ConversationState
{
    New,
    AwaitingService,
    AwaitingBookIntent,
    AwaitingSlot,
    AwaitingConfirm,
    Booked,
    PostBooking,
    Handoff,
    Closed
}

/// <summary>conversations.status — bot | handoff | closed</summary>
public enum ConversationStatus
{
    Bot,
    Handoff,
    Closed
}

/// <summary>conversations.handoff_reason</summary>
public enum HandoffReason
{
    PatientRequest,
    Emergency,
    UnknownTwice,
    NoAvailability,
    SendFailure,
    MedicalQuestion
}

/// <summary>appointments.status — booked | cancelled | completed | no_show</summary>
public enum AppointmentStatus
{
    Booked,
    Cancelled,
    Completed,
    NoShow
}

/// <summary>appointments.calendar_sync — pending | synced | failed</summary>
public enum CalendarSync
{
    Pending,
    Synced,
    Failed
}

/// <summary>messages.direction — in | out</summary>
public enum MessageDirection
{
    In,
    Out
}

/// <summary>messages.type</summary>
public enum MessageType
{
    Text,
    Interactive,
    ButtonReply,
    ListReply,
    Image,
    Audio,
    Video,
    Document,
    Sticker,
    Location,
    Unsupported,
    Template
}

/// <summary>messages.delivery_status — queued | sent | delivered | read | failed</summary>
public enum DeliveryStatus
{
    Queued,
    Sent,
    Delivered,
    Read,
    Failed
}

/// <summary>messages.sent_by — bot | agent</summary>
public enum SentBy
{
    Bot,
    Agent
}

/// <summary>webhook_events.kind — message | status | other</summary>
public enum WebhookEventKind
{
    Message,
    Status,
    Other
}

/// <summary>conversation_events.type</summary>
public enum ConversationEventType
{
    StateTransition,
    Intent,
    Booking,
    Handoff,
    Calendar,
    Error,
    AgentReply
}
