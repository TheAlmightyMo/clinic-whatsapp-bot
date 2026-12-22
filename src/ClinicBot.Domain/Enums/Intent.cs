namespace ClinicBot.Domain.Enums;

/// <summary>Interpreted intent of an inbound message (CONVERSATION_SPEC.md section 10).</summary>
public enum Intent
{
    Greeting,
    ServiceInquiry,
    BookService,
    Prices,
    Hours,
    Location,
    MyAppointment,
    RequestHuman,
    Emergency,
    MedicalQuestion,
    Insurance,
    Thanks,
    Unknown
}
