using System.Net;
using ClinicBot.Domain.Messaging;
using ClinicBot.Infrastructure.WhatsApp;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit;

namespace ClinicBot.Tests;

public class HttpWhatsAppSenderTests
{
    private sealed class StubHandler : HttpMessageHandler
    {
        private readonly HttpStatusCode _status;
        private readonly string _body;
        public HttpRequestMessage? Captured;
        public string? CapturedBody;

        public StubHandler(HttpStatusCode status, string body)
        {
            _status = status;
            _body = body;
        }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Captured = request;
            CapturedBody = request.Content is null ? null : await request.Content.ReadAsStringAsync(ct);
            return new HttpResponseMessage(_status) { Content = new StringContent(_body) };
        }
    }

    private static HttpWhatsAppSender Sender(StubHandler handler) => new(
        new HttpClient(handler),
        Options.Create(new WhatsAppOptions { ApiVersion = "v21.0", PhoneNumberId = "PID", AccessToken = "TOKEN" }),
        NullLogger<HttpWhatsAppSender>.Instance);

    [Fact]
    public async Task Success_returns_the_wa_message_id_and_posts_to_the_messages_endpoint()
    {
        var handler = new StubHandler(HttpStatusCode.OK, "{\"messages\":[{\"id\":\"wamid.ABC\"}]}");
        var result = await Sender(handler).SendAsync("userid", "201000", new TextMessage("hi"));

        Assert.True(result.Success);
        Assert.Equal("wamid.ABC", result.WaMessageId);
        Assert.Equal(HttpMethod.Post, handler.Captured!.Method);
        Assert.Contains("v21.0/PID/messages", handler.Captured.RequestUri!.ToString());
        Assert.Equal("Bearer", handler.Captured.Headers.Authorization!.Scheme);
        Assert.Contains("\"to\":\"201000\"", handler.CapturedBody); // prefers wa_id when present
    }

    [Fact]
    public async Task Failure_returns_the_meta_error_code_without_throwing()
    {
        var handler = new StubHandler(HttpStatusCode.BadRequest, "{\"error\":{\"code\":131030,\"message\":\"not in allowed list\"}}");
        var result = await Sender(handler).SendAsync("userid", null, new TextMessage("hi"));

        Assert.False(result.Success);
        Assert.Equal("131030", result.ErrorCode);
    }

    [Fact]
    public async Task Uses_recipient_for_a_business_scoped_user_id_when_no_wa_id()
    {
        var handler = new StubHandler(HttpStatusCode.OK, "{\"messages\":[{\"id\":\"x\"}]}");
        await Sender(handler).SendAsync("EG.1161603973157445", null, new TextMessage("hi"));
        Assert.Contains("\"recipient\":\"EG.1161603973157445\"", handler.CapturedBody);
        Assert.DoesNotContain("\"to\":", handler.CapturedBody); // no phone -> no `to`
    }
}
