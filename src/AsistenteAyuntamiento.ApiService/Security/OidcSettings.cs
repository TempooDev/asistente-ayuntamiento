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

    private static string? FirstNonBlank(params string?[] values) =>
        values.FirstOrDefault(v => !string.IsNullOrWhiteSpace(v))?.Trim();
}
