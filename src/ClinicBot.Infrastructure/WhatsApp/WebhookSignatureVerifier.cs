using System.Security.Cryptography;
using System.Text;

namespace ClinicBot.Infrastructure.WhatsApp;

public interface IWebhookSignatureVerifier
{
    /// <summary>
    /// Validates Meta's X-Hub-Signature-256 header against the HMAC-SHA256 of the
    /// raw request body (API_CONTRACT.md section 3.2). Returns false when the
    /// header or the configured app secret is missing.
    /// </summary>
    bool IsValid(byte[] rawBody, string? signatureHeader);
}

public sealed class WebhookSignatureVerifier : IWebhookSignatureVerifier
{
    private readonly string _appSecret;

    public WebhookSignatureVerifier(string appSecret) => _appSecret = appSecret ?? string.Empty;

    public bool IsValid(byte[] rawBody, string? signatureHeader)
    {
        if (string.IsNullOrEmpty(signatureHeader) || string.IsNullOrEmpty(_appSecret))
        {
            return false;
        }

        using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(_appSecret));
        var hash = hmac.ComputeHash(rawBody);
        var expected = "sha256=" + Convert.ToHexString(hash).ToLowerInvariant();

        // Constant-time comparison over the full "sha256=<hex>" strings.
        var expectedBytes = Encoding.UTF8.GetBytes(expected);
        var headerBytes = Encoding.UTF8.GetBytes(signatureHeader);
        return CryptographicOperations.FixedTimeEquals(expectedBytes, headerBytes);
    }
}
