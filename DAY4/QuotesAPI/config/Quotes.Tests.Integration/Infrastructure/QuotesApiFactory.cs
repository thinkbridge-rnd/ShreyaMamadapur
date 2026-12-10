using System.Net.Http.Headers;
using System.Security.Cryptography;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Hosting;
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

namespace Quotes.Tests.Integration.Infrastructure;

// Hosts the real API in memory. Only two services are swapped:
//   - QuotesDbContext uses an in-memory SQLite database on one open connection.
//   - IClock is a FakeClock the test controls.
// Endpoints, middleware, authentication handlers, authorization policies,
// repositories and services are the app's own. Startup still runs the real EF
// migrations (Program.cs calls MigrateAsync) against the in-memory database.
//
// Create one factory per test and dispose it at the end of the test: each factory
// owns its own connection, so each test gets a new, empty database.
public sealed class QuotesApiFactory : WebApplicationFactory<Program>
{
    public const string WriteScope = "quotes.write";
    public const string EntraTenantId = "11111111-1111-1111-1111-111111111111";
    public const string EntraClientId = "22222222-2222-2222-2222-222222222222";
    public const string EntraIssuer = $"https://login.microsoftonline.com/{EntraTenantId}/v2.0";

    // An in-memory SQLite database lives only while a connection to it is open.
    // This one stays open for the factory's lifetime and is closed in Dispose.
    private readonly SqliteConnection _connection = new("Data Source=:memory:");

    // A fresh random key per factory: no signing key is stored in the repository.
    private readonly string _signingKey = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));

    private readonly int? _accessTokenLifetimeSeconds;

    public QuotesApiFactory(int? accessTokenLifetimeSeconds = null)
    {
        _accessTokenLifetimeSeconds = accessTokenLifetimeSeconds;
        _connection.Open();
    }

    public SqliteConnection Connection => _connection;

    public FakeClock Clock { get; } = FakeClock.StartingAtCurrentSecond();

    // Stands in for the Entra tenant's signing key; see ConfigureWebHost.
    public RsaSecurityKey EntraSigningKey { get; } = new(RSA.Create(2048)) { KeyId = "test-entra-key" };

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        // Not Development, so the developer's user secrets are never loaded.
        builder.UseEnvironment("Testing");

        // Test values for the settings the app validates at startup. Jwt:Issuer and
        // Jwt:Audience come from the API's appsettings.json as in production.
        builder.UseSetting("Jwt:SigningKey", _signingKey);
        if (_accessTokenLifetimeSeconds is int seconds)
        {
            builder.UseSetting("Jwt:AccessTokenLifetime", TimeSpan.FromSeconds(seconds).ToString("c"));
        }
        builder.UseSetting("EntraId:TenantId", EntraTenantId);
        builder.UseSetting("EntraId:ClientId", EntraClientId);

        builder.ConfigureTestServices(services =>
        {
            // Remove the app's "Data Source=quotes.db" registration and point EF Core
            // at the open in-memory connection. Every DbContext, in every request
            // scope, uses this same connection and so sees the same data.
            services.RemoveAll<DbContextOptions<QuotesDbContext>>();
            services.RemoveAll<IDbContextOptionsConfiguration<QuotesDbContext>>();
            services.AddDbContext<QuotesDbContext>(options => options.UseSqlite(_connection));

            services.RemoveAll<IClock>();
            services.AddSingleton<IClock>(Clock);

            // The Entra handler normally downloads the tenant's OpenID Connect metadata.
            // Give it a fixed configuration with the test signing key instead. Token
            // validation (signature, issuer, audience, lifetime) is unchanged.
            services.PostConfigure<JwtBearerOptions>(AuthSchemes.Entra, options =>
            {
                var configuration = new OpenIdConnectConfiguration { Issuer = EntraIssuer };
                configuration.SigningKeys.Add(EntraSigningKey);
                options.Configuration = configuration;
                options.ConfigurationManager =
                    new StaticConfigurationManager<OpenIdConnectConfiguration>(configuration);
            });
        });
    }

    public HttpClient CreateClient(string accessToken)
    {
        var client = CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        return client;
    }

    // An internal access token signed with the app's own JWT settings, like one from
    // POST /api/auth/login, but for any user ID and with or without the write scope.
    public string CreateInternalAccessToken(int userId, string? scope = WriteScope) =>
        CreateInternalAccessToken(userId.ToString(), scope);

    // Any "sub" value, including ones the app never issues (such as "abc"). The token
    // is still correctly signed, so it passes authentication and the internal-user policy.
    public string CreateInternalAccessToken(string subject, string? scope = WriteScope)
    {
        JwtOptions jwt = Services.GetRequiredService<IOptions<JwtOptions>>().Value;
        DateTime now = Clock.UtcNow.UtcDateTime;
        var claims = new Dictionary<string, object>
        {
            [JwtRegisteredClaimNames.Sub] = subject,
            [JwtRegisteredClaimNames.Email] = $"user{subject}@example.com",
            [JwtRegisteredClaimNames.Jti] = Guid.NewGuid().ToString("N")
        };
        if (scope is not null)
        {
            claims["scope"] = scope;
        }

        return new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = jwt.Issuer,
            Audience = jwt.Audience,
            IssuedAt = now,
            NotBefore = now,
            Expires = now.Add(JwtOptions.DefaultAccessTokenLifetime),
            Claims = claims,
            SigningCredentials = new SigningCredentials(
                new SymmetricSecurityKey(jwt.GetKeyBytes()), SecurityAlgorithms.HmacSha256)
        });
    }

    // Shaped like a Microsoft Entra ID v2.0 access token for this API.
    public string CreateEntraAccessToken(string scope = EntraIdOptions.AccessAsUserScope)
    {
        DateTime now = Clock.UtcNow.UtcDateTime;
        return new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = EntraIssuer,
            Audience = EntraClientId,
            IssuedAt = now,
            NotBefore = now,
            Expires = now.AddHours(1),
            Claims = new Dictionary<string, object>
            {
                ["scp"] = scope,
                ["name"] = "Test User",
                ["preferred_username"] = "test.user@example.com",
                ["oid"] = "44444444-4444-4444-4444-444444444444",
                ["tid"] = EntraTenantId,
                ["ver"] = "2.0"
            },
            SigningCredentials = new SigningCredentials(EntraSigningKey, SecurityAlgorithms.RsaSha256)
        });
    }

    // Runs work against the test database in its own DI scope (its own DbContext),
    // then saves. Use it to seed exactly the rows a test needs.
    public async Task<T> SeedAsync<T>(Func<QuotesDbContext, T> add)
    {
        await using var scope = Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<QuotesDbContext>();
        T entity = add(db);
        await db.SaveChangesAsync();
        return entity;
    }

    public Task<User> SeedUserAsync(string email, string password) =>
        SeedAsync(db => db.Users.Add(
            new User(email, BCrypt.Net.BCrypt.HashPassword(password, workFactor: 4))).Entity);

    public Task<Quote> SeedQuoteAsync(string author, string text, int? ownerId = null) =>
        SeedAsync(db => db.Quotes.Add(new Quote { Author = author, Text = text, OwnerId = ownerId }).Entity);

    public Task<Collection> SeedCollectionAsync(string name, int ownerId, params int[] quoteIds) =>
        SeedAsync(db =>
        {
            var collection = new Collection(name, ownerId.ToString());
            foreach (int quoteId in quoteIds)
            {
                collection.AddItem(quoteId, Clock.UtcNow);
            }

            return db.Collections.Add(collection).Entity;
        });

    // Reads through a new DI scope, so the result comes from the database and not
    // from an entity some other DbContext is still tracking.
    public async Task<T> QueryAsync<T>(Func<QuotesDbContext, Task<T>> query)
    {
        await using var scope = Services.CreateAsyncScope();
        return await query(scope.ServiceProvider.GetRequiredService<QuotesDbContext>());
    }

    protected override void Dispose(bool disposing)
    {
        // The base class stops the host first; closing the connection afterwards
        // deletes the in-memory database.
        base.Dispose(disposing);
        if (disposing)
        {
            _connection.Dispose();
        }
    }
}
