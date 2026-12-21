using ClinicBot.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);

// ARCHITECTURE.md 10 names the key ConnectionStrings:Postgres. "Default" is
// accepted as a fallback as well. The value (with the password) comes from
// dotnet user-secrets; appsettings.json holds only the non-secret parts.
var connectionString =
    builder.Configuration.GetConnectionString("Postgres")
    ?? builder.Configuration.GetConnectionString("Default")
    ?? throw new InvalidOperationException(
        "No PostgreSQL connection string. Set ConnectionStrings:Postgres via "
        + "'dotnet user-secrets set' (see SPEC_INDEX.md / ARCHITECTURE.md section 10).");

builder.Services.AddDbContext<AppDbContext>(options =>
    options
        .UseNpgsql(connectionString, npgsql =>
            npgsql.MigrationsAssembly(typeof(AppDbContext).Assembly.GetName().Name))
        .UseSnakeCaseNamingConvention());

var app = builder.Build();

// Session 1 is skeleton only: no webhook, no WhatsApp client, no dashboard.
// Endpoints arrive in later sessions as API_CONTRACT.md specifies.

app.Run();
