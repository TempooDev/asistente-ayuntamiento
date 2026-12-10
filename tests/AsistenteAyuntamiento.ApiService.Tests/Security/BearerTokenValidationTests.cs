using System.Net;
using System.Security.Cryptography;
using AsistenteAyuntamiento.Infrastructure.Data;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;

namespace AsistenteAyuntamiento.ApiService.Tests.Security;

/// <summary>
/// Runs the real JwtBearer pipeline (no test auth handler) against tokens signed with a local key and shaped like the
/// ones each identity provider emits, so a change in how claims are mapped shows up here and not in production.
/// </summary>
public sealed class BearerTokenValidationTests : IDisposable
{
    private const string Issuer = "https://idp.test/realms/asistente";
    private const string Audience = "asistente-api";

    private readonly RSA _rsa = RSA.Create(2048);

    public void Dispose() => _rsa.Dispose();

    [Fact]
    public async Task Keycloak_style_token_with_a_flat_roles_claim_authorizes_by_role()
    {
        using var factory = CreateFactory(("Oidc:RolesClaim", "roles"));
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new("Bearer", Token(
            ("sub", "kc-user"), ("org_id", "org_demo"), ("roles", new[] { "offline_access", "admin-organizacion" })));

        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/users/me")).StatusCode);
        Assert.NotEqual(HttpStatusCode.Forbidden, (await client.GetAsync("/api/settings/ai")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/evaluation/runs")).StatusCode);
    }

    [Fact]
    public async Task Auth0_style_token_with_a_namespaced_roles_claim_authorizes_by_role()
    {
        using var factory = CreateFactory(("Auth0:CustomClaimsNamespace", "https://test.asistente"));
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new("Bearer", Token(
            ("sub", "auth0|user"), ("org_id", "org_demo"), ("https://test.asistente/roles", new[] { "admin-plataforma" })));

        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/users/me")).StatusCode);
        Assert.NotEqual(HttpStatusCode.Forbidden, (await client.GetAsync("/api/evaluation/runs")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/settings/ai")).StatusCode);
    }

    [Fact]
    public async Task Token_for_another_audience_is_rejected()
    {
        using var factory = CreateFactory(("Oidc:RolesClaim", "roles"));
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new("Bearer", TokenFor(
            "someone-else", ("sub", "kc-user"), ("org_id", "org_demo"), ("roles", new[] { "admin-organizacion" })));

        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/users/me")).StatusCode);
    }

    private WebApplicationFactory<Program> CreateFactory(params (string Key, string Value)[] settings) =>
        new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Testing");
            builder.UseSetting("Oidc:Authority", Issuer);
            builder.UseSetting("Oidc:Audience", Audience);
            builder.UseSetting("Internal:GrpcApiKey", "test-internal-key");
            builder.UseSetting("Database:MigrateOnStartup", "false");
            builder.UseSetting("ConnectionStrings:asistente-ayuntamiento-db", "Host=localhost;Database=unused;Username=unused;Password=unused");
            builder.UseSetting("ConnectionStrings:qdrant", "Endpoint=http://localhost:6334;Key=unused");
            builder.UseSetting("ConnectionStrings:messaging", "amqp://guest:guest@localhost:5672");
            builder.UseSetting("Blob:Endpoint", "http://localhost:9000");
            builder.UseSetting("Blob:AccessKeyId", "test");
            builder.UseSetting("Blob:SecretAccessKey", "test");
            foreach (var (key, value) in settings)
            {
                builder.UseSetting(key, value);
            }

            builder.ConfigureServices(services =>
            {
                var database = $"bearer-tests-{Guid.NewGuid()}";
                foreach (var descriptor in services
                    .Where(d => d.ServiceType == typeof(AppDbContext)
                             || (d.ServiceType.IsGenericType && d.ServiceType.GenericTypeArguments.Contains(typeof(AppDbContext))))
                    .ToList())
                {
                    services.Remove(descriptor);
                }

                services.AddDbContext<AppDbContext>(options => options.UseInMemoryDatabase(database));

                foreach (var descriptor in services
                    .Where(d => d.ImplementationType is { Name: "RabbitMqNotificationConsumer" or "ChatPersistenceWorker" })
                    .ToList())
                {
                    services.Remove(descriptor);
                }

                // The signing key comes from this test, so the provider's discovery document is never fetched.
                services.PostConfigure<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme, options =>
                {
                    var configuration = new OpenIdConnectConfiguration { Issuer = Issuer };
                    configuration.SigningKeys.Add(new RsaSecurityKey(_rsa) { KeyId = "test-key" });
                    options.Configuration = configuration;
                    options.ConfigurationManager = new StaticConfigurationManager<OpenIdConnectConfiguration>(configuration);
                });
            });
        });

    private string Token(params (string Name, object Value)[] claims) => TokenFor(Audience, claims);

    private string TokenFor(string audience, params (string Name, object Value)[] claims) =>
        new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = Issuer,
            Audience = audience,
            Expires = DateTime.UtcNow.AddMinutes(5),
            Claims = claims.ToDictionary(c => c.Name, c => c.Value),
            SigningCredentials = new SigningCredentials(new RsaSecurityKey(_rsa) { KeyId = "test-key" }, SecurityAlgorithms.RsaSha256)
        });
}
