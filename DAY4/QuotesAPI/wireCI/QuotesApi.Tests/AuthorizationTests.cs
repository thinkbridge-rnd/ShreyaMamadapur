using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using QuotesApi;

// The 401 / 403 / 200 matrix for every route that changes data.
public sealed class AuthorizationTests : IDisposable
{
    private const string WriteScope = "quotes.write";

    private readonly string _dbPath =
        Path.Combine(Path.GetTempPath(), $"quotes-test-{Guid.NewGuid():N}.db");

    // Every mutating route in the API. Login and refresh are left out on purpose:
    // they must work without an access token.
    public static TheoryData<string, string> MutatingRoutes => new()
    {
        { "POST", "/api/quotes" },
        { "DELETE", "/api/quotes/1" },
        { "POST", "/api/collections" },
        { "POST", "/api/collections/1/items" },
        { "DELETE", "/api/collections/1/items/1" }
    };

    [Theory]
    [MemberData(nameof(MutatingRoutes))]
    public async Task AnonymousCallerGets401(string method, string path)
    {
        using var factory = CreateFactory();
        var client = factory.CreateClient();

        var response = await client.SendAsync(Request(method, path));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal("Bearer", response.Headers.WwwAuthenticate.Single().Scheme);
    }

    [Theory]
    [MemberData(nameof(MutatingRoutes))]
    public async Task ExpiredAccessTokenGets401(string method, string path)
    {
        using var factory = CreateFactory();
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer", factory.CreateExpiredAccessToken(new User("tester@example.com", "unused")));

        var response = await client.SendAsync(Request(method, path));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Contains("expired", response.Headers.WwwAuthenticate.Single().ToString());
    }

    [Fact]
    public async Task InternalTokenWithoutWriteScopeGets403OnCollectionRoutes()
    {
        using var factory = CreateFactory();
        var owner = factory.CreateClientWithInternalToken(userId: 1, scope: WriteScope);
        var collection = await CreateCollectionAsync(owner);
        // Same user, valid token, but no scope=quotes.write.
        var noScope = factory.CreateClientWithInternalToken(userId: 1, scope: null);

        var create = await noScope.PostAsJsonAsync("/api/collections", new { name = "Read only" });
        var add = await noScope.PostAsJsonAsync($"/api/collections/{collection.Id}/items", new { quoteId = 1 });
        var remove = await noScope.DeleteAsync($"/api/collections/{collection.Id}/items/1");

        Assert.Equal(HttpStatusCode.Forbidden, create.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, add.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, remove.StatusCode);
    }

    [Fact]
    public async Task UserCannotChangeAnotherUsersCollection()
    {
        using var factory = CreateFactory();
        var owner = factory.CreateClientWithInternalToken(userId: 1, scope: WriteScope);
        var other = factory.CreateClientWithInternalToken(userId: 2, scope: WriteScope);
        int quoteId = await CreateQuoteAsync(owner);
        var collection = await CreateCollectionAsync(owner);
        var ownerAdd = await owner.PostAsJsonAsync(
            $"/api/collections/{collection.Id}/items", new { quoteId });
        Assert.Equal(HttpStatusCode.OK, ownerAdd.StatusCode);

        var otherAdd = await other.PostAsJsonAsync(
            $"/api/collections/{collection.Id}/items", new { quoteId = await CreateQuoteAsync(other) });
        var otherRemove = await other.DeleteAsync($"/api/collections/{collection.Id}/items/{quoteId}");

        Assert.Equal(HttpStatusCode.Forbidden, otherAdd.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, otherRemove.StatusCode);
        using var scope = factory.Services.CreateScope();
        var saved = await scope.ServiceProvider.GetRequiredService<ICollectionRepository>()
            .GetByIdAsync(collection.Id, CancellationToken.None);
        Assert.Equal(quoteId, Assert.Single(saved!.Items).QuoteId);
    }

    [Fact]
    public async Task OwnerCanAddItemWith200AndRemoveIt()
    {
        using var factory = CreateFactory();
        var owner = factory.CreateClientWithInternalToken(userId: 1, scope: WriteScope);
        int quoteId = await CreateQuoteAsync(owner);
        var collection = await CreateCollectionAsync(owner);

        var add = await owner.PostAsJsonAsync($"/api/collections/{collection.Id}/items", new { quoteId });
        var remove = await owner.DeleteAsync($"/api/collections/{collection.Id}/items/{quoteId}");

        Assert.Equal(HttpStatusCode.OK, add.StatusCode);
        var updated = await add.Content.ReadFromJsonAsync<CollectionDto>();
        Assert.Equal(quoteId, Assert.Single(updated!.Items).QuoteId);
        Assert.Equal(HttpStatusCode.NoContent, remove.StatusCode);
    }

    [Fact]
    public async Task CollectionOwnerComesFromTokenNotRequestBody()
    {
        using var factory = CreateFactory();
        var client = factory.CreateClientWithInternalToken(userId: 7, scope: WriteScope);

        var response = await client.PostAsJsonAsync(
            "/api/collections", new { name = "Mine", ownerId = "someone-else" });

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var created = await response.Content.ReadFromJsonAsync<CollectionDto>();
        Assert.Equal("7", created!.OwnerId);
    }

    private static HttpRequestMessage Request(string method, string path)
    {
        var request = new HttpRequestMessage(new HttpMethod(method), path);
        if (method == "POST")
        {
            // A valid body for each POST route, so only authorization can fail.
            object body = path switch
            {
                "/api/quotes" => new { author = "Shreya", text = "Start small." },
                "/api/collections" => new { name = "Favorites" },
                _ => new { quoteId = 1 }
            };
            request.Content = JsonContent.Create(body);
        }

        return request;
    }

    private static async Task<int> CreateQuoteAsync(HttpClient client)
    {
        var response = await client.PostAsJsonAsync("/api/quotes", new { author = "Shreya", text = "Start small." });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<QuoteDto>())!.Id;
    }

    private static async Task<CollectionDto> CreateCollectionAsync(HttpClient client)
    {
        var response = await client.PostAsJsonAsync("/api/collections", new { name = "Favorites" });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<CollectionDto>())!;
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

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        foreach (var file in new[] { _dbPath, $"{_dbPath}-wal", $"{_dbPath}-shm" })
        {
            File.Delete(file);
        }
    }

    private sealed record QuoteDto(int Id);

    private sealed record CollectionDto(int Id, string OwnerId, List<CollectionItemDto> Items);

    private sealed record CollectionItemDto(int QuoteId);
}
