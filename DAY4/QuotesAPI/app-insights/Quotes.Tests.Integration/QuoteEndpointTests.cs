using System.Net.Http.Headers;
using System.Text;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Quotes.Tests.Integration.Infrastructure;
using static Quotes.Tests.Integration.Infrastructure.ResponseAssertions;

namespace Quotes.Tests.Integration;

// GET /api/quotes, GET /api/quotes/{id} (public),
// POST /api/quotes (internal token + quotes.write), DELETE /api/quotes/{id} (owner only).
public sealed class QuoteEndpointTests : IDisposable
{
    private readonly QuotesApiFactory _factory = new();

    [Fact]
    public async Task ListQuotes_SecondPage_ReturnsSeededQuotesInIdOrder()
    {
        // Arrange
        var first = await _factory.SeedQuoteAsync("Author 1", "Text 1");
        await _factory.SeedQuoteAsync("Author 2", "Text 2");
        var third = await _factory.SeedQuoteAsync("Author 3", "Text 3");

        // Act
        var response = await _factory.CreateClient().GetAsync("/api/quotes?page=2&size=2");

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var quotes = await response.Content.ReadFromJsonAsync<List<QuoteDto>>();
        Assert.Equal([new QuoteDto(third.Id, "Author 3", "Text 3")], quotes);
        Assert.True(first.Id < third.Id);
    }

    [Fact]
    public async Task ListQuotes_PageZeroAndSizeTooLarge_Returns400ValidationProblem()
    {
        // Act
        var response = await _factory.CreateClient().GetAsync("/api/quotes?page=0&size=101");

        // Assert
        var problem = await AssertValidationProblemAsync(response, "page", "size");
        Assert.Equal(["Page must be at least 1."], problem.Errors["page"]);
        Assert.Equal(["Size must be between 1 and 100."], problem.Errors["size"]);
    }

    [Fact]
    public async Task ListQuotes_SizeZero_Returns400WithOnlyTheSizeError()
    {
        // Act
        var response = await _factory.CreateClient().GetAsync("/api/quotes?size=0");

        // Assert: the lower bound is checked on its own, not only together with page=0.
        var problem = await AssertValidationProblemAsync(response, "size");
        Assert.Equal(["Size must be between 1 and 100."], problem.Errors["size"]);
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(100, 2)]
    public async Task ListQuotes_SmallestAndLargestAllowedSize_Returns200(int size, int expectedCount)
    {
        // Arrange
        var first = await _factory.SeedQuoteAsync("Author 1", "Text 1");
        await _factory.SeedQuoteAsync("Author 2", "Text 2");

        // Act
        var response = await _factory.CreateClient().GetAsync($"/api/quotes?size={size}");

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var quotes = (await response.Content.ReadFromJsonAsync<List<QuoteDto>>())!;
        Assert.Equal(expectedCount, quotes.Count);
        Assert.Equal(first.Id, quotes[0].Id);
    }

    [Fact]
    public async Task ListQuotes_OffsetBeyondInt32_Returns400InsteadOfWrappingAround()
    {
        // Act: (2,147,483,647 - 1) * 100 does not fit in an int.
        var response = await _factory.CreateClient().GetAsync($"/api/quotes?page={int.MaxValue}&size=100");

        // Assert
        var problem = await AssertValidationProblemAsync(response, "page");
        Assert.Equal(["Page is too large for this page size."], problem.Errors["page"]);
    }

    [Fact]
    public async Task ListQuotes_LargestOffsetThatFits_Returns200EmptyPage()
    {
        // Arrange
        await _factory.SeedQuoteAsync("Author 1", "Text 1");

        // Act: offset 2,147,483,646 still fits, so the guard must let it through.
        var response = await _factory.CreateClient().GetAsync($"/api/quotes?page={int.MaxValue}&size=1");

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Empty((await response.Content.ReadFromJsonAsync<List<QuoteDto>>())!);
    }

    [Fact]
    public async Task GetQuote_ExistingId_Returns200WithoutOwnerId()
    {
        // Arrange
        var quote = await _factory.SeedQuoteAsync("Grace Hopper", "Ships are safe in harbor.", ownerId: 7);

        // Act
        var response = await _factory.CreateClient().GetAsync($"/api/quotes/{quote.Id}");

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(new QuoteDto(quote.Id, "Grace Hopper", "Ships are safe in harbor."),
            await response.Content.ReadFromJsonAsync<QuoteDto>());
        Assert.DoesNotContain("ownerId", await response.Content.ReadAsStringAsync(), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task GetQuote_UnknownId_Returns404()
    {
        // Act
        var response = await _factory.CreateClient().GetAsync("/api/quotes/999");

        // Assert
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task CreateQuote_LoginTokenWithWriteScope_Returns200AndSavesOwner()
    {
        // Arrange: a real login, so the bearer token comes from the app itself.
        var user = await _factory.SeedUserAsync("writer@example.com", "a long enough password");
        var client = _factory.CreateClient();
        var login = await client.PostAsJsonAsync(
            "/api/auth/login", new { email = "writer@example.com", password = "a long enough password" });
        var tokens = (await login.Content.ReadFromJsonAsync<TokenDto>())!;
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", tokens.AccessToken);

        // Act
        var response = await client.PostAsJsonAsync(
            "/api/quotes", new { author = "  Shreya ", text = " Start small. " });

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var created = (await response.Content.ReadFromJsonAsync<QuoteDto>())!;
        Assert.Equal("Shreya", created.Author);
        Assert.Equal("Start small.", created.Text);
        Assert.Equal($"/api/quotes/{created.Id}", response.Headers.Location?.OriginalString);

        var saved = await _factory.QueryAsync(db => db.Quotes.SingleAsync(q => q.Id == created.Id));
        Assert.Equal(user.Id, saved.OwnerId);
    }

    [Fact]
    public async Task CreateQuote_BlankAuthorAndMissingText_Returns400ValidationProblem()
    {
        // Arrange
        var client = _factory.CreateClient(_factory.CreateInternalAccessToken(userId: 1));

        // Act
        var response = await client.PostAsJsonAsync("/api/quotes", new { author = "   " });

        // Assert
        var problem = await AssertValidationProblemAsync(response, "author", "text");
        Assert.Equal(["Author is required."], problem.Errors["author"]);
        Assert.Equal(["Quote text is required."], problem.Errors["text"]);
        Assert.Equal(0, await _factory.QueryAsync(db => db.Quotes.CountAsync()));
    }

    [Fact]
    public async Task CreateQuote_MalformedJsonBody_Returns400AndSavesNothing()
    {
        // Arrange
        var client = _factory.CreateClient(_factory.CreateInternalAccessToken(userId: 1));
        var body = new StringContent("{ \"author\": ", Encoding.UTF8, "application/json");

        // Act
        var response = await client.PostAsync("/api/quotes", body);

        // Assert: minimal API body binding rejects it before the handler runs. The
        // app currently sends this 400 with an empty body, not ProblemDetails.
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(0, response.Content.Headers.ContentLength ?? 0);
        Assert.Equal(0, await _factory.QueryAsync(db => db.Quotes.CountAsync()));
    }

    [Fact]
    public async Task CreateQuote_NoToken_Returns401AndSavesNothing()
    {
        // Act
        var response = await _factory.CreateClient().PostAsJsonAsync(
            "/api/quotes", new { author = "Shreya", text = "Start small." });

        // Assert
        AssertBearerChallenge(response);
        Assert.Equal(0, await _factory.QueryAsync(db => db.Quotes.CountAsync()));
    }

    [Fact]
    public async Task CreateQuote_InternalTokenWithoutWriteScope_Returns403()
    {
        // Arrange
        var client = _factory.CreateClient(_factory.CreateInternalAccessToken(userId: 1, scope: null));

        // Act
        var response = await client.PostAsJsonAsync("/api/quotes", new { author = "Shreya", text = "Start small." });

        // Assert
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal(0, await _factory.QueryAsync(db => db.Quotes.CountAsync()));
    }

    [Fact]
    public async Task CreateQuote_ExpiredAccessToken_Returns401InvalidToken()
    {
        // Arrange: signed while the clock read 16 minutes ago; access tokens last 15.
        _factory.CreateClient();
        _factory.Clock.Advance(TimeSpan.FromMinutes(-16));
        string expired = _factory.CreateInternalAccessToken(userId: 1);
        var client = _factory.CreateClient(expired);

        // Act
        var response = await client.PostAsJsonAsync("/api/quotes", new { author = "Shreya", text = "Start small." });

        // Assert
        AssertBearerChallenge(response);
        string challenge = response.Headers.WwwAuthenticate.Single().ToString();
        Assert.Contains("error=\"invalid_token\"", challenge);
        Assert.Contains("expired", challenge);
    }

    [Fact]
    public async Task DeleteQuote_Owner_Returns204AndRemovesRow()
    {
        // Arrange
        var quote = await _factory.SeedQuoteAsync("Shreya", "Start small.", ownerId: 5);
        var client = _factory.CreateClient(_factory.CreateInternalAccessToken(userId: 5));

        // Act
        var response = await client.DeleteAsync($"/api/quotes/{quote.Id}");

        // Assert
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.False(await _factory.QueryAsync(db => db.Quotes.AnyAsync()));
    }

    [Fact]
    public async Task DeleteQuote_AnotherUsersQuote_Returns403AndKeepsRow()
    {
        // Arrange
        var quote = await _factory.SeedQuoteAsync("Shreya", "Start small.", ownerId: 5);
        var client = _factory.CreateClient(_factory.CreateInternalAccessToken(userId: 6));

        // Act
        var response = await client.DeleteAsync($"/api/quotes/{quote.Id}");

        // Assert
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.True(await _factory.QueryAsync(db => db.Quotes.AnyAsync(q => q.Id == quote.Id)));
    }

    [Fact]
    public async Task DeleteQuote_NoToken_Returns401()
    {
        // Arrange
        var quote = await _factory.SeedQuoteAsync("Shreya", "Start small.", ownerId: 5);

        // Act
        var response = await _factory.CreateClient().DeleteAsync($"/api/quotes/{quote.Id}");

        // Assert
        AssertBearerChallenge(response);
        Assert.True(await _factory.QueryAsync(db => db.Quotes.AnyAsync(q => q.Id == quote.Id)));
    }

    [Fact]
    public async Task DeleteQuote_UnknownId_Returns404()
    {
        // Arrange
        var client = _factory.CreateClient(_factory.CreateInternalAccessToken(userId: 5));

        // Act
        var response = await client.DeleteAsync("/api/quotes/999");

        // Assert
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task CreateQuote_SignedTokenWithNonNumericSubject_Returns403AndSavesNothing()
    {
        // Arrange: correctly signed, internal issuer, write scope, but "sub" is not a user ID.
        var client = _factory.CreateClient(_factory.CreateInternalAccessToken("abc"));

        // Act
        var response = await client.PostAsJsonAsync("/api/quotes", new { author = "Shreya", text = "Start small." });

        // Assert
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal(0, await _factory.QueryAsync(db => db.Quotes.CountAsync()));
    }

    [Fact]
    public async Task DeleteQuote_QuoteWithoutOwner_Returns403AndKeepsRow()
    {
        // Arrange: quotes created before ownership existed have OwnerId = null.
        var quote = await _factory.SeedQuoteAsync("Legacy", "No owner.", ownerId: null);
        var client = _factory.CreateClient(_factory.CreateInternalAccessToken(userId: 5));

        // Act
        var response = await client.DeleteAsync($"/api/quotes/{quote.Id}");

        // Assert
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.True(await _factory.QueryAsync(db => db.Quotes.AnyAsync(q => q.Id == quote.Id)));
    }

    [Fact]
    public async Task DeleteQuote_SignedTokenWithNonNumericSubject_Returns403AndKeepsRow()
    {
        // Arrange
        var quote = await _factory.SeedQuoteAsync("Shreya", "Start small.", ownerId: 5);
        var client = _factory.CreateClient(_factory.CreateInternalAccessToken("abc"));

        // Act
        var response = await client.DeleteAsync($"/api/quotes/{quote.Id}");

        // Assert
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.True(await _factory.QueryAsync(db => db.Quotes.AnyAsync(q => q.Id == quote.Id)));
    }

    [Fact]
    public async Task DeleteQuote_RowDeletedByAnotherRequestAfterOwnerCheck_Returns404()
    {
        // Arrange: the endpoint loads the quote, checks ownership, then deletes by ID.
        // Another request can delete the row in between; the decorator below plays that
        // request so the real repository's delete finds nothing.
        var quote = await _factory.SeedQuoteAsync("Shreya", "Start small.", ownerId: 5);
        using var racing = _factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            services.AddScoped<QuoteRepository>();
            services.AddScoped<IQuoteRepository, DeletedAfterLoadQuoteRepository>();
        }));
        var client = racing.CreateClient();
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", _factory.CreateInternalAccessToken(userId: 5));

        // Act
        var response = await client.DeleteAsync($"/api/quotes/{quote.Id}");

        // Assert: not 204, because this request deleted nothing.
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.False(await _factory.QueryAsync(db => db.Quotes.AnyAsync()));
    }

    public void Dispose() => _factory.Dispose();

    // Returns the quote as the real repository read it, then deletes the row as a
    // concurrent request would. Every other call goes to the real repository.
    private sealed class DeletedAfterLoadQuoteRepository(QuoteRepository inner, QuotesDbContext db)
        : IQuoteRepository
    {
        public Task<List<Quote>> ListAsync(int skip, int size, CancellationToken cancellationToken) =>
            inner.ListAsync(skip, size, cancellationToken);

        public async Task<Quote?> GetAsync(int id, CancellationToken cancellationToken)
        {
            var quote = await inner.GetAsync(id, cancellationToken);
            await db.Quotes.Where(q => q.Id == id).ExecuteDeleteAsync(cancellationToken);
            return quote;
        }

        public Task<Quote> AddAsync(Quote quote, CancellationToken cancellationToken) =>
            inner.AddAsync(quote, cancellationToken);

        public Task<bool> DeleteAsync(int id, CancellationToken cancellationToken) =>
            inner.DeleteAsync(id, cancellationToken);
    }
}
