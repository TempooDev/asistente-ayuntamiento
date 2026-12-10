using AsistenteAyuntamiento.ApiService.Security;

namespace AsistenteAyuntamiento.ApiService.Features.Config;

public static class ConfigEndpoints
{
    public static void MapConfigEndpoints(this IEndpointRouteBuilder app)
    {
        // Kept for the SPA built on the Auth0 SDK.
        app.MapGet("/api/config/auth0", (IConfiguration config) =>
        {
            return Results.Ok(new
            {
                Domain = config["Auth0:Domain"] ?? "",
                ClientId = config["Auth0:ClientId"] ?? "",
                Audience = config["Auth0:Audience"] ?? ""
            });
        });

        // Provider-neutral settings for an OpenID Connect client: the issuer, the public client, the audience and
        // the claims that carry the tenant and the roles. No secret is returned.
        app.MapGet("/api/config/oidc", (IConfiguration config) =>
        {
            return Results.Ok(new
            {
                Authority = OidcSettings.Authority(config) ?? "",
                ClientId = config["Oidc:ClientId"] ?? config["Auth0:ClientId"] ?? "",
                Audience = OidcSettings.Audience(config) ?? "",
                TenantClaim = OidcSettings.TenantClaim(config),
                RolesClaim = OidcSettings.RolesClaim(config),
                OrganizationsClaim = OidcSettings.OrganizationsClaim(config) ?? "",
                Scope = OidcSettings.Scope(config)
            });
        });
    }
}
