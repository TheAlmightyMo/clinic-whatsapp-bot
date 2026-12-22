using System.Text.Json;
using Microsoft.Extensions.Options;

namespace ClinicBot.Api.Dashboard;

/// <summary>
/// Gates every <c>/api/*</c> route behind the X-Demo-Key header (API_CONTRACT.md
/// section 1): a wrong or missing key gets 401 <c>unauthorized</c> as problem+json.
/// <c>/health</c> and <c>/webhook</c> are not under /api and stay open.
/// </summary>
public sealed class DemoKeyMiddleware
{
    private readonly RequestDelegate _next;
    private readonly string? _apiKey;

    public DemoKeyMiddleware(RequestDelegate next, IOptions<DashboardOptions> options)
    {
        _next = next;
        _apiKey = options.Value.ApiKey;
    }

    public async Task InvokeAsync(HttpContext context)
    {
        if (context.Request.Path.StartsWithSegments("/api"))
        {
            var provided = context.Request.Headers["X-Demo-Key"].ToString();
            if (string.IsNullOrEmpty(_apiKey) || !FixedEquals(provided, _apiKey))
            {
                await WriteUnauthorizedAsync(context);
                return;
            }
        }

        await _next(context);
    }

    private static async Task WriteUnauthorizedAsync(HttpContext context)
    {
        context.Response.StatusCode = StatusCodes.Status401Unauthorized;
        context.Response.ContentType = "application/problem+json";
        await context.Response.WriteAsync(JsonSerializer.Serialize(new
        {
            type = "https://httpstatuses.io/401",
            title = "Unauthorized",
            status = 401,
            code = "unauthorized",
        }));
    }

    // Length-independent comparison so a wrong key can't be timed.
    private static bool FixedEquals(string a, string b)
    {
        var diff = a.Length ^ b.Length;
        for (var i = 0; i < a.Length && i < b.Length; i++)
        {
            diff |= a[i] ^ b[i];
        }

        return diff == 0;
    }
}
