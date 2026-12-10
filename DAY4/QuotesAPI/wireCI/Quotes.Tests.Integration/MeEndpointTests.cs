using Quotes.Tests.Integration.Infrastructure;
using static Quotes.Tests.Integration.Infrastructure.ResponseAssertions;

namespace Quotes.Tests.Integration;

// GET /api/me: requires an Entra ID token with the access_as_user scope.
public sealed class MeEndpointTests : IDisposable
{
    private readonly QuotesApiFactory _factory = new();

    [Fact]
    public async Task GetMe_EntraTokenWithAccessAsUserScope_Returns200WithClaims()
    {
        // Arrange
        var client = _factory.CreateClient(_factory.CreateEntraAccessToken());

        // Act
        var response = await client.GetAsync("/api/me");

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var me = await response.Content.ReadFromJsonAsync<MeDto>();
        Assert.Equal(new MeDto(
            "entra-id", "Test User", "test.user@example.com",
            "44444444-4444-4444-4444-444444444444", QuotesApiFactory.EntraTenantId, "access_as_user"), me);
    }

    [Fact]
    public async Task GetMe_NoToken_Returns401Challenge()
    {
        // Act
        var response = await _factory.CreateClient().GetAsync("/api/me");

        // Assert
        AssertBearerChallenge(response);
    }

    [Fact]
    public async Task GetMe_EntraTokenWithoutScope_Returns403()
    {
        // Arrange
        var client = _factory.CreateClient(_factory.CreateEntraAccessToken(scope: "User.Read"));

        // Act
        var response = await client.GetAsync("/api/me");

        // Assert
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task GetMe_InternalAccessToken_Returns403()
    {
        // Arrange: valid for quote writes, but not an Entra token.
        var client = _factory.CreateClient(_factory.CreateInternalAccessToken(userId: 1));

        // Act
        var response = await client.GetAsync("/api/me");

        // Assert
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    public void Dispose() => _factory.Dispose();
}
