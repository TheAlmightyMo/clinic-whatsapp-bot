namespace ClinicBot.Domain.Entities;

/// <summary>DATA_MODEL.md 2.1 — clinics</summary>
public class Clinic
{
    public Guid Id { get; set; }
    public string Slug { get; set; } = null!;
    public string NameAr { get; set; } = null!;
    public string NameEn { get; set; } = null!;
    public string Timezone { get; set; } = null!;
    public string Currency { get; set; } = null!;
    public string PhoneDisplay { get; set; } = null!;
    public string AddressAr { get; set; } = null!;
    public string AddressEn { get; set; } = null!;
    public int SlotMinutes { get; set; }
    public int BookingHorizonDays { get; set; }
    public int MinLeadMinutes { get; set; }
    public int ReminderOffsetMinutes { get; set; }
    public bool IsDemo { get; set; }
    public DateTime CreatedAt { get; set; }
}
