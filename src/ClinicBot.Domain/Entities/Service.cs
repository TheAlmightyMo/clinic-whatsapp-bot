namespace ClinicBot.Domain.Entities;

/// <summary>DATA_MODEL.md 2.3 — services</summary>
public class Service
{
    public Guid Id { get; set; }
    public Guid ClinicId { get; set; }
    public string Code { get; set; } = null!;
    public string NameAr { get; set; } = null!;
    public string NameEn { get; set; } = null!;
    public string DescriptionAr { get; set; } = null!;
    public string DescriptionEn { get; set; } = null!;
    public int DurationMinutes { get; set; }
    public decimal PriceAmount { get; set; }
    public bool IsActive { get; set; }
    public int SortOrder { get; set; }
    public DateTime CreatedAt { get; set; }
}
