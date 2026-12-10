using AsistenteAyuntamiento.ApiService.Security;
using AsistenteAyuntamiento.Application.Common.Interfaces;

namespace AsistenteAyuntamiento.ApiService.Features.Tenants;

/// <summary>
/// Resolves the current tenant from the claim named by <c>Oidc:TenantClaim</c> (default <c>org_id</c>, the Auth0 Organization ID).
/// Returns <c>null</c> when there is no organization, except in Development, where
/// <c>Tenancy:DevelopmentFallbackTenant</c> (default <c>"default"</c>) is used.
/// Background work must call <see cref="SetTenant"/> explicitly before touching tenant-scoped data.
/// </summary>
public class CurrentTenantService(
    IHttpContextAccessor httpContextAccessor,
    IHostEnvironment environment,
    IConfiguration configuration) : ICurrentTenantService
{
    public const string OrgIdClaim = OidcSettings.DefaultTenantClaim;

    private readonly AsyncLocal<string?> _tenantIdOverride = new();

    private readonly string? _developmentFallbackTenant = environment.IsDevelopment()
        ? configuration["Tenancy:DevelopmentFallbackTenant"] ?? "default"
        : null;

    private readonly string _tenantClaim = OidcSettings.TenantClaim(configuration);

    public string? TenantId =>
        _tenantIdOverride.Value
        ?? httpContextAccessor.HttpContext?.User.FindFirst(_tenantClaim)?.Value
        ?? _developmentFallbackTenant;

    public void SetTenant(string tenantId)
    {
        _tenantIdOverride.Value = tenantId;
    }
}
