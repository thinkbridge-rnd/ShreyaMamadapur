using Microsoft.EntityFrameworkCore;
using Quotes.Tests.Integration.Infrastructure;
using Quotes.Tests.SqlServer.Infrastructure;
using static Quotes.Tests.Integration.Infrastructure.ResponseAssertions;

namespace Quotes.Tests.SqlServer;

// Real API requests through the full pipeline, with SQL Server as the database.
[Collection(SqlServerCollection.Name)]
public sealed class SqlServerApiTests(SqlServerContainerFixture sqlServer) : IDisposable
{
    private const string Email = "tester@example.com";
    private const string Password = "correct horse battery staple";

    private readonly SqlServerQuotesApiFactory _factory = new(sqlServer);

    [Fact]
    public async Task CreateQuote_ThenReadIt_RoundTripsThroughSqlServer()
    {
        // Arrange
        var user = await _factory.SeedUserAsync(Email, Password);
        var login = await _factory.LoginAsync(Email, Password);
        var client = _factory.CreateClient(login.AccessToken);

        // Act: write, then read back by ID and through the paged list. Non-ASCII text
        // checks that the nvarchar columns keep Unicode.
        var created = await client.PostAsJsonAsync(
            "/api/quotes", new { author = "  Thiruvalluvar ", text = "கற்க கசடற — learn well. " });
        var quote = (await created.Content.ReadFromJsonAsync<QuoteDto>())!;
        var byId = await client.GetFromJsonAsync<QuoteDto>($"/api/quotes/{quote.Id}");
        var list = await client.GetFromJsonAsync<List<QuoteDto>>("/api/quotes");

        // Assert
        Assert.Equal(HttpStatusCode.OK, created.StatusCode);
        var expected = new QuoteDto(quote.Id, "Thiruvalluvar", "கற்க கசடற — learn well.");
        Assert.Equal(expected, quote);
        Assert.Equal(expected, byId);
        Assert.Equal(expected, Assert.Single(list!));

        var saved = await _factory.QueryAsync(db => db.Quotes.AsNoTracking().SingleAsync());
        Assert.Equal(user.Id, saved.OwnerId);
    }

    [Fact]
    public async Task AddCollectionItem_SubSecondTimeWithOffset_RoundTripsExactlyThroughDatetimeoffset()
    {
        // Arrange: a clock at +05:30 with a 7-digit fraction of a second. SQL Server's
        // datetimeoffset(7) must keep the offset and every tick.
        var clock = new FakeClock(FakeClock.StartingAtCurrentSecond().UtcNow.ToOffset(TimeSpan.FromHours(5.5)));
        using var factory = new SqlServerQuotesApiFactory(sqlServer, clock);
        var user = await factory.SeedUserAsync(Email, Password);
        var quote = await factory.SeedQuoteAsync("Shreya", "Start small.");
        var collection = await factory.SeedCollectionAsync("Favorites", user.Id);
        // Log in before moving the clock: the JWT handler checks "nbf" against real time.
        var client = factory.CreateClient((await factory.LoginAsync(Email, Password)).AccessToken);
        clock.Advance(TimeSpan.FromTicks(1_234_567));
        DateTimeOffset expected = clock.UtcNow;

        // Act
        var response = await client.PostAsJsonAsync(
            $"/api/collections/{collection.Id}/items", new { quoteId = quote.Id });

        // Assert: the response and a fresh read from SQL Server both carry the same instant,
        // offset and ticks. DateTimeOffset equality ignores the offset, so check it too.
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var fromApi = Assert.Single((await response.Content.ReadFromJsonAsync<CollectionDto>())!.Items).AddedAt;
        var saved = await factory.QueryAsync(db => db.Collections.AsNoTracking().SingleAsync());
        var fromDb = Assert.Single(saved.Items).AddedAt;

        Assert.Equal(1_234_567, expected.Ticks % TimeSpan.TicksPerSecond);
        foreach (var actual in new[] { fromApi, fromDb })
        {
            Assert.Equal(expected.UtcTicks, actual.UtcTicks);
            Assert.Equal(TimeSpan.FromHours(5.5), actual.Offset);
        }
    }

    [Fact]
    public async Task Refresh_RotateThenReplayOldToken_RevokesWholeFamilyInSqlServer()
    {
        // Arrange
        var user = await _factory.SeedUserAsync(Email, Password);
        var tokenA = (await _factory.LoginAsync(Email, Password)).RefreshToken;
        var client = _factory.CreateClient();

        // Act: A -> B (rotation, in a transaction), then replay A, then try B.
        var rotate = await RefreshAsync(client, tokenA);
        var tokenB = (await rotate.Content.ReadFromJsonAsync<TokenDto>())!.RefreshToken;
        var replayA = await RefreshAsync(client, tokenA);
        var useB = await RefreshAsync(client, tokenB);

        // Assert: HTTP results.
        Assert.Equal(HttpStatusCode.OK, rotate.StatusCode);
        Assert.NotEqual(tokenA, tokenB);
        await AssertProblemAsync(replayA, HttpStatusCode.Unauthorized, "Invalid refresh token");
        await AssertProblemAsync(useB, HttpStatusCode.Unauthorized, "Invalid refresh token");

        // Assert: rows as SQL Server stored them. Both tokens share one family, A was
        // consumed at the fake-clock time, and the replay revoked both.
        var tokens = await _factory.QueryAsync(db => db.RefreshTokens.AsNoTracking().OrderBy(t => t.Id).ToListAsync());
        Assert.Equal(2, tokens.Count);
        var (storedA, storedB) = (tokens[0], tokens[1]);
        Assert.Equal(TokenService.HashRefreshToken(tokenA), storedA.TokenHash);
        Assert.Equal(TokenService.HashRefreshToken(tokenB), storedB.TokenHash);
        Assert.All(tokens, t => Assert.Equal(user.Id, t.UserId));
        Assert.Equal(storedA.FamilyId, storedB.FamilyId);
        Assert.Equal(_factory.Clock.UtcNow, storedA.UsedAt);
        Assert.Null(storedB.UsedAt);
        Assert.All(tokens, t => Assert.Equal(_factory.Clock.UtcNow, t.RevokedAt));
        Assert.Equal(_factory.Clock.UtcNow.Add(JwtOptions.RefreshTokenLifetime), storedB.ExpiresAt);
    }

    [Fact]
    public async Task Refresh_SameTokenTwiceConcurrently_OnlyOneRotationSucceedsAndFamilyIsRevoked()
    {
        // Arrange
        await _factory.SeedUserAsync(Email, Password);
        var tokenA = (await _factory.LoginAsync(Email, Password)).RefreshToken;
        var client = _factory.CreateClient();

        // Act: two requests redeem A at once. SQL Server's row lock on the conditional
        // UPDATE (UsedAt IS NULL) lets only one claim it; the other sees reuse.
        var responses = await Task.WhenAll(RefreshAsync(client, tokenA), RefreshAsync(client, tokenA));

        // Assert
        var winner = Assert.Single(responses, r => r.StatusCode == HttpStatusCode.OK);
        var loser = Assert.Single(responses, r => r.StatusCode != HttpStatusCode.OK);
        await AssertProblemAsync(loser, HttpStatusCode.Unauthorized, "Invalid refresh token");

        // The losing request revoked the family, including the winner's replacement.
        var tokenB = (await winner.Content.ReadFromJsonAsync<TokenDto>())!.RefreshToken;
        await AssertProblemAsync(await RefreshAsync(client, tokenB), HttpStatusCode.Unauthorized, "Invalid refresh token");

        var tokens = await _factory.QueryAsync(db => db.RefreshTokens.AsNoTracking().ToListAsync());
        Assert.Equal(2, tokens.Count);
        Assert.Single(tokens, t => t.UsedAt is not null);
        Assert.All(tokens, t => Assert.NotNull(t.RevokedAt));
    }

    private static Task<HttpResponseMessage> RefreshAsync(HttpClient client, string refreshToken) =>
        client.PostAsJsonAsync("/api/auth/refresh", new { refresh_token = refreshToken });

    public void Dispose() => _factory.Dispose();
}
