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

    /// <summary>Optional pre-visit instructions sent with the confirmation (ar/en).</summary>
    public string? PreInstructionsAr { get; set; }
    public string? PreInstructionsEn { get; set; }
    public DateTime CreatedAt { get; set; }
}
