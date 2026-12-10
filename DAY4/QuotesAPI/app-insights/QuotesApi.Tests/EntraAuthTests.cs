using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;
using QuotesApi;

// Exercises the Entra ID handler without a real tenant: the handler's OpenID Connect
// metadata is replaced with a fixed configuration holding a test RSA signing key.
// Everything else (issuer, audience, lifetime, signature checks) runs as in production.
public sealed class EntraAuthTests : IDisposable
{
    private const string EntraIssuer = $"https://login.microsoftonline.com/{TestAuth.EntraTenantId}/v2.0";

    private readonly RsaSecurityKey _entraKey = new(RSA.Create(2048)) { KeyId = "test-entra-key" };

    private readonly string _dbPath =
        Path.Combine(Path.GetTempPath(), $"quotes-test-{Guid.NewGuid():N}.db");

    [Fact]
    public async Task MeWithoutTokenReturns401()
    {
        using var factory = CreateFactory();
        var client = factory.CreateClient();

        var response = await client.GetAsync("/api/me");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal("Bearer", response.Headers.WwwAuthenticate.Single().Scheme);
    }

    [Fact]
    public async Task MeWithEntraTokenAndAccessAsUserScopeReturns200()
    {
        using var factory = CreateFactory();
        var client = ClientWithToken(factory, CreateEntraToken());

        var response = await client.GetAsync("/api/me");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var me = await response.Content.ReadFromJsonAsync<MeDto>();
        Assert.Equal("entra-id", me!.AuthenticatedBy);
        Assert.Equal("Test User", me.Name);
        Assert.Equal(TestAuth.EntraTenantId, me.TenantId);
        Assert.Equal("access_as_user", me.Scopes);
    }

    [Fact]
    public async Task MeWithEntraTokenWithoutTheScopeReturns403()
    {
        using var factory = CreateFactory();
        var client = ClientWithToken(factory, CreateEntraToken(scope: "User.Read"));

        var response = await client.GetAsync("/api/me");

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task EntraTokenForAnotherAudienceIsRejected()
    {
        using var factory = CreateFactory();
        var client = ClientWithToken(factory,
            CreateEntraToken(audience: "33333333-3333-3333-3333-333333333333"));

        var response = await client.GetAsync("/api/me");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Contains("invalid_token", response.Headers.WwwAuthenticate.Single().ToString());
    }

    [Fact]
    public async Task TokenWithEntraIssuerButWrongSignatureIsRejected()
    {
        using var factory = CreateFactory();
        var otherKey = new RsaSecurityKey(RSA.Create(2048)) { KeyId = "test-entra-key" };
        var client = ClientWithToken(factory, CreateEntraToken(signingKey: otherKey));

        var response = await client.GetAsync("/api/me");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task ExpiredEntraTokenIsRejected()
    {
        using var factory = CreateFactory();
        var client = ClientWithToken(factory,
            CreateEntraToken(issuedAt: DateTime.UtcNow.AddHours(-2)));

        var response = await client.GetAsync("/api/me");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Contains("expired", response.Headers.WwwAuthenticate.Single().ToString());
    }

    [Fact]
    public async Task EntraTokenCannotCreateOrDeleteQuotes()
    {
        using var factory = CreateFactory();
        var client = ClientWithToken(factory, CreateEntraToken());

        var post = await client.PostAsJsonAsync("/api/quotes", new { author = "Shreya", text = "Start small." });
        var delete = await client.DeleteAsync("/api/quotes/1");

        Assert.Equal(HttpStatusCode.Forbidden, post.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, delete.StatusCode);
    }

    [Fact]
    public async Task EntraTokenCannotChangeCollections()
    {
        using var factory = CreateFactory();
        var client = ClientWithToken(factory, CreateEntraToken());

        var create = await client.PostAsJsonAsync("/api/collections", new { name = "Favorites" });
        var add = await client.PostAsJsonAsync("/api/collections/1/items", new { quoteId = 1 });
        var remove = await client.DeleteAsync("/api/collections/1/items/1");

        Assert.Equal(HttpStatusCode.Forbidden, create.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, add.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, remove.StatusCode);
    }

    [Fact]
    public async Task InternalTokenStillCreatesQuotesButCannotUseMe()
    {
        using var factory = CreateFactory();
        var client = factory.CreateAuthorizedClient();

        var post = await client.PostAsJsonAsync("/api/quotes", new { author = "Shreya", text = "Start small." });
        var me = await client.GetAsync("/api/me");

        Assert.Equal(HttpStatusCode.OK, post.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, me.StatusCode);
    }

    private WebApplicationFactory<Program> CreateFactory() =>
        new WebApplicationFactory<Program>()
            .WithWebHostBuilder(builder => builder.UseTestAuthSettings().ConfigureTestServices(services =>
            {
                services.RemoveAll<DbContextOptions<QuotesDbContext>>();
                services.RemoveAll<IDbContextOptionsConfiguration<QuotesDbContext>>();
                services.AddDbContext<QuotesDbContext>(options =>
                    options.UseSqlite($"Data Source={_dbPath}"));

                // Replace the tenant's downloaded metadata with a fixed test configuration.
                services.PostConfigure<JwtBearerOptions>(AuthSchemes.Entra, options =>
                {
                    var configuration = new OpenIdConnectConfiguration { Issuer = EntraIssuer };
                    configuration.SigningKeys.Add(_entraKey);
                    options.Configuration = configuration;
                    options.ConfigurationManager =
                        new StaticConfigurationManager<OpenIdConnectConfiguration>(configuration);
                });
            }));

    private static HttpClient ClientWithToken(WebApplicationFactory<Program> factory, string token)
    {
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }

    // Shaped like an Entra ID v2.0 access token for this API.
    private string CreateEntraToken(
        string scope = "access_as_user",
        string audience = TestAuth.EntraClientId,
        DateTime? issuedAt = null,
        SecurityKey? signingKey = null)
    {
        DateTime issued = issuedAt ?? DateTime.UtcNow;
        return new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = EntraIssuer,
            Audience = audience,
            IssuedAt = issued,
            NotBefore = issued,
            Expires = issued.AddHours(1),
            Claims = new Dictionary<string, object>
            {
                ["scp"] = scope,
                ["name"] = "Test User",
                ["preferred_username"] = "test.user@example.com",
                ["oid"] = "44444444-4444-4444-4444-444444444444",
                ["tid"] = TestAuth.EntraTenantId,
                ["ver"] = "2.0"
            },
            SigningCredentials = new SigningCredentials(
                signingKey ?? _entraKey, SecurityAlgorithms.RsaSha256)
        });
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        foreach (var file in new[] { _dbPath, $"{_dbPath}-wal", $"{_dbPath}-shm" })
        {
            File.Delete(file);
        }
    }

    private sealed record MeDto(
        string AuthenticatedBy, string? Name, string? PreferredUsername,
        string? ObjectId, string? TenantId, string? Scopes);
}
