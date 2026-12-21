using System.Text.Json;
using ClinicBot.Domain.Enums;

namespace ClinicBot.Infrastructure.WhatsApp;

/// <summary>A single idempotency key extracted from a webhook payload.</summary>
public readonly record struct WebhookEventRef(string Key, WebhookEventKind Kind);

/// <summary>
/// Extracts the idempotency keys from a Meta webhook body (ARCHITECTURE.md
/// section 3): messages -> "msg:{id}", statuses -> "status:{id}:{status}".
/// Silently yields nothing for bodies that are not whatsapp_business_account,
/// changes whose field is not "messages", and messages without an id
/// (API_CONTRACT.md section 3.2). Pure and side-effect free, so it is unit
/// tested directly.
/// </summary>
public static class WebhookEventParser
{
    public static IReadOnlyList<WebhookEventRef> ExtractEvents(byte[] rawBody)
    {
        var events = new List<WebhookEventRef>();
        JsonDocument doc;
        try
        {
            doc = JsonDocument.Parse(rawBody);
        }
        catch (JsonException)
        {
            return events;
        }

        using (doc)
        {
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object
                || !root.TryGetProperty("object", out var obj)
                || obj.GetString() != "whatsapp_business_account"
                || !root.TryGetProperty("entry", out var entries)
                || entries.ValueKind != JsonValueKind.Array)
            {
                return events;
            }

            foreach (var entry in entries.EnumerateArray())
            {
                if (!entry.TryGetProperty("changes", out var changes) || changes.ValueKind != JsonValueKind.Array)
                {
                    continue;
                }

                foreach (var change in changes.EnumerateArray())
                {
                    if (!change.TryGetProperty("field", out var field) || field.GetString() != "messages")
                    {
                        continue;
                    }

                    if (!change.TryGetProperty("value", out var value) || value.ValueKind != JsonValueKind.Object)
                    {
                        continue;
                    }

                    if (value.TryGetProperty("messages", out var messages) && messages.ValueKind == JsonValueKind.Array)
                    {
                        foreach (var message in messages.EnumerateArray())
                        {
                            if (message.TryGetProperty("id", out var id) && id.ValueKind == JsonValueKind.String)
                            {
                                events.Add(new WebhookEventRef($"msg:{id.GetString()}", WebhookEventKind.Message));
                            }
                        }
                    }

                    if (value.TryGetProperty("statuses", out var statuses) && statuses.ValueKind == JsonValueKind.Array)
                    {
                        foreach (var status in statuses.EnumerateArray())
                        {
                            if (status.TryGetProperty("id", out var sid) && sid.ValueKind == JsonValueKind.String
                                && status.TryGetProperty("status", out var st) && st.ValueKind == JsonValueKind.String)
                            {
                                events.Add(new WebhookEventRef($"status:{sid.GetString()}:{st.GetString()}", WebhookEventKind.Status));
                            }
                        }
                    }
                }
            }
        }

        return events;
    }
}
