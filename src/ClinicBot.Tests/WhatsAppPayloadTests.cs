using System.Text.Json;
using ClinicBot.Domain.Messaging;
using ClinicBot.Infrastructure.WhatsApp;
using Xunit;

namespace ClinicBot.Tests;

public class WhatsAppPayloadTests
{
    private static JsonElement Build(string to, OutboundMessage m)
        => JsonDocument.Parse(WhatsAppPayload.Build(to, false, m)).RootElement;

    [Fact]
    public void Business_scoped_user_id_uses_recipient_and_omits_to()
    {
        var p = JsonDocument.Parse(WhatsAppPayload.Build("EG.1161603973157445", true, new TextMessage("hi"))).RootElement;
        Assert.Equal("EG.1161603973157445", p.GetProperty("recipient").GetString());
        Assert.False(p.TryGetProperty("to", out _));
        Assert.False(p.TryGetProperty("recipient_type", out _)); // only meaningful with `to`
        Assert.Equal("text", p.GetProperty("type").GetString());
    }

    [Fact]
    public void Text_message_has_the_cloud_api_shape()
    {
        var p = Build("201001234567", new TextMessage("مرحبا"));
        Assert.Equal("whatsapp", p.GetProperty("messaging_product").GetString());
        Assert.Equal("201001234567", p.GetProperty("to").GetString());
        Assert.Equal("text", p.GetProperty("type").GetString());
        Assert.Equal("مرحبا", p.GetProperty("text").GetProperty("body").GetString());
        Assert.False(p.GetProperty("text").GetProperty("preview_url").GetBoolean());
    }

    [Fact]
    public void Button_message_maps_reply_buttons_and_omits_absent_header_footer()
    {
        var m = new ButtonMessage(null, "Body text", null,
            new[] { new ReplyButton("book:now", "Book now"), new ReplyButton("book:team", "Talk to team") });
        var i = Build("2010", m).GetProperty("interactive");
        Assert.Equal("button", i.GetProperty("type").GetString());
        Assert.Equal("Body text", i.GetProperty("body").GetProperty("text").GetString());
        Assert.False(i.TryGetProperty("header", out _));
        Assert.False(i.TryGetProperty("footer", out _));
        var buttons = i.GetProperty("action").GetProperty("buttons");
        Assert.Equal(2, buttons.GetArrayLength());
        Assert.Equal("book:now", buttons[0].GetProperty("reply").GetProperty("id").GetString());
        Assert.Equal("Book now", buttons[0].GetProperty("reply").GetProperty("title").GetString());
    }

    [Fact]
    public void Button_header_is_included_when_present()
    {
        var p = Build("2010", new ButtonMessage("Scaling", "b", null, new[] { new ReplyButton("x", "y") }));
        Assert.Equal("Scaling", p.GetProperty("interactive").GetProperty("header").GetProperty("text").GetString());
    }

    [Fact]
    public void Button_title_is_capped_to_twenty_chars()
    {
        var p = Build("2010", new ButtonMessage(null, "b", null, new[] { new ReplyButton("id", new string('x', 40)) }));
        var title = p.GetProperty("interactive").GetProperty("action").GetProperty("buttons")[0]
            .GetProperty("reply").GetProperty("title").GetString();
        Assert.Equal(20, title!.Length);
    }

    [Fact]
    public void List_message_maps_sections_and_rows_and_omits_absent_description()
    {
        var rows = new[] { new ListRow("svc:cleaning", "Cleaning", "30 min"), new ListRow("svc:white", "Whitening", null) };
        var m = new ListMessage("Our services", "Pick one", "footer", "Choose", new[] { new ListSection("Services", rows) });
        var i = Build("2010", m).GetProperty("interactive");
        Assert.Equal("list", i.GetProperty("type").GetString());
        Assert.Equal("Choose", i.GetProperty("action").GetProperty("button").GetString());
        Assert.Equal("footer", i.GetProperty("footer").GetProperty("text").GetString());
        var section = i.GetProperty("action").GetProperty("sections")[0];
        Assert.Equal("Services", section.GetProperty("title").GetString());
        var row0 = section.GetProperty("rows")[0];
        Assert.Equal("svc:cleaning", row0.GetProperty("id").GetString());
        Assert.Equal("Cleaning", row0.GetProperty("title").GetString());
        Assert.Equal("30 min", row0.GetProperty("description").GetString());
        Assert.False(section.GetProperty("rows")[1].TryGetProperty("description", out _)); // null -> omitted
    }
}
