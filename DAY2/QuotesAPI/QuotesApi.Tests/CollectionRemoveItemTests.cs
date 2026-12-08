using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using QuotesApi;

public sealed class CollectionRemoveItemTests : IDisposable
{
    // Each test run uses its own throwaway SQLite file, never the real quotes.db.
    private readonly string _dbPath =
        Path.Combine(Path.GetTempPath(), $"quotes-test-{Guid.NewGuid():N}.db");

    [Fact]
    public async Task RemovingItemReturns204ThenMissingItemReturns404()
    {
        using var factory = new WebApplicationFactory<Program>()
            .WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<DbContextOptions<QuotesDbContext>>();
                services.RemoveAll<IDbContextOptionsConfiguration<QuotesDbContext>>();
                services.AddDbContext<QuotesDbContext>(options =>
                    options.UseSqlite($"Data Source={_dbPath}"));
            }));
        var client = factory.CreateClient();

        var quote = await (await client.PostAsJsonAsync(
                "/api/quotes", new { author = "Shreya", text = "Start small." }))
            .Content.ReadFromJsonAsync<IdDto>();
        var collection = await (await client.PostAsJsonAsync(
                "/api/collections", new { name = "My favorites", ownerId = "shreya" }))
            .Content.ReadFromJsonAsync<IdDto>();
        await client.PostAsJsonAsync(
            $"/api/collections/{collection!.Id}/items", new { quoteId = quote!.Id });

        string itemUrl = $"/api/collections/{collection.Id}/items/{quote.Id}";

        var removed = await client.DeleteAsync(itemUrl);
        var missing = await client.DeleteAsync(itemUrl);

        Assert.Equal(HttpStatusCode.NoContent, removed.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        foreach (var file in new[] { _dbPath, $"{_dbPath}-wal", $"{_dbPath}-shm" })
        {
            File.Delete(file);
        }
    }

    private sealed record IdDto(int Id);
}
