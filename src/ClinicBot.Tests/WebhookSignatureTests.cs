using System.Security.Cryptography;
using System.Text;
using ClinicBot.Infrastructure.WhatsApp;
using Xunit;

namespace ClinicBot.Tests;

public class WebhookSignatureTests
{
    private const string Secret = "test_app_secret_0123456789";

    private static string Sign(string secret, byte[] body)
    {
        using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(secret));
        return "sha256=" + Convert.ToHexString(hmac.ComputeHash(body)).ToLowerInvariant();
    }

    [Fact]
    public void Valid_signature_passes()
    {
        var body = Encoding.UTF8.GetBytes("{\"object\":\"whatsapp_business_account\"}");
        var verifier = new WebhookSignatureVerifier(Secret);
        Assert.True(verifier.IsValid(body, Sign(Secret, body)));
    }

    [Fact]
    public void Wrong_secret_fails()
    {
        var body = Encoding.UTF8.GetBytes("{\"object\":\"whatsapp_business_account\"}");
        var verifier = new WebhookSignatureVerifier(Secret);
        Assert.False(verifier.IsValid(body, Sign("the_wrong_secret", body)));
    }

    [Fact]
    public void Tampered_body_fails()
    {
        var signed = Encoding.UTF8.GetBytes("{\"a\":1}");
        var signature = Sign(Secret, signed);
        var tampered = Encoding.UTF8.GetBytes("{\"a\":2}");
        var verifier = new WebhookSignatureVerifier(Secret);
        Assert.False(verifier.IsValid(tampered, signature));
    }

    [Fact]
    public void Missing_or_empty_header_fails()
    {
        var body = Encoding.UTF8.GetBytes("{}");
        var verifier = new WebhookSignatureVerifier(Secret);
        Assert.False(verifier.IsValid(body, null));
        Assert.False(verifier.IsValid(body, string.Empty));
    }
}
