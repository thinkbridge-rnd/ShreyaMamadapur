using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using QuotesApi;

public sealed class RefreshTokenTests : IDisposable
{
    private const string Email = "tester@example.com";

    // Generated per run: no password is stored in the repository.
    private readonly string _password = Convert.ToBase64String(RandomNumberGenerator.GetBytes(18));

    private readonly string _dbPath =
        Path.Combine(Path.GetTempPath(), $"quotes-test-{Guid.NewGuid():N}.db");

    private readonly MutableClock _clock = new(DateTimeOffset.UtcNow);
    private readonly LogCollector _logs = new();

    [Fact]
    public async Task RefreshRotatesTokenAndStoresOnlyHashes()
    {
        using var factory = CreateFactory();
        var client = factory.CreateClient();
        var login = await LoginAsync(factory, client);

        var response = await RefreshAsync(client, login.RefreshToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var rotated = (await response.Content.ReadFromJsonAsync<TokenDto>())!;
        Assert.NotEqual(login.RefreshToken, rotated.RefreshToken);
        Assert.Equal(900, rotated.ExpiresIn);

        // The new access token works on a protected endpoint.
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", rotated.AccessToken);
        var post = await client.PostAsJsonAsync(
            "/api/quotes", new { author = "Shreya", text = "Start small." });
        Assert.Equal(HttpStatusCode.OK, post.StatusCode);

        var rows = await GetTokensAsync(factory);
        Assert.Equal(2, rows.Count);
        var (a, b) = (rows[0], rows[1]);
        Assert.Equal(RefreshTokenService.Hash(login.RefreshToken), a.TokenHash);
        Assert.Equal(RefreshTokenService.Hash(rotated.RefreshToken), b.TokenHash);
        Assert.Equal(RefreshToken.Rotated, a.RevokedReason);
        Assert.Equal(b.TokenHash, a.ReplacedByTokenHash);
        Assert.Equal(a.FamilyId, b.FamilyId);
        Assert.Null(b.RevokedAt);
        Assert.Equal(TimeSpan.FromDays(7), b.ExpiresAt - b.CreatedAt);

        // No raw token value is stored anywhere.
        string[] stored = [.. rows.SelectMany(row => new[] { row.TokenHash, row.ReplacedByTokenHash ?? "" })];
        Assert.DoesNotContain(login.RefreshToken, stored);
        Assert.DoesNotContain(rotated.RefreshToken, stored);

        // B can be rotated in turn.
        Assert.Equal(HttpStatusCode.OK, (await RefreshAsync(client, rotated.RefreshToken)).StatusCode);
    }

    [Fact]
    public async Task ExpiredRefreshTokenIsRejected()
    {
        using var factory = CreateFactory();
        var client = factory.CreateClient();
        var login = await LoginAsync(factory, client);

        _clock.UtcNow = _clock.UtcNow.AddDays(7).AddSeconds(1);
        var response = await RefreshAsync(client, login.RefreshToken);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Null(Assert.Single(await GetTokensAsync(factory)).RevokedAt);
    }

    [Fact]
    public async Task UnknownRefreshTokenIsRejected()
    {
        using var factory = CreateFactory();
        var client = factory.CreateClient();

        var response = await RefreshAsync(client,
            Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task LogoutRevokesTheSuppliedToken()
    {
        using var factory = CreateFactory();
        var client = factory.CreateClient();
        var login = await LoginAsync(factory, client);

        var logout = await client.PostAsJsonAsync(
            "/api/auth/logout", new { refresh_token = login.RefreshToken });
        var refresh = await RefreshAsync(client, login.RefreshToken);

        Assert.Equal(HttpStatusCode.NoContent, logout.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, refresh.StatusCode);
        Assert.Equal(RefreshToken.LoggedOut, Assert.Single(await GetTokensAsync(factory)).RevokedReason);
        Assert.Empty(_logs.Entries); // logging out is not a reuse event
    }

    [Fact]
    public async Task ReusingTokenARevokesItsReplacementB()
    {
        using var factory = CreateFactory();
        var client = factory.CreateClient();
        var login = await LoginAsync(factory, client);
        string a = login.RefreshToken;
        string b = (await (await RefreshAsync(client, a)).Content.ReadFromJsonAsync<TokenDto>())!.RefreshToken;

        var reuseA = await RefreshAsync(client, a);
        var useB = await RefreshAsync(client, b);

        Assert.Equal(HttpStatusCode.Unauthorized, reuseA.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, useB.StatusCode);
        var rows = await GetTokensAsync(factory);
        Assert.Equal(2, rows.Count);
        Assert.Equal(RefreshToken.ReuseDetected, rows[1].RevokedReason);

        // One security event, with ids but no token values.
        var entry = Assert.Single(_logs.Entries);
        Assert.Equal(LogLevel.Warning, entry.Level);
        Assert.Equal(RefreshTokenService.ReuseDetectedEvent.Id, entry.EventId.Id);
        Assert.Contains(rows[0].FamilyId.ToString(), entry.Message);
        Assert.DoesNotContain(a, entry.Message);
        Assert.DoesNotContain(b, entry.Message);
        Assert.DoesNotContain(rows[0].TokenHash, entry.Message);
    }

    [Fact]
    public async Task ConcurrentRefreshesWithSameTokenSucceedOnlyOnce()
    {
        using var factory = CreateFactory();
        var client = factory.CreateClient();
        var login = await LoginAsync(factory, client);

        var responses = await Task.WhenAll(Enumerable.Range(0, 10)
            .Select(_ => RefreshAsync(client, login.RefreshToken)));

        var statuses = responses.Select(response => response.StatusCode).ToList();
        Assert.Equal(1, statuses.Count(status => status == HttpStatusCode.OK));
        Assert.Equal(9, statuses.Count(status => status == HttpStatusCode.Unauthorized));

        // Only one replacement was created, and the losing requests counted as reuse,
        // so the winner's new token was revoked with the rest of the chain.
        var rows = await GetTokensAsync(factory);
        Assert.Equal(2, rows.Count);
        Assert.Equal(rows[1].TokenHash, rows[0].ReplacedByTokenHash);
        Assert.Equal(RefreshToken.ReuseDetected, rows[1].RevokedReason);
        string winner = (await responses.Single(response => response.IsSuccessStatusCode)
            .Content.ReadFromJsonAsync<TokenDto>())!.RefreshToken;
        Assert.Equal(HttpStatusCode.Unauthorized, (await RefreshAsync(client, winner)).StatusCode);
    }

    private WebApplicationFactory<Program> CreateFactory() =>
        new WebApplicationFactory<Program>()
            .WithWebHostBuilder(builder => builder.UseRandomJwtKey().ConfigureTestServices(services =>
            {
                services.RemoveAll<DbContextOptions<QuotesDbContext>>();
                services.RemoveAll<IDbContextOptionsConfiguration<QuotesDbContext>>();
                services.AddDbContext<QuotesDbContext>(options =>
                    options.UseSqlite($"Data Source={_dbPath}"));

                services.RemoveAll<IClock>();
                services.AddSingleton<IClock>(_clock);
                services.AddSingleton<ILoggerProvider>(_logs);
            }));

    private async Task<TokenDto> LoginAsync(WebApplicationFactory<Program> factory, HttpClient client)
    {
        using (var scope = factory.Services.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<IUserRepository>().AddAsync(
                new User(Email, BCrypt.Net.BCrypt.HashPassword(_password, workFactor: 4)),
                CancellationToken.None);
        }

        var response = await client.PostAsJsonAsync(
            "/api/auth/login", new { email = Email, password = _password });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<TokenDto>())!;
    }

    private static Task<HttpResponseMessage> RefreshAsync(HttpClient client, string refreshToken) =>
        client.PostAsJsonAsync("/api/auth/refresh", new { refresh_token = refreshToken });

    private static async Task<List<RefreshToken>> GetTokensAsync(WebApplicationFactory<Program> factory)
    {
        using var scope = factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<QuotesDbContext>()
            .RefreshTokens.AsNoTracking().OrderBy(token => token.Id).ToListAsync();
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        foreach (var file in new[] { _dbPath, $"{_dbPath}-wal", $"{_dbPath}-shm" })
        {
            File.Delete(file);
        }
    }

    private sealed class MutableClock(DateTimeOffset utcNow) : IClock
    {
        public DateTimeOffset UtcNow { get; set; } = utcNow;
    }

    // Keeps the refresh-token security events written during a test.
    private sealed class LogCollector : ILoggerProvider
    {
        public ConcurrentQueue<(LogLevel Level, EventId EventId, string Message)> Entries { get; } = new();

        public ILogger CreateLogger(string categoryName) =>
            categoryName == typeof(RefreshTokenService).FullName ? new Logger(this) : NullLogger;

        public void Dispose()
        {
        }

        private static readonly ILogger NullLogger =
            Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance;

        private sealed class Logger(LogCollector owner) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

            public bool IsEnabled(LogLevel logLevel) => true;

            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state,
                Exception? exception, Func<TState, Exception?, string> formatter) =>
                owner.Entries.Enqueue((logLevel, eventId, formatter(state, exception)));
        }
    }

    private sealed record TokenDto(
        [property: JsonPropertyName("access_token")] string AccessToken,
        [property: JsonPropertyName("refresh_token")] string RefreshToken,
        [property: JsonPropertyName("expires_in")] int ExpiresIn);
}
