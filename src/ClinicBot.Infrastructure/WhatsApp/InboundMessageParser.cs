using System.Text.Json;
using ClinicBot.Domain.Enums;
using ClinicBot.Infrastructure.Queue;

namespace ClinicBot.Infrastructure.WhatsApp;

/// <summary>
/// Turns a Meta webhook body into <see cref="InboundMessage"/> items
/// (API_CONTRACT.md section 3.2). Handles both the new identity format
/// (<c>from_user_id</c> / <c>contacts[].user_id</c> / <c>profile.username</c>,
/// no phone) and the classic one (<c>from</c> / <c>wa_id</c>). Silently yields
/// nothing for non-whatsapp_business_account bodies, non-"messages" changes, and
/// messages without an id. Pure — unit tested directly.
/// </summary>
public static class InboundMessageParser
{
    public static IReadOnlyList<InboundMessage> Parse(byte[] rawBody)
    {
        var result = new List<InboundMessage>();
        JsonDocument doc;
        try
        {
            doc = JsonDocument.Parse(rawBody);
        }
        catch (JsonException)
        {
            return result;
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
                return result;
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

                    var phoneNumberId = GetPhoneNumberId(value);
                    if (phoneNumberId is null)
                    {
                        continue; // not addressed to a known number
                    }

                    if (!value.TryGetProperty("messages", out var messages) || messages.ValueKind != JsonValueKind.Array)
                    {
                        continue; // statuses-only or other; handled elsewhere
                    }

                    var contacts = value.TryGetProperty("contacts", out var c) && c.ValueKind == JsonValueKind.Array
                        ? c
                        : default;

                    foreach (var message in messages.EnumerateArray())
                    {
                        var parsed = ParseOne(message, contacts, phoneNumberId);
                        if (parsed is not null)
                        {
                            result.Add(parsed);
                        }
                    }
                }
            }
        }

        return result;
    }

    private static string? GetPhoneNumberId(JsonElement value)
    {
        if (value.TryGetProperty("metadata", out var md)
            && md.ValueKind == JsonValueKind.Object
            && md.TryGetProperty("phone_number_id", out var pid)
            && pid.ValueKind == JsonValueKind.String)
        {
            return pid.GetString();
        }

        return null;
    }

    private static InboundMessage? ParseOne(JsonElement message, JsonElement contacts, string phoneNumberId)
    {
        if (!message.TryGetProperty("id", out var idEl) || idEl.ValueKind != JsonValueKind.String)
        {
            return null; // messages without an id are ignored
        }

        var fromUserId = GetString(message, "from_user_id");
        var fromPhone = GetString(message, "from");
        var userId = fromUserId ?? fromPhone;
        if (string.IsNullOrEmpty(userId))
        {
            return null; // no identity to key on
        }

        var contact = FindContact(contacts, userId, fromPhone);
        string? username = null, profileName = null, contactWaId = null;
        if (contact is JsonElement ct)
        {
            contactWaId = GetString(ct, "wa_id");
            if (ct.TryGetProperty("profile", out var profile) && profile.ValueKind == JsonValueKind.Object)
            {
                username = GetString(profile, "username");
                profileName = GetString(profile, "name");
            }
        }

        // Old format: "from" is a phone number and there was no from_user_id.
        var waId = contactWaId ?? (fromUserId is null ? fromPhone : null);

        var typeString = GetString(message, "type") ?? "unknown";
        var type = MapType(typeString);
        var (text, replyId) = ExtractTextAndReplyId(message, type);

        var timestamp = ParseTimestamp(GetString(message, "timestamp"));

        return new InboundMessage
        {
            PhoneNumberId = phoneNumberId,
            UserId = userId,
            WaId = waId,
            Username = username,
            ProfileName = profileName,
            WaMessageId = idEl.GetString()!,
            Type = type,
            Text = text,
            ReplyId = replyId,
            RawPayload = message.GetRawText(),
            Timestamp = timestamp,
        };
    }

    private static JsonElement? FindContact(JsonElement contacts, string userId, string? phone)
    {
        if (contacts.ValueKind != JsonValueKind.Array)
        {
            return null;
        }

        JsonElement? first = null;
        foreach (var contact in contacts.EnumerateArray())
        {
            first ??= contact;
            if (GetString(contact, "user_id") == userId || (phone is not null && GetString(contact, "wa_id") == phone))
            {
                return contact;
            }
        }

        return first;
    }

    private static (string? Text, string? ReplyId) ExtractTextAndReplyId(JsonElement message, MessageType type)
    {
        if (type == MessageType.Text
            && message.TryGetProperty("text", out var t)
            && t.ValueKind == JsonValueKind.Object)
        {
            return (GetString(t, "body"), null);
        }

        if (type == MessageType.Interactive
            && message.TryGetProperty("interactive", out var it)
            && it.ValueKind == JsonValueKind.Object)
        {
            if (it.TryGetProperty("button_reply", out var br) && br.ValueKind == JsonValueKind.Object)
            {
                return (GetString(br, "title"), GetString(br, "id"));
            }

            if (it.TryGetProperty("list_reply", out var lr) && lr.ValueKind == JsonValueKind.Object)
            {
                return (GetString(lr, "title"), GetString(lr, "id"));
            }
        }

        return (null, null);
    }

    private static MessageType MapType(string type) => type switch
    {
        "text" => MessageType.Text,
        "interactive" => MessageType.Interactive,
        "button" => MessageType.ButtonReply,
        "image" => MessageType.Image,
        "audio" => MessageType.Audio,
        "video" => MessageType.Video,
        "document" => MessageType.Document,
        "sticker" => MessageType.Sticker,
        "location" => MessageType.Location,
        _ => MessageType.Unsupported,
    };

    private static DateTimeOffset ParseTimestamp(string? unixSeconds)
        => long.TryParse(unixSeconds, out var s)
            ? DateTimeOffset.FromUnixTimeSeconds(s)
            : DateTimeOffset.UtcNow;

    private static string? GetString(JsonElement element, string property)
        => element.ValueKind == JsonValueKind.Object
            && element.TryGetProperty(property, out var v)
            && v.ValueKind == JsonValueKind.String
            ? v.GetString()
            : null;
}
