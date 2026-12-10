using System.Net.Http.Json;
using System.Text.Json;
using AsistenteAyuntamiento.ApiService.Tests.Infrastructure;

namespace AsistenteAyuntamiento.ApiService.Tests.Security;

public sealed class OidcConfigEndpointTests : IClassFixture<ApiFactory>
{
    private readonly ApiFactory _factory;

    public OidcConfigEndpointTests(ApiFactory factory) => _factory = factory;

    [Fact]
    public async Task Returns_what_an_oidc_client_needs_without_authentication_and_without_secrets()
    {
        var response = await _factory.CreateClient().GetAsync("/api/config/oidc");

        response.EnsureSuccessStatusCode();
        var json = await response.Content.ReadFromJsonAsync<JsonElement>();
        // The test factory is configured the Auth0 way, so every value comes from the Auth0 fallbacks.
        Assert.Equal("https://test.local/", json.GetProperty("authority").GetString());
        Assert.Equal("https://api.test", json.GetProperty("audience").GetString());
        Assert.Equal("org_id", json.GetProperty("tenantClaim").GetString());
        Assert.Equal($"{ApiFactory.ClaimsNamespace}/roles", json.GetProperty("rolesClaim").GetString());
        Assert.Equal($"{ApiFactory.ClaimsNamespace}/orgs", json.GetProperty("organizationsClaim").GetString());
        Assert.Equal("openid profile email offline_access", json.GetProperty("scope").GetString());
        Assert.False(json.TryGetProperty("clientSecret", out _));
    }
}
