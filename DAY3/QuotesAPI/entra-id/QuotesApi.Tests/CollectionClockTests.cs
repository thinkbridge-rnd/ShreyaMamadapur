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

public sealed class CollectionClockTests : IDisposable
{
    private static readonly DateTimeOffset FixedNow =
        new(2026, 1, 15, 9, 30, 0, TimeSpan.Zero);

    // Each test run uses its own throwaway SQLite file, never the real quotes.db.
    private readonly string _dbPath =
        Path.Combine(Path.GetTempPath(), $"quotes-test-{Guid.NewGuid():N}.db");

    [Fact]
    public async Task AddingQuoteToCollectionUsesClockTimeForAddedAt()
    {
        using var factory = new WebApplicationFactory<Program>()
            .WithWebHostBuilder(builder => builder.UseTestAuthSettings().ConfigureTestServices(services =>
            {
                // Swap the real clock for the fake one.
                services.RemoveAll<IClock>();
                services.AddSingleton<IClock>(new FakeClock(FixedNow));

                // Point EF Core at the temporary database.
                services.RemoveAll<DbContextOptions<QuotesDbContext>>();
                services.RemoveAll<IDbContextOptionsConfiguration<QuotesDbContext>>();
                services.AddDbContext<QuotesDbContext>(options =>
                    options.UseSqlite($"Data Source={_dbPath}"));
            }));
        // Creating a quote now requires a token.
        var client = factory.CreateAuthorizedClient();

        var quoteResponse = await client.PostAsJsonAsync(
            "/api/quotes", new { author = "Shreya", text = "Start small." });
        var quote = await quoteResponse.Content.ReadFromJsonAsync<QuoteDto>();

        var collectionResponse = await client.PostAsJsonAsync(
            "/api/collections", new { name = "My favorites", ownerId = "shreya" });
        var collection = await collectionResponse.Content.ReadFromJsonAsync<CollectionDto>();

        var addResponse = await client.PostAsJsonAsync(
            $"/api/collections/{collection!.Id}/items", new { quoteId = quote!.Id });

        Assert.Equal(HttpStatusCode.OK, addResponse.StatusCode);
        var updated = await addResponse.Content.ReadFromJsonAsync<CollectionDto>();
        var item = Assert.Single(updated!.Items);
        Assert.Equal(quote.Id, item.QuoteId);
        Assert.Equal(FixedNow, item.AddedAt);

        // The fixed time was also saved to the database.
        using var scope = factory.Services.CreateScope();
        var saved = await scope.ServiceProvider
            .GetRequiredService<ICollectionRepository>()
            .GetByIdAsync(collection.Id, CancellationToken.None);
        Assert.Equal(FixedNow, Assert.Single(saved!.Items).AddedAt);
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

    private sealed record QuoteDto(int Id);

    private sealed record CollectionDto(int Id, List<CollectionItemDto> Items);

    private sealed record CollectionItemDto(int QuoteId, DateTimeOffset AddedAt);
}
