using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using QuotesApi;

public sealed class QuoteApiTests : IDisposable
{
    // The last migration before AddQuoteSoftDelete: the schema of an existing database.
    private const string MigrationBeforeSoftDelete =
        "20261207143817_MakeCollectionItemQuoteIdNotGenerated";

    // Each test uses its own throwaway SQLite file, never the real quotes.db.
    private readonly string _dbPath =
        Path.Combine(Path.GetTempPath(), $"quotes-test-{Guid.NewGuid():N}.db");

    [Fact]
    public async Task CreateWithInvalidValuesReturnsValidationProblem()
    {
        using var factory = CreateFactory();
        var client = factory.CreateClient();

        var response = await client.PostAsJsonAsync("/api/quotes",
            new { author = new string('a', 201), text = new string('t', 1001) });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        var problem = await response.Content.ReadFromJsonAsync<ValidationProblemDto>();
        Assert.Equal(["Author must be at most 200 characters."], problem!.Errors["author"]);
        Assert.Equal(["Quote text must be at most 1000 characters."], problem.Errors["text"]);
    }

    [Fact]
    public async Task CreateWithBlankValuesKeepsExistingMessages()
    {
        using var factory = CreateFactory();
        var client = factory.CreateClient();

        var response = await client.PostAsJsonAsync("/api/quotes", new { author = " ", text = "" });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<ValidationProblemDto>();
        Assert.Equal(["Author is required."], problem!.Errors["author"]);
        Assert.Equal(["Quote text is required."], problem.Errors["text"]);
    }

    [Fact]
    public async Task DeleteKeepsRowAndHidesQuoteFromReads()
    {
        using var factory = CreateFactory();
        var client = factory.CreateClient();
        var quote = await CreateQuoteAsync(client);

        var deleted = await client.DeleteAsync($"/api/quotes/{quote.Id}");
        var deletedAgain = await client.DeleteAsync($"/api/quotes/{quote.Id}");
        var get = await client.GetAsync($"/api/quotes/{quote.Id}");
        var list = await client.GetFromJsonAsync<List<QuoteDto>>("/api/quotes");

        Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, deletedAgain.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, get.StatusCode);
        Assert.DoesNotContain(list!, item => item.Id == quote.Id);

        // The row is still in the database, flagged as deleted.
        Assert.Equal(1L, await QueryScalarAsync(
            $"SELECT IsDeleted FROM Quotes WHERE Id = {quote.Id}"));
    }

    [Fact]
    public async Task DeletedQuoteCannotBeAddedToCollection()
    {
        using var factory = CreateFactory();
        var client = factory.CreateClient();
        var quote = await CreateQuoteAsync(client);
        var collection = await (await client.PostAsJsonAsync(
                "/api/collections", new { name = "My favorites", ownerId = "shreya" }))
            .Content.ReadFromJsonAsync<QuoteDto>();
        await client.DeleteAsync($"/api/quotes/{quote.Id}");

        var response = await client.PostAsJsonAsync(
            $"/api/collections/{collection!.Id}/items", new { quoteId = quote.Id });

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<ValidationProblemDto>();
        Assert.Equal("Quote not found", problem!.Title);
    }

    [Fact]
    public async Task ExistingDatabaseStillLoadsQuotesAfterMigration()
    {
        // Build a database as it was before this change and add a quote with plain SQL.
        var options = new DbContextOptionsBuilder<QuotesDbContext>()
            .UseSqlite($"Data Source={_dbPath}").Options;
        await using (var oldDb = new QuotesDbContext(options))
        {
            await oldDb.GetService<IMigrator>().MigrateAsync(MigrationBeforeSoftDelete);
            await oldDb.Database.ExecuteSqlRawAsync(
                "INSERT INTO Quotes (Author, Text) VALUES ('Ada', 'Existing quote.')");
        }
        Assert.Equal(0L, await QueryScalarAsync(
            "SELECT COUNT(*) FROM pragma_table_info('Quotes') WHERE name = 'IsDeleted'"));

        // Starting the app applies AddQuoteSoftDelete, as it would in production.
        using var factory = CreateFactory();
        var client = factory.CreateClient();

        var quotes = await client.GetFromJsonAsync<List<QuoteDto>>("/api/quotes");

        var quote = Assert.Single(quotes!);
        Assert.Equal("Ada", quote.Author);
        Assert.Equal("Existing quote.", quote.Text);
        Assert.Equal(0L, await QueryScalarAsync(
            $"SELECT IsDeleted FROM Quotes WHERE Id = {quote.Id}"));
    }

    private WebApplicationFactory<Program> CreateFactory() =>
        new WebApplicationFactory<Program>()
            .WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<DbContextOptions<QuotesDbContext>>();
                services.RemoveAll<IDbContextOptionsConfiguration<QuotesDbContext>>();
                services.AddDbContext<QuotesDbContext>(options =>
                    options.UseSqlite($"Data Source={_dbPath}"));
            }));

    private static async Task<QuoteDto> CreateQuoteAsync(HttpClient client)
    {
        var response = await client.PostAsJsonAsync(
            "/api/quotes", new { author = "Shreya", text = "Start small." });
        return (await response.Content.ReadFromJsonAsync<QuoteDto>())!;
    }

    // Reads the database directly, without EF Core or its query filter.
    private async Task<object?> QueryScalarAsync(string sql)
    {
        await using var connection = new SqliteConnection($"Data Source={_dbPath}");
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        return await command.ExecuteScalarAsync();
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        foreach (var file in new[] { _dbPath, $"{_dbPath}-wal", $"{_dbPath}-shm" })
        {
            File.Delete(file);
        }
    }

    private sealed record QuoteDto(int Id, string Author, string Text);

    private sealed record ValidationProblemDto(
        string? Title, Dictionary<string, string[]> Errors);
}
