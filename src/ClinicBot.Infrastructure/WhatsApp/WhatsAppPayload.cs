using System.Text.Json;
using ClinicBot.Domain.Messaging;

namespace ClinicBot.Infrastructure.WhatsApp;

/// <summary>
/// Builds the WhatsApp Cloud API request body for one outbound message
/// (API_CONTRACT.md). Pure and serialisable, so the shape is unit-tested without a
/// network call. Text is capped to WhatsApp's documented field limits so a long
/// label can never 400 a whole reply mid-conversation.
/// </summary>
public static class WhatsAppPayload
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    /// <summary>
    /// <paramref name="recipient"/> is a phone/wa_id, unless
    /// <paramref name="isBusinessScopedUserId"/>: Meta's new privacy identity gives a
    /// sender only a business-scoped user_id (BSUID, e.g. "EG.1161603973157445") and
    /// no phone, and a reply must then set `recipient` to the full BSUID and omit `to`.
    /// </summary>
    public static string Build(string recipient, bool isBusinessScopedUserId, OutboundMessage message)
    {
        var payload = new Dictionary<string, object?> { ["messaging_product"] = "whatsapp" };
        if (isBusinessScopedUserId)
        {
            payload["recipient"] = recipient;
        }
        else
        {
            payload["recipient_type"] = "individual";
            payload["to"] = recipient;
        }

        switch (message)
        {
            case TextMessage t:
                payload["type"] = "text";
                payload["text"] = new Dictionary<string, object?> { ["preview_url"] = false, ["body"] = Cap(t.Body, 4096) };
                break;

            case ButtonMessage b:
                payload["type"] = "interactive";
                payload["interactive"] = Interactive("button", b.Header, b.Body, b.Footer, new Dictionary<string, object?>
                {
                    ["buttons"] = b.Buttons.Take(3).Select(x => new Dictionary<string, object?>
                    {
                        ["type"] = "reply",
                        ["reply"] = new Dictionary<string, object?> { ["id"] = Cap(x.Id, 256), ["title"] = Cap(x.Title, 20) },
                    }).ToList(),
                });
                break;

            case ListMessage l:
                payload["type"] = "interactive";
                payload["interactive"] = Interactive("list", l.Header, l.Body, l.Footer, new Dictionary<string, object?>
                {
                    ["button"] = Cap(l.ButtonText, 20),
                    ["sections"] = l.Sections.Select(sec => Prune(new Dictionary<string, object?>
                    {
                        ["title"] = sec.Title is null ? null : Cap(sec.Title, 24),
                        ["rows"] = sec.Rows.Take(10).Select(r => Prune(new Dictionary<string, object?>
                        {
                            ["id"] = Cap(r.Id, 200),
                            ["title"] = Cap(r.Title, 24),
                            ["description"] = r.Description is null ? null : Cap(r.Description, 72),
                        })).ToList(),
                    })).ToList(),
                });
                break;

            default:
                throw new NotSupportedException($"No WhatsApp payload for {message.GetType().Name}");
        }

        return JsonSerializer.Serialize(payload, Json);
    }

    private static Dictionary<string, object?> Interactive(
        string type, string? header, string body, string? footer, Dictionary<string, object?> action)
        => Prune(new Dictionary<string, object?>
        {
            ["type"] = type,
            ["header"] = header is null ? null : new Dictionary<string, object?> { ["type"] = "text", ["text"] = Cap(header, 60) },
            ["body"] = new Dictionary<string, object?> { ["text"] = Cap(body, 1024) },
            ["footer"] = footer is null ? null : new Dictionary<string, object?> { ["text"] = Cap(footer, 60) },
            ["action"] = action,
        });

    private static Dictionary<string, object?> Prune(Dictionary<string, object?> d)
    {
        foreach (var key in d.Where(kv => kv.Value is null).Select(kv => kv.Key).ToList())
        {
            d.Remove(key);
        }

        return d;
    }

    private static string Cap(string s, int max) => s.Length <= max ? s : s[..max];
}
