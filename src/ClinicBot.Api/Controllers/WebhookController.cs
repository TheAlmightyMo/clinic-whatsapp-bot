using System.Text;
using ClinicBot.Domain.Common;
using ClinicBot.Domain.Entities;
using ClinicBot.Infrastructure.Persistence;
using ClinicBot.Infrastructure.Queue;
using ClinicBot.Infrastructure.WhatsApp;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace ClinicBot.Api.Controllers;

[ApiController]
[Route("webhook")]
public sealed class WebhookController : ControllerBase
{
    private readonly IWebhookSignatureVerifier _signatureVerifier;
    private readonly AppDbContext _db;
    private readonly IInboundQueue _queue;
    private readonly ProcessedMessageTracker _seen;
    private readonly WhatsAppOptions _options;
    private readonly ILogger<WebhookController> _logger;

    public WebhookController(
        IWebhookSignatureVerifier signatureVerifier,
        AppDbContext db,
        IInboundQueue queue,
        ProcessedMessageTracker seen,
        IOptions<WhatsAppOptions> options,
        ILogger<WebhookController> logger)
    {
        _signatureVerifier = signatureVerifier;
        _db = db;
        _queue = queue;
        _seen = seen;
        _options = options.Value;
        _logger = logger;
    }

    // GET /webhook — Meta verification handshake (API_CONTRACT.md 3.1).
    [HttpGet]
    public IActionResult Verify(
        [FromQuery(Name = "hub.mode")] string? mode,
        [FromQuery(Name = "hub.verify_token")] string? verifyToken,
        [FromQuery(Name = "hub.challenge")] string? challenge)
    {
        if (mode == "subscribe"
            && !string.IsNullOrEmpty(_options.VerifyToken)
            && verifyToken == _options.VerifyToken)
        {
            return Content(challenge ?? string.Empty, "text/plain");
        }

        return StatusCode(StatusCodes.Status403Forbidden);
    }

    // POST /webhook — receive events (API_CONTRACT.md 3.2, CONSTITUTION art. 4).
    [HttpPost]
    public async Task<IActionResult> Receive()
    {
        var rawBody = await ReadRawBodyAsync();
        var signature = Request.Headers["X-Hub-Signature-256"].ToString();

        if (!_signatureVerifier.IsValid(rawBody, signature))
        {
            _logger.LogWarning("Rejected webhook POST: missing or invalid X-Hub-Signature-256");
            var problem = new ProblemDetails
            {
                Status = StatusCodes.Status401Unauthorized,
                Title = "Invalid signature",
                Type = "https://httpstatuses.io/401",
                Detail = "The webhook signature was missing or did not match."
            };
            problem.Extensions["code"] = "invalid_signature";
            return new ObjectResult(problem)
            {
                StatusCode = StatusCodes.Status401Unauthorized,
                ContentTypes = { "application/problem+json" }
            };
        }

        // Valid signature: log the raw event(s) for idempotency, then ALWAYS 200
        // (CONSTITUTION art. 4 — even if logging fails). No conversation logic and
        // no Meta/Google calls here; real processing comes in a later session.
        try
        {
            await LogEventsAsync(rawBody);
            await EnqueueInboundAsync(rawBody);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Webhook post-processing failed after a valid signature");
        }

        return Ok(new { received = true });
    }

    private async Task<byte[]> ReadRawBodyAsync()
    {
        using var buffer = new MemoryStream();
        await Request.Body.CopyToAsync(buffer);
        return buffer.ToArray();
    }

    // Parse the body into inbound messages and hand them to the queue; the
    // background worker persists them. Statuses and non-message events add nothing.
    private async Task EnqueueInboundAsync(byte[] rawBody)
    {
        foreach (var message in InboundMessageParser.Parse(rawBody))
        {
            // Drop a re-delivered message id here, before it can produce a second
            // reply. The durable dedup in InboundProcessor still guards across restarts.
            if (!_seen.TryMarkNew(message.WaMessageId))
            {
                _logger.LogInformation("Duplicate inbound {Id} dropped at ingestion (Meta retry)", message.WaMessageId);
                continue;
            }

            await _queue.EnqueueAsync(message);
        }
    }

    private async Task LogEventsAsync(byte[] rawBody)
    {
        var events = WebhookEventParser.ExtractEvents(rawBody);
        if (events.Count == 0)
        {
            return;
        }

        var raw = Encoding.UTF8.GetString(rawBody);
        var now = DateTimeOffset.UtcNow.UtcDateTime;
        var added = 0;

        foreach (var evt in events)
        {
            if (await _db.WebhookEvents.AnyAsync(w => w.EventKey == evt.Key))
            {
                continue; // already logged — idempotent, no duplicate row
            }

            _db.WebhookEvents.Add(new WebhookEvent
            {
                Id = UuidV7.NewGuid(),
                EventKey = evt.Key,
                Kind = evt.Kind,
                ReceivedAt = now,
                Raw = raw
            });
            added++;
        }

        if (added == 0)
        {
            return;
        }

        try
        {
            await _db.SaveChangesAsync();
        }
        catch (DbUpdateException ex)
        {
            // A concurrent request inserted the same event_key first; the unique
            // index on event_key did its job. Not an error for idempotency.
            _logger.LogInformation(ex, "Duplicate webhook event ignored on unique index");
        }
    }
}
