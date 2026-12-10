using AsistenteAyuntamiento.ApiService.Security;
using Microsoft.Extensions.Configuration;

namespace AsistenteAyuntamiento.ApiService.Tests.Security;

/// <summary>The identity provider is configured as generic OIDC, and as Auth0 when no OIDC key is set.</summary>
public class OidcSettingsTests
{
    private static IConfiguration Config(params (string Key, string? Value)[] values) =>
        new ConfigurationBuilder().AddInMemoryCollection(values.ToDictionary(v => v.Key, v => v.Value)).Build();

    [Fact]
    public void Falls_back_to_the_Auth0_settings()
    {
        var config = Config(("Auth0:Domain", "tenant.eu.auth0.com"), ("Auth0:Audience", "https://api"), ("Auth0:CustomClaimsNamespace", "https://ns"));

        Assert.Equal("https://tenant.eu.auth0.com/", OidcSettings.Authority(config));
        Assert.Equal("https://api", OidcSettings.Audience(config));
        Assert.Equal("org_id", OidcSettings.TenantClaim(config));
        Assert.Equal("https://ns/roles", OidcSettings.RolesClaim(config));
    }

    [Fact]
    public void The_OIDC_settings_win_over_the_Auth0_ones()
    {
        var config = Config(
            ("Auth0:Domain", "tenant.eu.auth0.com"),
            ("Auth0:Audience", "https://api"),
            ("Oidc:Authority", " https://id.example.org/realms/asistente "),
            ("Oidc:Audience", "asistente-api"),
            ("Oidc:TenantClaim", "organization_id"),
            ("Oidc:RolesClaim", "roles"));

        Assert.Equal("https://id.example.org/realms/asistente", OidcSettings.Authority(config));
        Assert.Equal("asistente-api", OidcSettings.Audience(config));
        Assert.Equal("organization_id", OidcSettings.TenantClaim(config));
        Assert.Equal("roles", OidcSettings.RolesClaim(config));
    }

    [Fact]
    public void Blank_values_count_as_missing()
    {
        var config = Config(("Oidc:Authority", " "), ("Oidc:Audience", ""), ("Oidc:TenantClaim", " "));

        Assert.Null(OidcSettings.Authority(config));
        Assert.Null(OidcSettings.Audience(config));
        Assert.Equal("org_id", OidcSettings.TenantClaim(config));
    }

    [Theory]
    [InlineData(null, true)]
    [InlineData("", true)]
    [InlineData("nonsense", true)]
    [InlineData("true", true)]
    [InlineData("false", false)]
    public void Https_metadata_is_required_unless_explicitly_disabled(string? value, bool expected)
    {
        var config = Config(("Oidc:RequireHttpsMetadata", value));

        Assert.Equal(expected, OidcSettings.RequireHttpsMetadata(config));
    }

    [Fact]
    public void A_short_roles_claim_is_looked_up_by_the_name_the_bearer_handler_maps_it_to()
    {
        Assert.Equal(System.Security.Claims.ClaimTypes.Role, OidcSettings.RoleClaimType(Config(("Oidc:RolesClaim", "roles"))));
        Assert.Equal("https://ns/roles", OidcSettings.RoleClaimType(Config(("Auth0:CustomClaimsNamespace", "https://ns"))));
    }
}
