using Microsoft.EntityFrameworkCore;
using Quotes.Tests.Integration.Infrastructure;
using static Quotes.Tests.Integration.Infrastructure.ResponseAssertions;

namespace Quotes.Tests.Integration;

// POST /api/collections, POST /api/collections/{id}/items and
// DELETE /api/collections/{id}/items/{quoteId}: internal token with quotes.write,
// and the item routes also require the caller to own the collection.
public sealed class CollectionEndpointTests : IDisposable
{
    private const int OwnerId = 7;

    private readonly QuotesApiFactory _factory = new();

    public static TheoryData<string, string> CollectionRoutes => new()
    {
        { "POST", "/api/collections" },
        { "POST", "/api/collections/1/items" },
        { "DELETE", "/api/collections/1/items/1" }
    };

    [Fact]
    public async Task CreateCollection_ValidName_Returns201WithOwnerFromToken()
    {
        // Arrange
        var client = OwnerClient();

        // Act: an ownerId in the body is ignored.
        var response = await client.PostAsJsonAsync(
            "/api/collections", new { name = "  Favorites ", ownerId = "someone-else" });

        // Assert
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var created = (await response.Content.ReadFromJsonAsync<CollectionDto>())!;
        Assert.Equal("Favorites", created.Name);
        Assert.Equal(OwnerId.ToString(), created.OwnerId);
        Assert.Empty(created.Items);
        Assert.Equal($"/api/collections/{created.Id}", response.Headers.Location?.OriginalString);
        Assert.True(await _factory.QueryAsync(db => db.Collections.AnyAsync(c => c.Id == created.Id)));
    }

    [Fact]
    public async Task CreateCollection_NameTooShort_Returns400ProblemDetails()
    {
        // Act
        var response = await OwnerClient().PostAsJsonAsync("/api/collections", new { name = "ab" });

        // Assert
        var problem = await AssertProblemAsync(response, HttpStatusCode.BadRequest, "Collection rule violated");
        Assert.Equal("Collection name must be between 3 and 80 characters.", problem.Detail);
        Assert.False(await _factory.QueryAsync(db => db.Collections.AnyAsync()));
    }

    [Theory]
    [MemberData(nameof(CollectionRoutes))]
    public async Task CollectionRoutes_NoToken_Return401(string method, string path)
    {
        // Arrange
        var request = new HttpRequestMessage(new HttpMethod(method), path);
        if (method == "POST")
        {
            request.Content = JsonContent.Create(new { name = "Favorites", quoteId = 1 });
        }

        // Act
        var response = await _factory.CreateClient().SendAsync(request);

        // Assert
        AssertBearerChallenge(response);
    }

    [Fact]
    public async Task CollectionRoutes_TokenWithoutWriteScope_Return403()
    {
        // Arrange: the caller owns the collection but the token lacks quotes.write.
        var quote = await _factory.SeedQuoteAsync("Shreya", "Start small.");
        var collection = await _factory.SeedCollectionAsync("Favorites", OwnerId, quote.Id);
        var client = _factory.CreateClient(_factory.CreateInternalAccessToken(OwnerId, scope: null));

        // Act
        var create = await client.PostAsJsonAsync("/api/collections", new { name = "Read only" });
        var add = await client.PostAsJsonAsync($"/api/collections/{collection.Id}/items", new { quoteId = quote.Id });
        var remove = await client.DeleteAsync($"/api/collections/{collection.Id}/items/{quote.Id}");

        // Assert
        Assert.Equal(HttpStatusCode.Forbidden, create.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, add.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, remove.StatusCode);
        Assert.Equal(1, await _factory.QueryAsync(db => db.Collections.CountAsync()));
    }

    [Fact]
    public async Task AddItem_OwnerAndExistingQuote_Returns200WithFakeClockTimestamp()
    {
        // Arrange
        var quote = await _factory.SeedQuoteAsync("Shreya", "Start small.");
        var collection = await _factory.SeedCollectionAsync("Favorites", OwnerId);
        // Sign the token first: the real JWT handler checks "nbf" against the real
        // time, so a token stamped 5 minutes ahead would not be valid yet.
        var client = OwnerClient();
        _factory.Clock.Advance(TimeSpan.FromMinutes(5));
        DateTimeOffset expectedAddedAt = _factory.Clock.UtcNow;

        // Act
        var response = await client.PostAsJsonAsync(
            $"/api/collections/{collection.Id}/items", new { quoteId = quote.Id });

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var updated = (await response.Content.ReadFromJsonAsync<CollectionDto>())!;
        Assert.Equal(new CollectionItemDto(quote.Id, expectedAddedAt), Assert.Single(updated.Items));

        var saved = await _factory.QueryAsync(db => db.Collections.SingleAsync(c => c.Id == collection.Id));
        Assert.Equal(expectedAddedAt, Assert.Single(saved.Items).AddedAt);
    }

    [Fact]
    public async Task AddItem_UnknownQuote_Returns404ProblemDetails()
    {
        // Arrange
        var collection = await _factory.SeedCollectionAsync("Favorites", OwnerId);

        // Act
        var response = await OwnerClient().PostAsJsonAsync(
            $"/api/collections/{collection.Id}/items", new { quoteId = 999 });

        // Assert
        var problem = await AssertProblemAsync(response, HttpStatusCode.NotFound, "Quote not found");
        Assert.Equal("Quote 999 does not exist.", problem.Detail);
    }

    [Fact]
    public async Task AddItem_QuoteAlreadyInCollection_Returns400ProblemDetails()
    {
        // Arrange
        var quote = await _factory.SeedQuoteAsync("Shreya", "Start small.");
        var collection = await _factory.SeedCollectionAsync("Favorites", OwnerId, quote.Id);

        // Act
        var response = await OwnerClient().PostAsJsonAsync(
            $"/api/collections/{collection.Id}/items", new { quoteId = quote.Id });

        // Assert
        var problem = await AssertProblemAsync(response, HttpStatusCode.BadRequest, "Collection rule violated");
        Assert.Equal($"Quote {quote.Id} is already in this collection.", problem.Detail);
    }

    [Fact]
    public async Task AddItem_UnknownCollection_Returns404()
    {
        // Arrange
        var quote = await _factory.SeedQuoteAsync("Shreya", "Start small.");

        // Act
        var response = await OwnerClient().PostAsJsonAsync("/api/collections/999/items", new { quoteId = quote.Id });

        // Assert
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task AddItem_AnotherUsersCollection_Returns403AndLeavesItEmpty()
    {
        // Arrange
        var quote = await _factory.SeedQuoteAsync("Shreya", "Start small.");
        var collection = await _factory.SeedCollectionAsync("Favorites", OwnerId);
        var otherUser = _factory.CreateClient(_factory.CreateInternalAccessToken(userId: OwnerId + 1));

        // Act
        var response = await otherUser.PostAsJsonAsync(
            $"/api/collections/{collection.Id}/items", new { quoteId = quote.Id });

        // Assert
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        var saved = await _factory.QueryAsync(db => db.Collections.SingleAsync(c => c.Id == collection.Id));
        Assert.Empty(saved.Items);
    }

    [Fact]
    public async Task RemoveItem_OwnerAndItemInCollection_Returns204AndRemovesIt()
    {
        // Arrange
        var quote = await _factory.SeedQuoteAsync("Shreya", "Start small.");
        var collection = await _factory.SeedCollectionAsync("Favorites", OwnerId, quote.Id);

        // Act
        var response = await OwnerClient().DeleteAsync($"/api/collections/{collection.Id}/items/{quote.Id}");

        // Assert
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        var saved = await _factory.QueryAsync(db => db.Collections.SingleAsync(c => c.Id == collection.Id));
        Assert.Empty(saved.Items);
    }

    [Fact]
    public async Task RemoveItem_QuoteNotInCollection_Returns404()
    {
        // Arrange
        var collection = await _factory.SeedCollectionAsync("Favorites", OwnerId);

        // Act
        var response = await OwnerClient().DeleteAsync($"/api/collections/{collection.Id}/items/999");

        // Assert
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task RemoveItem_AnotherUsersCollection_Returns403AndKeepsItem()
    {
        // Arrange
        var quote = await _factory.SeedQuoteAsync("Shreya", "Start small.");
        var collection = await _factory.SeedCollectionAsync("Favorites", OwnerId, quote.Id);
        var otherUser = _factory.CreateClient(_factory.CreateInternalAccessToken(userId: OwnerId + 1));

        // Act
        var response = await otherUser.DeleteAsync($"/api/collections/{collection.Id}/items/{quote.Id}");

        // Assert
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        var saved = await _factory.QueryAsync(db => db.Collections.SingleAsync(c => c.Id == collection.Id));
        Assert.Single(saved.Items);
    }

    [Fact]
    public async Task RemoveItem_UnknownCollection_Returns404()
    {
        // Act
        var response = await OwnerClient().DeleteAsync("/api/collections/999/items/1");

        // Assert: 404 from the lookup, before ownership is checked against nothing.
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task CreateCollection_MissingName_Returns400ProblemDetails()
    {
        // Act: no "name" property, so the request's Name is null.
        var response = await OwnerClient().PostAsJsonAsync("/api/collections", new { });

        // Assert
        var problem = await AssertProblemAsync(response, HttpStatusCode.BadRequest, "Collection rule violated");
        Assert.Equal("Collection name must be between 3 and 80 characters.", problem.Detail);
        Assert.False(await _factory.QueryAsync(db => db.Collections.AnyAsync()));
    }

    [Fact]
    public async Task CreateCollection_SignedTokenWithNonNumericSubject_Returns403AndSavesNothing()
    {
        // Arrange
        var client = _factory.CreateClient(_factory.CreateInternalAccessToken("abc"));

        // Act
        var response = await client.PostAsJsonAsync("/api/collections", new { name = "Favorites" });

        // Assert
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.False(await _factory.QueryAsync(db => db.Collections.AnyAsync()));
    }

    [Fact]
    public async Task AddItem_SignedTokenWithNonNumericSubject_Returns403AndLeavesItEmpty()
    {
        // Arrange
        var quote = await _factory.SeedQuoteAsync("Shreya", "Start small.");
        var collection = await _factory.SeedCollectionAsync("Favorites", OwnerId);
        var client = _factory.CreateClient(_factory.CreateInternalAccessToken("abc"));

        // Act
        var response = await client.PostAsJsonAsync(
            $"/api/collections/{collection.Id}/items", new { quoteId = quote.Id });

        // Assert
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        var saved = await _factory.QueryAsync(db => db.Collections.SingleAsync(c => c.Id == collection.Id));
        Assert.Empty(saved.Items);
    }

    private HttpClient OwnerClient() => _factory.CreateClient(_factory.CreateInternalAccessToken(OwnerId));

    public void Dispose() => _factory.Dispose();
}
