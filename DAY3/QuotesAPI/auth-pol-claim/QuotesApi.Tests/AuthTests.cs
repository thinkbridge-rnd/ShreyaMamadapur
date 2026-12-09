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
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using QuotesApi;

public sealed class AuthTests : IDisposable
{
    private const string Email = "tester@example.com";

    // Generated per run: no password is stored in the repository.
    private readonly string _password = Convert.ToBase64String(RandomNumberGenerator.GetBytes(18));

    private readonly string _dbPath =
        Path.Combine(Path.GetTempPath(), $"quotes-test-{Guid.NewGuid():N}.db");

    private static readonly object QuotePayload = new { author = "Shreya", text = "Start small." };

    [Fact]
    public async Task LoginWithValidCredentialsReturns15MinuteHs256Token()
    {
        using var factory = CreateFactory();
        await SeedUserAsync(factory);
        var client = factory.CreateClient();

        var response = await client.PostAsJsonAsync(
            "/api/auth/login", new { email = " Tester@Example.com ", password = _password });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<LoginDto>();
        Assert.Equal(900, body!.ExpiresIn);
        Assert.False(string.IsNullOrWhiteSpace(body.RefreshToken));

        var token = new JsonWebToken(body.AccessToken);
        Assert.Equal("HS256", token.Alg);
        Assert.Equal("quotes-api", token.Issuer);
        Assert.Equal(["quotes-api"], token.Audiences);
        Assert.Equal(Email, token.GetClaim("email").Value);
        Assert.Equal(TimeSpan.FromMinutes(15), token.ValidTo - token.IssuedAt);
    }

    [Fact]
    public async Task LoginWithWrongPasswordOrUnknownEmailReturns401()
    {
        using var factory = CreateFactory();
        await SeedUserAsync(factory);
        var client = factory.CreateClient();

        var wrongPassword = await client.PostAsJsonAsync(
            "/api/auth/login", new { email = Email, password = _password + "x" });
        var unknownEmail = await client.PostAsJsonAsync(
            "/api/auth/login", new { email = "nobody@example.com", password = _password });

        Assert.Equal(HttpStatusCode.Unauthorized, wrongPassword.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, unknownEmail.StatusCode);
    }

    [Fact]
    public async Task QuoteWritesRequireTokenAndReadsArePublic()
    {
        using var factory = CreateFactory();
        var client = factory.CreateClient();

        var post = await client.PostAsJsonAsync("/api/quotes", QuotePayload);
        var delete = await client.DeleteAsync("/api/quotes/1");
        var list = await client.GetAsync("/api/quotes");
        var get = await client.GetAsync("/api/quotes/1");

        Assert.Equal(HttpStatusCode.Unauthorized, post.StatusCode);
        Assert.Equal("Bearer", post.Headers.WwwAuthenticate.Single().Scheme);
        Assert.Equal(HttpStatusCode.Unauthorized, delete.StatusCode);
        Assert.Equal(HttpStatusCode.OK, list.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, get.StatusCode); // public, just no quote 1
    }

    [Fact]
    public async Task LoginTokenAllowsQuotePostAndDelete()
    {
        using var factory = CreateFactory();
        await SeedUserAsync(factory);
        var client = factory.CreateClient();
        var login = await (await client.PostAsJsonAsync(
                "/api/auth/login", new { email = Email, password = _password }))
            .Content.ReadFromJsonAsync<LoginDto>();
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", login!.AccessToken);

        var post = await client.PostAsJsonAsync("/api/quotes", QuotePayload);
        var delete = await client.DeleteAsync(post.Headers.Location);

        Assert.Equal(HttpStatusCode.OK, post.StatusCode);
        Assert.Equal($"/api/quotes/{(await post.Content.ReadFromJsonAsync<QuoteDto>())!.Id}",
            post.Headers.Location?.OriginalString);
        Assert.Equal(HttpStatusCode.NoContent, delete.StatusCode);
    }

    [Fact]
    public async Task ExpiredTokenIsRejectedBecauseItExpired()
    {
        using var factory = CreateFactory();
        // Same key, issuer and audience as a real token, but issued 16 minutes ago.
        var issuedEarlier = new TokenService(
            factory.Services.GetRequiredService<IOptions<JwtOptions>>(),
            new FakeClock(DateTimeOffset.UtcNow.AddMinutes(-16)));
        string expired = issuedEarlier.CreateTokens(new User(Email, "unused")).AccessToken;
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", expired);

        var response = await client.PostAsJsonAsync("/api/quotes", QuotePayload);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        string challenge = response.Headers.WwwAuthenticate.Single().ToString();
        Assert.Contains("error=\"invalid_token\"", challenge);
        Assert.Contains("expired", challenge);
    }

    [Fact]
    public async Task QuotePostWithInternalTokenWithoutWriteScopeReturns403()
    {
        using var factory = CreateFactory();
        // Valid internal token (passes the internal-user policy) with no "scope" claim.
        var client = factory.CreateClientWithInternalToken(userId: 1, scope: null);

        var post = await client.PostAsJsonAsync("/api/quotes", QuotePayload);

        Assert.Equal(HttpStatusCode.Forbidden, post.StatusCode);
        var quotes = await client.GetFromJsonAsync<List<QuoteDto>>("/api/quotes");
        Assert.Empty(quotes!);
    }

    [Fact]
    public async Task UserCannotDeleteQuoteCreatedByAnotherUser()
    {
        const string otherEmail = "other@example.com";
        using var factory = CreateFactory();
        await SeedUserAsync(factory);
        await SeedUserAsync(factory, otherEmail);
        var userA = await LoginClientAsync(factory, Email);
        var userB = await LoginClientAsync(factory, otherEmail);

        var post = await userA.PostAsJsonAsync("/api/quotes", QuotePayload);
        Assert.Equal(HttpStatusCode.OK, post.StatusCode);
        var created = await post.Content.ReadFromJsonAsync<QuoteDto>();

        var delete = await userB.DeleteAsync($"/api/quotes/{created!.Id}");

        Assert.Equal(HttpStatusCode.Forbidden, delete.StatusCode);
        var stillThere = await userB.GetAsync($"/api/quotes/{created.Id}");
        Assert.Equal(HttpStatusCode.OK, stillThere.StatusCode);
    }

    private WebApplicationFactory<Program> CreateFactory() =>
        new WebApplicationFactory<Program>()
            .WithWebHostBuilder(builder => builder.UseTestAuthSettings().ConfigureTestServices(services =>
            {
                services.RemoveAll<DbContextOptions<QuotesDbContext>>();
                services.RemoveAll<IDbContextOptionsConfiguration<QuotesDbContext>>();
                services.AddDbContext<QuotesDbContext>(options =>
                    options.UseSqlite($"Data Source={_dbPath}"));
            }));

    private async Task SeedUserAsync(WebApplicationFactory<Program> factory, string email = Email)
    {
        using var scope = factory.Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<IUserRepository>().AddAsync(
            new User(email, BCrypt.Net.BCrypt.HashPassword(_password, workFactor: 4)),
            CancellationToken.None);
    }

    // Logs in through the real endpoint, so the token's "sub" is the seeded user's ID.
    private async Task<HttpClient> LoginClientAsync(WebApplicationFactory<Program> factory, string email)
    {
        var client = factory.CreateClient();
        var response = await client.PostAsJsonAsync(
            "/api/auth/login", new { email, password = _password });
        response.EnsureSuccessStatusCode();
        var login = await response.Content.ReadFromJsonAsync<LoginDto>();
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", login!.AccessToken);
        return client;
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        foreach (var file in new[] { _dbPath, $"{_dbPath}-wal", $"{_dbPath}-shm" })
        {
            File.Delete(file);
        }
    }

    private sealed class FakeClock(DateTimeOffset utcNow) : IClock
    {
        public DateTimeOffset UtcNow { get; } = utcNow;
    }

    private sealed record QuoteDto(int Id, string Author, string Text);

    private sealed record LoginDto(
        [property: JsonPropertyName("access_token")] string AccessToken,
        [property: JsonPropertyName("refresh_token")] string RefreshToken,
        [property: JsonPropertyName("expires_in")] int ExpiresIn);
}
