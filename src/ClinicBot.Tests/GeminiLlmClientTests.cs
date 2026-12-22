using System.Net;
using System.Text;
using ClinicBot.Infrastructure.Llm;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit;

namespace ClinicBot.Tests;

public class GeminiLlmClientTests
{
    private sealed class StubHandler : HttpMessageHandler
    {
        private readonly HttpStatusCode _status;
        private readonly string _body;
        public HttpRequestMessage? Captured { get; private set; }

        public StubHandler(string body, HttpStatusCode status = HttpStatusCode.OK)
        {
            _body = body;
            _status = status;
        }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Captured = request;
            return Task.FromResult(new HttpResponseMessage(_status)
            {
                Content = new StringContent(_body, Encoding.UTF8, "application/json"),
            });
        }
    }

    private static GeminiLlmClient Client(StubHandler handler, LlmOptions options)
        => new(new HttpClient(handler), Options.Create(options), NullLogger<GeminiLlmClient>.Instance);

    [Fact]
    public async Task Uses_the_native_endpoint_with_the_api_key_header_and_extracts_text()
    {
        var json = "{\"candidates\":[{\"content\":{\"parts\":[{\"text\":\"{\\\"intent\\\":\\\"book\\\"}\"}]}}]}";
        var handler = new StubHandler(json);
        var client = Client(handler, new LlmOptions { ApiKey = "AQ.test", Model = "gemini-flash-lite-latest" });

        var text = await client.CompleteAsync("system", "user");

        Assert.Contains("\"intent\":\"book\"", text);
        Assert.Contains("generativelanguage.googleapis.com", handler.Captured!.RequestUri!.ToString());
        Assert.Contains("gemini-flash-lite-latest:generateContent", handler.Captured.RequestUri!.ToString());
        Assert.True(handler.Captured.Headers.Contains("x-goog-api-key"));
    }

    [Fact]
    public async Task No_key_returns_null_without_calling_the_network()
    {
        var handler = new StubHandler("{}");
        var client = Client(handler, new LlmOptions { ApiKey = null });

        Assert.Null(await client.CompleteAsync("s", "u"));
        Assert.Null(handler.Captured); // never sent
    }

    [Fact]
    public async Task An_http_error_returns_null()
    {
        var handler = new StubHandler("{\"error\":{\"code\":429}}", HttpStatusCode.TooManyRequests);
        var client = Client(handler, new LlmOptions { ApiKey = "AQ.test" });

        Assert.Null(await client.CompleteAsync("s", "u"));
    }
}
