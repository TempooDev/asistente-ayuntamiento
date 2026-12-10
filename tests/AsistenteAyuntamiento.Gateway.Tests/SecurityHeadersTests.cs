using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace AsistenteAyuntamiento.Gateway.Tests;

/// <summary>The gateway hardens every response for the browser; HSTS only goes out on requests that arrived over HTTPS.</summary>
public sealed class SecurityHeadersTests
{
    private static WebApplicationFactory<Program> Production() =>
        new WebApplicationFactory<Program>().WithWebHostBuilder(builder => builder.UseEnvironment("Production"));

    [Fact]
    public async Task Sets_the_browser_hardening_headers()
    {
        await using var factory = Production();

        var response = await factory.CreateClient().GetAsync("/alive");

        Assert.Equal("nosniff", response.Headers.GetValues("X-Content-Type-Options").Single());
        Assert.Equal("DENY", response.Headers.GetValues("X-Frame-Options").Single());
        Assert.Equal("strict-origin-when-cross-origin", response.Headers.GetValues("Referrer-Policy").Single());
        Assert.True(response.Headers.Contains("Permissions-Policy"));
        Assert.False(response.Headers.Contains("Strict-Transport-Security"));
    }

    [Fact]
    public async Task Sends_HSTS_when_the_proxy_says_the_request_was_HTTPS()
    {
        await using var factory = Production();
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("X-Forwarded-Proto", "https");

        var response = await client.GetAsync("/alive");

        Assert.Equal("max-age=31536000", response.Headers.GetValues("Strict-Transport-Security").Single());
    }
}
