using System.Security.Claims;
using System.Threading.RateLimiting;

namespace AsistenteAyuntamiento.ApiService.Security;

/// <summary>
/// Per-user request limit for <c>POST /api/v1/query</c>: every call runs the whole RAG pipeline and spends model tokens,
/// so an integration that loops (or a stolen token) must not be able to drain the budget of a tenant.
/// </summary>
public static class QueryRateLimiting
{
    public const string PolicyName = "query";
    public const string PermitsConfigKey = "RateLimit:Query:PermitsPerMinute";
    public const int DefaultPermitsPerMinute = 30;

    public static IServiceCollection AddQueryRateLimiting(this IServiceCollection services)
    {
        services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            options.AddPolicy(PolicyName, context =>
            {
                // Read per request so the limit follows the final configuration (and the tests can change it).
                var permits = context.RequestServices.GetRequiredService<IConfiguration>()
                    .GetValue(PermitsConfigKey, DefaultPermitsPerMinute);
                if (permits <= 0)
                {
                    return RateLimitPartition.GetNoLimiter("query");
                }

                var key = context.User.FindFirst(ClaimTypes.NameIdentifier)?.Value
                    ?? context.Connection.RemoteIpAddress?.ToString()
                    ?? "anonymous";
                return RateLimitPartition.GetFixedWindowLimiter(key, _ => new FixedWindowRateLimiterOptions
                {
                    PermitLimit = permits,
                    Window = TimeSpan.FromMinutes(1),
                    QueueLimit = 0,
                });
            });
        });
        return services;
    }
}
