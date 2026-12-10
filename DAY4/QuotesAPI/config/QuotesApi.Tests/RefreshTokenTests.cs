using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using QuotesApi;

// Login → refresh → replay → revoked replacement, against the real endpoints and a
// temporary SQLite file. The app's IClock is a test clock the tests can move forward.
public sealed class RefreshTokenTests : IDisposable
{
    private const string Email = "tester@example.com";

    private readonly string _password = Convert.ToBase64String(RandomNumberGenerator.GetBytes(18));

    private readonly string _dbPath =
        Path.Combine(Path.GetTempPath(), $"quotes-test-{Guid.NewGuid():N}.db");

    private readonly TestClock _clock = new(DateTimeOffset.UtcNow);

    private readonly LogCapture _logs = new();

    [Fact]
    public async Task LoginStoresOnlyTheHashOfTheFirstRefreshToken()
    {
        using var factory = CreateFactory();
        int userId = await SeedUserAsync(factory);
        var client = factory.CreateClient();

        var login = await LoginAsync(client);

        var stored = Assert.Single(await ReadTokensAsync(factory));
        Assert.Equal(TokenService.HashRefreshToken(login.RefreshToken), stored.TokenHash);
        Assert.NotEqual(login.RefreshToken, stored.TokenHash);
        Assert.Equal(64, stored.TokenHash.Length);
        Assert.Equal(userId, stored.UserId);
        Assert.NotEqual(Guid.Empty, stored.FamilyId);
        Assert.Equal(_clock.UtcNow.Add(JwtOptions.RefreshTokenLifetime), stored.ExpiresAt);
        Assert.Null(stored.UsedAt);
        Assert.Null(stored.RevokedAt);
    }

    [Fact]
    public async Task RefreshRotatesTokenInSameFamilyEvenWithExpiredAccessToken()
    {
        using var factory = CreateFactory();
        await SeedUserAsync(factory);
        var client = factory.CreateClient();
        var login = await LoginAsync(client);

        // An expired access token in the header must not block the refresh.
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer", factory.CreateExpiredAccessToken(new User(Email, "unused")));
        var response = await RefreshAsync(client, login.RefreshToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var rotated = (await response.Content.ReadFromJsonAsync<TokenDto>())!;
        Assert.NotEqual(login.RefreshToken, rotated.RefreshToken);
        Assert.Equal(900, rotated.ExpiresIn);

        var tokens = await ReadTokensAsync(factory);
        Assert.Equal(2, tokens.Count);
        var original = tokens.Single(t => t.TokenHash == TokenService.HashRefreshToken(login.RefreshToken));
        var replacement = tokens.Single(t => t.TokenHash == TokenService.HashRefreshToken(rotated.RefreshToken));
        Assert.Equal(original.FamilyId, replacement.FamilyId);
        Assert.Equal(_clock.UtcNow, original.UsedAt);
        Assert.Null(replacement.UsedAt);
        Assert.Null(replacement.RevokedAt);

        // The new access token works on a route that normally returns 200.
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", rotated.AccessToken);
        var post = await client.PostAsJsonAsync("/api/quotes", new { author = "Shreya", text = "Start small." });
        Assert.Equal(HttpStatusCode.OK, post.StatusCode);
    }

    [Fact]
    public async Task ReplayingUsedTokenRevokesFamilySoReplacementIsRejected()
    {
        using var factory = CreateFactory();
        await SeedUserAsync(factory);
        var client = factory.CreateClient();
        var login = await LoginAsync(client);
        var firstRefresh = await RefreshAsync(client, login.RefreshToken);
        Assert.Equal(HttpStatusCode.OK, firstRefresh.StatusCode);
        var rotated = (await firstRefresh.Content.ReadFromJsonAsync<TokenDto>())!;

        // An attacker (or a confused client) replays the original token.
        var replay = await RefreshAsync(client, login.RefreshToken);

        Assert.Equal(HttpStatusCode.Unauthorized, replay.StatusCode);
        // Read through a fresh DbContext: the revocation was saved before the 401.
        var tokens = await ReadTokensAsync(factory);
        Assert.Equal(2, tokens.Count);
        Assert.All(tokens, token => Assert.NotNull(token.RevokedAt));

        var replacementAfterRevocation = await RefreshAsync(client, rotated.RefreshToken);
        Assert.Equal(HttpStatusCode.Unauthorized, replacementAfterRevocation.StatusCode);

        // A fresh login starts a new family and still works.
        var relogin = await LoginAsync(client);
        Assert.Equal(HttpStatusCode.OK, (await RefreshAsync(client, relogin.RefreshToken)).StatusCode);

        AssertNoRawTokenWasLogged(login.RefreshToken, rotated.RefreshToken, relogin.RefreshToken);
    }

    [Fact]
    public async Task UnknownOrExpiredRefreshTokenReturns401()
    {
        using var factory = CreateFactory();
        await SeedUserAsync(factory);
        var client = factory.CreateClient();
        var login = await LoginAsync(client);

        var unknown = await RefreshAsync(client, TokenService.CreateRefreshToken());
        var missing = await client.PostAsJsonAsync("/api/auth/refresh", new { });

        _clock.Advance(JwtOptions.RefreshTokenLifetime);
        var expired = await RefreshAsync(client, login.RefreshToken);

        Assert.Equal(HttpStatusCode.Unauthorized, unknown.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, missing.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, expired.StatusCode);
        // Expiry is not reuse: the token stays unused and the family is not revoked.
        var stored = Assert.Single(await ReadTokensAsync(factory));
        Assert.Null(stored.UsedAt);
        Assert.Null(stored.RevokedAt);
    }

    [Fact]
    public async Task SimultaneousRefreshesWithOneTokenLeaveNoUsableReplacement()
    {
        using var factory = CreateFactory();
        await SeedUserAsync(factory);
        var login = await LoginAsync(factory.CreateClient());

        var responses = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ =>
            Task.Run(() => RefreshAsync(factory.CreateClient(), login.RefreshToken))));

        // Exactly one request claimed the token; every other one was treated as reuse.
        var winner = Assert.Single(responses, r => r.StatusCode == HttpStatusCode.OK);
        Assert.All(responses.Where(r => r != winner),
            r => Assert.Equal(HttpStatusCode.Unauthorized, r.StatusCode));

        // Reuse revoked the family, so even the winner's replacement is dead.
        var replacement = (await winner.Content.ReadFromJsonAsync<TokenDto>())!.RefreshToken;
        var afterRace = await RefreshAsync(factory.CreateClient(), replacement);
        Assert.Equal(HttpStatusCode.Unauthorized, afterRace.StatusCode);

        var tokens = await ReadTokensAsync(factory);
        Assert.Equal(2, tokens.Count); // the original and a single replacement
        Assert.All(tokens, token => Assert.NotNull(token.RevokedAt));
    }

    [Fact]
    public async Task RefreshForDeletedUserReturns401WithoutRotating()
    {
        // RefreshTokens has no foreign key to Users, so deleting a user (by hand, since
        // the API has no delete-user route) leaves their live refresh tokens behind.
        using var factory = CreateFactory();
        int userId = await SeedUserAsync(factory);
        var client = factory.CreateClient();
        var login = await LoginAsync(client);
        using (var scope = factory.Services.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<QuotesDbContext>()
                .Users.Where(u => u.Id == userId).ExecuteDeleteAsync();
        }

        var response = await RefreshAsync(client, login.RefreshToken);

        // No access token for a user who no longer exists, and nothing consumed or minted.
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        var stored = Assert.Single(await ReadTokensAsync(factory));
        Assert.Null(stored.UsedAt);
        Assert.Null(stored.RevokedAt);
    }

    private void AssertNoRawTokenWasLogged(params string[] rawTokens)
    {
        Assert.NotEmpty(_logs.Messages);
        foreach (string message in _logs.Messages)
        {
            foreach (string raw in rawTokens)
            {
                Assert.DoesNotContain(raw, message, StringComparison.Ordinal);
            }
        }
    }

    private async Task<TokenDto> LoginAsync(HttpClient client)
    {
        var response = await client.PostAsJsonAsync("/api/auth/login", new { email = Email, password = _password });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<TokenDto>())!;
    }

    private static Task<HttpResponseMessage> RefreshAsync(HttpClient client, string refreshToken) =>
        client.PostAsJsonAsync("/api/auth/refresh", new { refresh_token = refreshToken });

    private static async Task<List<RefreshToken>> ReadTokensAsync(WebApplicationFactory<Program> factory)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<QuotesDbContext>();
        return await db.RefreshTokens.AsNoTracking().OrderBy(t => t.Id).ToListAsync();
    }

    private async Task<int> SeedUserAsync(WebApplicationFactory<Program> factory)
    {
        using var scope = factory.Services.CreateScope();
        var user = new User(Email, BCrypt.Net.BCrypt.HashPassword(_password, workFactor: 4));
        await scope.ServiceProvider.GetRequiredService<IUserRepository>().AddAsync(user, CancellationToken.None);
        return user.Id;
    }

    private WebApplicationFactory<Program> CreateFactory() =>
        new WebApplicationFactory<Program>()
            .WithWebHostBuilder(builder => builder
                .UseTestAuthSettings()
                .ConfigureLogging(logging => logging.AddProvider(_logs))
                .ConfigureTestServices(services =>
                {
                    services.RemoveAll<IClock>();
                    services.AddSingleton<IClock>(_clock);

                    services.RemoveAll<DbContextOptions<QuotesDbContext>>();
                    services.RemoveAll<IDbContextOptionsConfiguration<QuotesDbContext>>();
                    services.AddDbContext<QuotesDbContext>(options =>
                        options.UseSqlite($"Data Source={_dbPath}"));
                }));

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        foreach (var file in new[] { _dbPath, $"{_dbPath}-wal", $"{_dbPath}-shm" })
        {
            File.Delete(file);
        }
    }

    // Starts at the real time, so access tokens it signs are valid for the JWT handler.
    private sealed class TestClock(DateTimeOffset start) : IClock
    {
        private long _ticks = start.UtcTicks;

        public DateTimeOffset UtcNow => new(Interlocked.Read(ref _ticks), TimeSpan.Zero);

        public void Advance(TimeSpan by) => Interlocked.Add(ref _ticks, by.Ticks);
    }

    // Records every formatted log message from the app, at every level.
    private sealed class LogCapture : ILoggerProvider
    {
        public ConcurrentQueue<string> Messages { get; } = new();

        public ILogger CreateLogger(string categoryName) => new Logger(this);

        public void Dispose()
        {
        }

        private sealed class Logger(LogCapture owner) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

            public bool IsEnabled(LogLevel logLevel) => true;

            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state,
                Exception? exception, Func<TState, Exception?, string> formatter) =>
                owner.Messages.Enqueue(formatter(state, exception) + exception);
        }
    }

    private sealed record TokenDto(
        [property: JsonPropertyName("access_token")] string AccessToken,
        [property: JsonPropertyName("refresh_token")] string RefreshToken,
        [property: JsonPropertyName("expires_in")] int ExpiresIn);
}
