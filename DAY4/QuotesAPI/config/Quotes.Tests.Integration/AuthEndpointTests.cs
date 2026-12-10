using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.JsonWebTokens;
using Quotes.Tests.Integration.Infrastructure;
using static Quotes.Tests.Integration.Infrastructure.ResponseAssertions;

namespace Quotes.Tests.Integration;

// POST /api/auth/login and POST /api/auth/refresh (both anonymous).
public sealed class AuthEndpointTests : IDisposable
{
    private const string Email = "tester@example.com";
    private const string Password = "correct horse battery staple";

    private const int ConfiguredLifetimeSeconds = 420;

    private readonly QuotesApiFactory _factory = new(ConfiguredLifetimeSeconds);
    private readonly HttpClient _client;

    public AuthEndpointTests() => _client = _factory.CreateClient();

    [Fact]
    public async Task Login_ValidCredentials_Returns200WithTokensStampedByFakeClock()
    {
        // Arrange
        var user = await _factory.SeedUserAsync(Email, Password);

        // Act: email is matched trimmed and case-insensitively.
        var response = await _client.PostAsJsonAsync(
            "/api/auth/login", new { email = "  Tester@Example.COM ", password = Password });

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var tokens = (await response.Content.ReadFromJsonAsync<TokenDto>())!;
        Assert.Equal(ConfiguredLifetimeSeconds, tokens.ExpiresIn);

        var jwt = new JsonWebToken(tokens.AccessToken);
        Assert.Equal(user.Id.ToString(), jwt.Subject);
        Assert.Equal("quotes.write", jwt.GetClaim("scope").Value);
        Assert.Equal(_factory.Clock.UtcNow.UtcDateTime, jwt.IssuedAt);
        Assert.Equal(_factory.Clock.UtcNow.AddSeconds(ConfiguredLifetimeSeconds).UtcDateTime, jwt.ValidTo);

        var stored = await _factory.QueryAsync(db => db.RefreshTokens.SingleAsync());
        Assert.Equal(TokenService.HashRefreshToken(tokens.RefreshToken), stored.TokenHash);
        Assert.Equal(_factory.Clock.UtcNow.AddDays(14), stored.ExpiresAt);
    }

    [Fact]
    public async Task Login_MissingEmailAndPassword_Returns400ValidationProblem()
    {
        // Act
        var response = await _client.PostAsJsonAsync("/api/auth/login", new { email = " " });

        // Assert
        var problem = await AssertValidationProblemAsync(response, "email", "password");
        Assert.Equal(["Email is required."], problem.Errors["email"]);
        Assert.Equal(["Password is required."], problem.Errors["password"]);
    }

    [Fact]
    public async Task Login_WrongPassword_Returns401ProblemAndIssuesNoToken()
    {
        // Arrange
        await _factory.SeedUserAsync(Email, Password);

        // Act
        var response = await _client.PostAsJsonAsync(
            "/api/auth/login", new { email = Email, password = Password + "!" });

        // Assert
        await AssertProblemAsync(response, HttpStatusCode.Unauthorized, "Invalid email or password");
        Assert.Equal(0, await _factory.QueryAsync(db => db.RefreshTokens.CountAsync()));
    }

    [Fact]
    public async Task Refresh_UnusedToken_Returns200AndRotatesWithinFamily()
    {
        // Arrange
        await _factory.SeedUserAsync(Email, Password);
        var login = await LoginAsync();

        // Act
        var response = await RefreshAsync(login.RefreshToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var rotated = (await response.Content.ReadFromJsonAsync<TokenDto>())!;
        Assert.NotEqual(login.RefreshToken, rotated.RefreshToken);

        var tokens = await _factory.QueryAsync(db => db.RefreshTokens.OrderBy(t => t.Id).ToListAsync());
        Assert.Equal(2, tokens.Count);
        Assert.Equal(tokens[0].FamilyId, tokens[1].FamilyId);
        Assert.Equal(_factory.Clock.UtcNow, tokens[0].UsedAt);
        Assert.Null(tokens[1].UsedAt);
    }

    [Fact]
    public async Task Refresh_MissingToken_Returns400ValidationProblem()
    {
        // Act
        var response = await _client.PostAsJsonAsync("/api/auth/refresh", new { refresh_token = "" });

        // Assert
        var problem = await AssertValidationProblemAsync(response, "refresh_token");
        Assert.Equal(["Refresh token is required."], problem.Errors["refresh_token"]);
    }

    [Fact]
    public async Task Refresh_ReplayedToken_Returns401AndRevokesWholeFamily()
    {
        // Arrange: A is redeemed once, which issues B.
        await _factory.SeedUserAsync(Email, Password);
        var tokenA = await LoginAsync();
        var tokenB = (await (await RefreshAsync(tokenA.RefreshToken)).Content.ReadFromJsonAsync<TokenDto>())!;

        // Act: replay A, then try B.
        var replay = await RefreshAsync(tokenA.RefreshToken);
        var afterRevoke = await RefreshAsync(tokenB.RefreshToken);

        // Assert
        await AssertProblemAsync(replay, HttpStatusCode.Unauthorized, "Invalid refresh token");
        await AssertProblemAsync(afterRevoke, HttpStatusCode.Unauthorized, "Invalid refresh token");
        var revokedAt = await _factory.QueryAsync(db => db.RefreshTokens.Select(t => t.RevokedAt).ToListAsync());
        Assert.Equal(2, revokedAt.Count);
        Assert.All(revokedAt, at => Assert.Equal(_factory.Clock.UtcNow, at));
    }

    [Fact]
    public async Task Refresh_FakeClockMovedToExpiry_Returns401WithoutRevoking()
    {
        // Arrange: the refresh token lives 14 days. Move the app's clock to that instant.
        await _factory.SeedUserAsync(Email, Password);
        var login = await LoginAsync();
        _factory.Clock.Advance(JwtOptions.RefreshTokenLifetime);

        // Act
        var response = await RefreshAsync(login.RefreshToken);

        // Assert: expired is not reuse, so the token is left unused and unrevoked.
        await AssertProblemAsync(response, HttpStatusCode.Unauthorized, "Invalid refresh token");
        var stored = await _factory.QueryAsync(db => db.RefreshTokens.SingleAsync());
        Assert.Null(stored.UsedAt);
        Assert.Null(stored.RevokedAt);
    }

    private async Task<TokenDto> LoginAsync()
    {
        var response = await _client.PostAsJsonAsync("/api/auth/login", new { email = Email, password = Password });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<TokenDto>())!;
    }

    private Task<HttpResponseMessage> RefreshAsync(string refreshToken) =>
        _client.PostAsJsonAsync("/api/auth/refresh", new { refresh_token = refreshToken });

    public void Dispose() => _factory.Dispose();
}
