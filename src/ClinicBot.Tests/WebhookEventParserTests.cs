using System.Text;
using ClinicBot.Domain.Enums;
using ClinicBot.Infrastructure.WhatsApp;
using Xunit;

namespace ClinicBot.Tests;

public class WebhookEventParserTests
{
    private static IReadOnlyList<WebhookEventRef> Parse(string json)
        => WebhookEventParser.ExtractEvents(Encoding.UTF8.GetBytes(json));

    [Fact]
    public void Message_yields_msg_key()
    {
        const string json = """
        {"object":"whatsapp_business_account","entry":[{"id":"1","changes":[{"field":"messages","value":{"messages":[{"from":"971501234567","id":"wamid.ABC","type":"text","text":{"body":"hi"}}]}}]}]}
        """;
        var e = Assert.Single(Parse(json));
        Assert.Equal("msg:wamid.ABC", e.Key);
        Assert.Equal(WebhookEventKind.Message, e.Kind);
    }

    [Fact]
    public void Status_yields_status_key()
    {
        const string json = """
        {"object":"whatsapp_business_account","entry":[{"id":"1","changes":[{"field":"messages","value":{"statuses":[{"id":"wamid.XYZ","status":"delivered","recipient_id":"971501234567"}]}}]}]}
        """;
        var e = Assert.Single(Parse(json));
        Assert.Equal("status:wamid.XYZ:delivered", e.Key);
        Assert.Equal(WebhookEventKind.Status, e.Kind);
    }

    [Fact]
    public void Same_payload_yields_identical_key_for_idempotency()
    {
        const string json = """
        {"object":"whatsapp_business_account","entry":[{"id":"1","changes":[{"field":"messages","value":{"messages":[{"id":"wamid.DUP","type":"text"}]}}]}]}
        """;
        // Deterministic key -> the unique index on event_key blocks the 2nd insert.
        Assert.Equal("msg:wamid.DUP", Parse(json)[0].Key);
        Assert.Equal(Parse(json)[0].Key, Parse(json)[0].Key);
    }

    [Fact]
    public void Message_without_id_is_ignored()
    {
        const string json = """
        {"object":"whatsapp_business_account","entry":[{"id":"1","changes":[{"field":"messages","value":{"messages":[{"type":"text","text":{"body":"hi"}}]}}]}]}
        """;
        Assert.Empty(Parse(json));
    }

    [Fact]
    public void Non_business_account_is_ignored()
    {
        Assert.Empty(Parse("""{"object":"page","entry":[]}"""));
    }

    [Fact]
    public void Non_messages_field_is_ignored()
    {
        const string json = """
        {"object":"whatsapp_business_account","entry":[{"id":"1","changes":[{"field":"account_update","value":{}}]}]}
        """;
        Assert.Empty(Parse(json));
    }

    [Fact]
    public void Garbage_body_is_ignored()
    {
        Assert.Empty(Parse("not json at all"));
    }
}
