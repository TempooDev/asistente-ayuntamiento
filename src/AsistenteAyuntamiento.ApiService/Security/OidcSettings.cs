using Microsoft.IdentityModel.JsonWebTokens;

namespace AsistenteAyuntamiento.ApiService.Security;

/// <summary>
/// Identity provider settings. Any OpenID Connect provider works (Auth0, Keycloak, Entra ID...): the API only
/// validates the bearer token against the provider's discovery document and reads two claims, the tenant and the roles.
/// Each key falls back to its Auth0 equivalent so a deployment configured for Auth0 keeps working unchanged.
/// </summary>
public static class OidcSettings
{
    public const string AuthorityKey = "Oidc:Authority";
    public const string AudienceKey = "Oidc:Audience";
    public const string TenantClaimKey = "Oidc:TenantClaim";
    public const string RolesClaimKey = "Oidc:RolesClaim";
    public const string OrganizationsClaimKey = "Oidc:OrganizationsClaim";
    public const string ScopeKey = "Oidc:Scope";
    public const string RequireHttpsMetadataKey = "Oidc:RequireHttpsMetadata";

    /// <summary>Claim that carries the tenant when none is configured (the Auth0 Organization id).</summary>
    public const string DefaultTenantClaim = "org_id";

    /// <summary>Issuer URL. Without <c>Oidc:Authority</c>, the Auth0 tenant domain (<c>Auth0:Domain</c>).</summary>
    public static string? Authority(IConfiguration configuration)
    {
        var authority = configuration[AuthorityKey];
        if (!string.IsNullOrWhiteSpace(authority))
        {
            return authority.Trim();
        }

        var domain = configuration["Auth0:Domain"];
        return string.IsNullOrWhiteSpace(domain) ? null : $"https://{domain.Trim()}/";
    }

    public static string? Audience(IConfiguration configuration) =>
        FirstNonBlank(configuration[AudienceKey], configuration["Auth0:Audience"]);

    /// <summary>Claim that binds a request to a tenant (a municipality or public body).</summary>
    public static string TenantClaim(IConfiguration configuration) =>
        FirstNonBlank(configuration[TenantClaimKey]) ?? DefaultTenantClaim;

    /// <summary>
    /// Claim with the roles. Without <c>Oidc:RolesClaim</c>, Auth0's <c>{CustomClaimsNamespace}/roles</c>. It must be a
    /// top-level claim: a provider that nests roles (Keycloak's <c>realm_access.roles</c>) needs a mapper that flattens them.
    /// </summary>
    public static string RolesClaim(IConfiguration configuration) =>
        FirstNonBlank(configuration[RolesClaimKey]) ?? $"{configuration["Auth0:CustomClaimsNamespace"]}/roles";

    /// <summary>
    /// Claim that lists every organization the user belongs to, for a provider that signs a user in without one
    /// (Auth0). Without <c>Oidc:OrganizationsClaim</c>, Auth0's <c>{CustomClaimsNamespace}/orgs</c>; null when neither is set.
    /// </summary>
    public static string? OrganizationsClaim(IConfiguration configuration)
    {
        var claim = FirstNonBlank(configuration[OrganizationsClaimKey]);
        if (claim is not null)
        {
            return claim;
        }

        var ns = FirstNonBlank(configuration["Auth0:CustomClaimsNamespace"]);
        return ns is null ? null : $"{ns}/orgs";
    }

    /// <summary>
    /// Scopes the SPA asks for. Without <c>Oidc:Scope</c>, <c>openid profile email</c>, plus <c>offline_access</c> for an
    /// Auth0-configured deployment: Auth0 only issues refresh tokens with it, while Keycloak would turn it into an
    /// offline session that never expires.
    /// </summary>
    public static string Scope(IConfiguration configuration)
    {
        var scope = FirstNonBlank(configuration[ScopeKey]);
        if (scope is not null)
        {
            return scope;
        }

        var usesAuth0 = FirstNonBlank(configuration[AuthorityKey]) is null && FirstNonBlank(configuration["Auth0:Domain"]) is not null;
        return usesAuth0 ? "openid profile email offline_access" : "openid profile email";
    }

    /// <summary>
    /// Role claim type as it appears on the validated identity. The bearer handler maps well-known short claim names to
    /// long URIs (<c>roles</c> becomes <c>.../identity/claims/role</c>), so a plain <c>roles</c> claim has to be looked up
    /// by the mapped name; a namespaced claim (Auth0) is not mapped and stays as configured.
    /// </summary>
    public static string RoleClaimType(IConfiguration configuration)
    {
        var claim = RolesClaim(configuration);
        return JsonWebTokenHandler.DefaultInboundClaimTypeMap.TryGetValue(claim, out var mapped) ? mapped : claim;
    }

    /// <summary>
    /// Whether the discovery document must be fetched over HTTPS (default). Only a local or in-cluster provider
    /// over plain HTTP (a Keycloak in the compose) should turn it off.
    /// </summary>
    public static bool RequireHttpsMetadata(IConfiguration configuration) =>
        !bool.TryParse(configuration[RequireHttpsMetadataKey], out var value) || value;

    private static string? FirstNonBlank(params string?[] values) =>
        values.FirstOrDefault(v => !string.IsNullOrWhiteSpace(v))?.Trim();
}
