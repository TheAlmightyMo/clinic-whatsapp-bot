using System.Text;
using ClinicBot.Domain.Enums;
using ClinicBot.Infrastructure.Queue;
using ClinicBot.Infrastructure.WhatsApp;
using Xunit;

namespace ClinicBot.Tests;

public class InboundMessageParserTests
{
    private static IReadOnlyList<InboundMessage> Parse(string json)
        => InboundMessageParser.Parse(Encoding.UTF8.GetBytes(json));

    [Fact]
    public void New_identity_format_extracts_user_id_and_username_without_phone()
    {
        const string json = """
        {"object":"whatsapp_business_account","entry":[{"id":"1497572598531430","changes":[{"field":"messages","value":{"messaging_product":"whatsapp","metadata":{"display_phone_number":"15556614299","phone_number_id":"1427853883755148"},"contacts":[{"profile":{"name":"Mahmood Mido","username":"Mahmood_Mido25"},"user_id":"EG.1161603973157445"}],"messages":[{"from_user_id":"EG.1161603973157445","id":"wamid.ABC","timestamp":"1797886423","type":"text","text":{"body":"مرحبا"}}]}}]}]}
        """;
        var m = Assert.Single(Parse(json));
        Assert.Equal("1427853883755148", m.PhoneNumberId);
        Assert.Equal("EG.1161603973157445", m.UserId);
        Assert.Null(m.WaId);
        Assert.Equal("Mahmood_Mido25", m.Username);
        Assert.Equal("Mahmood Mido", m.ProfileName);
        Assert.Equal("wamid.ABC", m.WaMessageId);
        Assert.Equal(MessageType.Text, m.Type);
        Assert.Equal("مرحبا", m.Text);
    }

    [Fact]
    public void Classic_format_uses_phone_as_identity_and_wa_id()
    {
        const string json = """
        {"object":"whatsapp_business_account","entry":[{"id":"1","changes":[{"field":"messages","value":{"metadata":{"phone_number_id":"PID"},"contacts":[{"profile":{"name":"Ahmed"},"wa_id":"971501234567"}],"messages":[{"from":"971501234567","id":"wamid.OLD","timestamp":"1766301600","type":"text","text":{"body":"hi"}}]}}]}]}
        """;
        var m = Assert.Single(Parse(json));
        Assert.Equal("971501234567", m.UserId);
        Assert.Equal("971501234567", m.WaId);
        Assert.Equal("Ahmed", m.ProfileName);
        Assert.Equal(MessageType.Text, m.Type);
    }

    [Fact]
    public void Interactive_reply_maps_to_interactive_with_title()
    {
        const string json = """
        {"object":"whatsapp_business_account","entry":[{"id":"1","changes":[{"field":"messages","value":{"metadata":{"phone_number_id":"PID"},"messages":[{"from_user_id":"EG.1","id":"wamid.INT","type":"interactive","interactive":{"type":"button_reply","button_reply":{"id":"book:now","title":"احجز الآن"}}}]}}]}]}
        """;
        var m = Assert.Single(Parse(json));
        Assert.Equal(MessageType.Interactive, m.Type);
        Assert.Equal("احجز الآن", m.Text);
    }

    [Fact]
    public void Message_without_id_is_ignored()
    {
        const string json = """
        {"object":"whatsapp_business_account","entry":[{"id":"1","changes":[{"field":"messages","value":{"metadata":{"phone_number_id":"PID"},"messages":[{"from_user_id":"EG.1","type":"text","text":{"body":"x"}}]}}]}]}
        """;
        Assert.Empty(Parse(json));
    }

    [Fact]
    public void Statuses_only_non_messages_and_non_business_account_yield_nothing()
    {
        Assert.Empty(Parse("""{"object":"whatsapp_business_account","entry":[{"id":"1","changes":[{"field":"messages","value":{"metadata":{"phone_number_id":"PID"},"statuses":[{"id":"wamid.S","status":"delivered"}]}}]}]}"""));
        Assert.Empty(Parse("""{"object":"whatsapp_business_account","entry":[{"id":"1","changes":[{"field":"account_update","value":{}}]}]}"""));
        Assert.Empty(Parse("""{"object":"page","entry":[]}"""));
        Assert.Empty(Parse("not json"));
    }
}
