namespace AsistenteAyuntamiento.Gateway;

/// <summary>
/// Response headers that harden the browser side of the UI. A Content-Security-Policy is not set here: the UI loads
/// Auth0 and Faro and needs a policy tested against the real build.
/// </summary>
public static class SecurityHeaders
{
    private const string StrictTransportSecurity = "max-age=31536000";

    /// <summary>Call after the forwarded-headers middleware so <c>Request.IsHttps</c> reflects the public scheme.</summary>
    public static WebApplication UseSecurityHeaders(this WebApplication app)
    {
        app.Use((context, next) =>
        {
            context.Response.OnStarting(() =>
            {
                var headers = context.Response.Headers;
                headers["X-Content-Type-Options"] = "nosniff";
                headers["X-Frame-Options"] = "DENY";
                headers["Referrer-Policy"] = "strict-origin-when-cross-origin";
                headers["Permissions-Policy"] = "camera=(), microphone=(), geolocation=()";
                if (context.Request.IsHttps)
                {
                    headers["Strict-Transport-Security"] = StrictTransportSecurity;
                }
                return Task.CompletedTask;
            });
            return next(context);
        });
        return app;
    }
}
