namespace AsistenteAyuntamiento.ApiService.Security;

/// <summary>
/// Fails fast at startup when a setting the API cannot run safely without is missing.
/// </summary>
public static class RequiredConfiguration
{
    /// <summary>Settings with no alternative, in every environment.</summary>
    private static readonly string[] AlwaysRequired = [];

    private static readonly string[] ProductionRequired =
    [
        "Blob:Endpoint",
        "Blob:AccessKeyId",
        "Blob:SecretAccessKey",
        InternalApiKeyInterceptor.ConfigurationKey,
    ];

    public static IReadOnlyList<string> FindMissing(IConfiguration configuration, IHostEnvironment environment)
    {
        var missing = new List<string>();

        // The identity provider can be configured as OIDC or, as before, as Auth0: either name satisfies the check.
        if (OidcSettings.Authority(configuration) is null)
        {
            missing.Add($"{OidcSettings.AuthorityKey} (or Auth0:Domain)");
        }
        if (OidcSettings.Audience(configuration) is null)
        {
            missing.Add($"{OidcSettings.AudienceKey} (or Auth0:Audience)");
        }

        var keys = AlwaysRequired.AsEnumerable();
        if (environment.IsProduction())
        {
            // Without a roles claim nobody can ever be an administrator.
            if (string.IsNullOrWhiteSpace(configuration[OidcSettings.RolesClaimKey])
                && string.IsNullOrWhiteSpace(configuration["Auth0:CustomClaimsNamespace"]))
            {
                missing.Add($"{OidcSettings.RolesClaimKey} (or Auth0:CustomClaimsNamespace)");
            }
            keys = keys.Concat(ProductionRequired);
        }

        missing.AddRange(keys.Where(key => string.IsNullOrWhiteSpace(configuration[key])));
        return missing;
    }

    public static void Validate(IConfiguration configuration, IHostEnvironment environment)
    {
        var missing = FindMissing(configuration, environment);
        if (missing.Count > 0)
        {
            throw new InvalidOperationException(
                $"Missing required configuration for environment '{environment.EnvironmentName}': {string.Join(", ", missing)}");
        }
    }
}
