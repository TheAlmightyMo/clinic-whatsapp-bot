using ClinicBot.Api.BackgroundServices;
using ClinicBot.Api.Dashboard;
using ClinicBot.Domain.Booking;
using ClinicBot.Domain.Calendar;
using ClinicBot.Domain.Conversation;
using ClinicBot.Infrastructure.Calendar;
using ClinicBot.Infrastructure.Llm;
using ClinicBot.Infrastructure.Reminders;
using ClinicBot.Infrastructure.Reviews;
using ClinicBot.Domain.Messaging;
using ClinicBot.Infrastructure;
using ClinicBot.Infrastructure.Persistence;
using ClinicBot.Infrastructure.Queue;
using ClinicBot.Infrastructure.Seeding;
using ClinicBot.Infrastructure.WhatsApp;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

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

builder.Services.Configure<WhatsAppOptions>(
    builder.Configuration.GetSection(WhatsAppOptions.SectionName));

// The app secret (for X-Hub-Signature-256) comes from user-secrets / env only.
var appSecret = builder.Configuration[$"{WhatsAppOptions.SectionName}:AppSecret"] ?? string.Empty;
builder.Services.AddSingleton<IWebhookSignatureVerifier>(_ => new WebhookSignatureVerifier(appSecret));

builder.Services.Configure<BotOptions>(builder.Configuration.GetSection(BotOptions.SectionName));

// Inbound pipeline (ARCHITECTURE.md sections 3 and 7): in-process queue, a
// per-sender lock, and a background worker that persists each message.
builder.Services.AddSingleton<IInboundQueue, InboundQueue>();
builder.Services.AddSingleton<KeyedAsyncLock>();
// Fast synchronous guard against Meta re-deliveries (one inbound -> one reply), in
// front of the durable wa_message_id dedup in InboundProcessor.
builder.Services.AddSingleton<ProcessedMessageTracker>();

// Conversation brain (CONVERSATION_SPEC.md section 10). The interpreter is selectable
// (ARCHITECTURE.md: Bot:Interpreter = rules | claude). The default is the rule-based
// matcher; "claude" adds the LLM extractor on top (rules first, LLM only when the
// rules are not confident) and needs an Llm:ApiKey. With no key it stays on rules.
builder.Services.Configure<LlmOptions>(builder.Configuration.GetSection(LlmOptions.SectionName));
var interpreterKind = (builder.Configuration[$"{BotOptions.SectionName}:Interpreter"] ?? "rules").ToLowerInvariant();
var llmApiKey = builder.Configuration[$"{LlmOptions.SectionName}:ApiKey"];
var useLlm = interpreterKind is "llm" or "claude" or "gemini";
var interpreterDescription = "rules";
if (useLlm && !string.IsNullOrWhiteSpace(llmApiKey))
{
    // Provider: an explicit Llm:Provider wins; otherwise infer from the interpreter
    // keyword ("claude" -> anthropic, "gemini"/"llm" -> gemini). One key slot per run.
    var provider = (builder.Configuration[$"{LlmOptions.SectionName}:Provider"]
            ?? (interpreterKind == "claude" ? "anthropic" : "gemini"))
        .ToLowerInvariant();
    var llmModel = builder.Configuration[$"{LlmOptions.SectionName}:Model"]
        ?? (provider == "anthropic" ? "claude-haiku-5-5" : "gemini-flash-lite-latest");
    var llmTimeout = builder.Configuration.GetValue($"{LlmOptions.SectionName}:TimeoutSeconds", 20);
    var clientTimeout = TimeSpan.FromSeconds(llmTimeout + 5);

    if (provider == "anthropic")
    {
        builder.Services.AddHttpClient<ILlmClient, AnthropicLlmClient>(c => c.Timeout = clientTimeout);
    }
    else
    {
        builder.Services.AddHttpClient<ILlmClient, GeminiLlmClient>(c => c.Timeout = clientTimeout);
    }

    builder.Services.AddScoped<IIntentInterpreter, LlmIntentInterpreter>();
    interpreterDescription = $"LLM (rules first, {provider}, model={llmModel})";

    // The reply composer writes the wording from the state machine's facts, and anything
    // unfaithful to them is discarded for the BotMessages text. Llm:Compose=false turns
    // it off and the specified wording is sent verbatim.
    if (builder.Configuration.GetValue($"{LlmOptions.SectionName}:Compose", true))
    {
        builder.Services.AddScoped<IReplyComposer, LlmReplyComposer>();
        interpreterDescription += " + composer";
    }
    else
    {
        builder.Services.AddSingleton<IReplyComposer, NullReplyComposer>();
    }
}
else
{
    builder.Services.AddSingleton<IIntentInterpreter, RuleBasedIntentInterpreter>();
    builder.Services.AddSingleton<IReplyComposer, NullReplyComposer>();
    if (useLlm)
    {
        interpreterDescription = "rules (Bot:Interpreter selects an LLM but Llm:ApiKey is not set)";
    }
}

builder.Services.AddSingleton<SlotService>();
builder.Services.AddSingleton<ConversationStateMachine>();

// Outbound (ARCHITECTURE.md section 10): the real Cloud-API sender once an access
// token is configured (user-secrets / env); the logging stub otherwise, so the app
// still runs end to end in dev without credentials.
var whatsAppToken = builder.Configuration[$"{WhatsAppOptions.SectionName}:AccessToken"];
if (!string.IsNullOrWhiteSpace(whatsAppToken))
{
    builder.Services.AddHttpClient<IWhatsAppSender, HttpWhatsAppSender>(c => c.Timeout = TimeSpan.FromSeconds(30));
}
else
{
    builder.Services.AddSingleton<IWhatsAppSender, LoggingWhatsAppSender>();
}

builder.Services.AddScoped<InboundProcessor>();
builder.Services.AddHostedService<InboundWorker>();

// Appointment reminders (DATA_MODEL 2.8): a sweep every 30s sends what is due.
builder.Services.AddScoped<ReminderDispatcher>();
builder.Services.AddHostedService<ReminderWorker>();

// Post-visit Google-review requests (reminder pattern): a sweep every 60s.
builder.Services.AddScoped<ReviewDispatcher>();
builder.Services.AddHostedService<ReviewWorker>();

// Google Calendar sync (ARCHITECTURE.md section 6): the real service once a service
// account is configured, the stub otherwise so the app still runs in dev.
builder.Services.Configure<GoogleOptions>(builder.Configuration.GetSection(GoogleOptions.SectionName));
var googleJson = builder.Configuration[$"{GoogleOptions.SectionName}:ServiceAccountJson"];
if (!string.IsNullOrWhiteSpace(googleJson))
{
    builder.Services.AddSingleton<ICalendarService, GoogleCalendarService>();
}
else
{
    builder.Services.AddSingleton<ICalendarService, NullCalendarService>();
}

builder.Services.AddScoped<CalendarDispatcher>();
builder.Services.AddHostedService<CalendarWorker>();

builder.Services.AddScoped<DemoSeeder>();
builder.Services.AddScoped<DemoDataSeeder>();

// Dashboard (API_CONTRACT.md section 5): X-Demo-Key gate, CORS for the dashboard
// origins only, and raw (un-escaped) Arabic in JSON.
builder.Services.Configure<DashboardOptions>(builder.Configuration.GetSection(DashboardOptions.SectionName));
builder.Services.AddCors(options => options.AddPolicy("dashboard", policy => policy
    .WithOrigins("http://localhost:4200", "http://localhost:5080")
    .AllowAnyHeader()
    .AllowAnyMethod()));

builder.Services.AddControllers().AddJsonOptions(o =>
    o.JsonSerializerOptions.Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping);

var app = builder.Build();

app.Logger.LogInformation("Conversation interpreter: {Interpreter}", interpreterDescription);

// Idempotent demo seed at startup (DATA_MODEL.md section 5): clinic, services,
// working hours. A seed failure must not stop the API from starting.
using (var scope = app.Services.CreateScope())
{
    try
    {
        await scope.ServiceProvider.GetRequiredService<DemoSeeder>().SeedAsync();
        if (app.Configuration.GetValue("Demo:SeedScenarios", true))
        {
            await scope.ServiceProvider.GetRequiredService<DemoDataSeeder>().SeedAsync();
        }
    }
    catch (Exception ex)
    {
        scope.ServiceProvider.GetRequiredService<ILogger<Program>>()
            .LogError(ex, "Demo seed failed at startup");
    }
}

app.UseDefaultFiles();
app.UseStaticFiles();
app.UseCors("dashboard");
app.UseMiddleware<DemoKeyMiddleware>();
app.MapControllers();

app.Run();
