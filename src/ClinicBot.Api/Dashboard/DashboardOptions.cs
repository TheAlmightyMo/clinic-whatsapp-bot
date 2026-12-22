namespace ClinicBot.Api.Dashboard;

/// <summary>Binds the "Demo" section — the dashboard's X-Demo-Key (API_CONTRACT.md section 1).</summary>
public sealed class DashboardOptions
{
    public const string SectionName = "Demo";

    public string? ApiKey { get; set; }
}
