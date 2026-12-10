using System.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Quotes.Tests.Integration.Infrastructure;

namespace Quotes.Tests.Integration;

// Checks the test setup itself: real migrations, one shared database per test, and
// no data leaking between tests.
public sealed class DatabaseSetupTests : IDisposable
{
    private static readonly string[] ExpectedMigrations =
    [
        "20261207063156_InitialCreate",
        "20261207141528_AddCollections",
        "20261207143817_MakeCollectionItemQuoteIdNotGenerated",
        "20261208093952_AddUsers",
        "20261209065717_AddQuoteOwner",
        "20261209092339_AddRefreshTokens"
    ];

    private readonly QuotesApiFactory _factory = new();

    [Fact]
    public async Task Startup_EmptyInMemoryDatabase_AppliesEveryEfMigration()
    {
        // Arrange: starting the host runs Program.cs, which calls MigrateAsync.
        _factory.CreateClient();

        // Act
        var (applied, pending, inModel) = await _factory.QueryAsync(async db => (
            (await db.Database.GetAppliedMigrationsAsync()).ToList(),
            (await db.Database.GetPendingMigrationsAsync()).ToList(),
            db.Database.GetMigrations().ToList()));

        // Assert
        Assert.Equal(ExpectedMigrations, applied);
        Assert.Equal(ExpectedMigrations, inModel);
        Assert.Empty(pending);

        // EnsureCreated would build the tables but never write a history table.
        // Read it straight from the connection to prove the migrations ran.
        Assert.Equal(ExpectedMigrations, ReadColumn(
            "SELECT MigrationId FROM __EFMigrationsHistory ORDER BY MigrationId"));
        Assert.Superset(
            new HashSet<string> { "Quotes", "Collections", "CollectionItems", "Users", "RefreshTokens" },
            ReadColumn("SELECT name FROM sqlite_master WHERE type = 'table'").ToHashSet());
    }

    [Fact]
    public async Task SeparateRequestScopes_SameTest_ReadTheSameDatabase()
    {
        // Arrange: write through one scope's DbContext.
        var seeded = await _factory.SeedQuoteAsync("Ada Lovelace", "Imagination is the discovery faculty.");

        // Act: read through a different scope, and through an HTTP request.
        await using var scopeA = _factory.Services.CreateAsyncScope();
        await using var scopeB = _factory.Services.CreateAsyncScope();
        var dbA = scopeA.ServiceProvider.GetRequiredService<QuotesDbContext>();
        var dbB = scopeB.ServiceProvider.GetRequiredService<QuotesDbContext>();
        var fromScopeB = await dbB.Quotes.AsNoTracking().SingleAsync(q => q.Id == seeded.Id);
        var fromHttp = await _factory.CreateClient().GetFromJsonAsync<QuoteDto>($"/api/quotes/{seeded.Id}");

        // Assert: separate contexts, one connection, same rows.
        Assert.NotSame(dbA, dbB);
        Assert.Same(_factory.Connection, dbA.Database.GetDbConnection());
        Assert.Same(_factory.Connection, dbB.Database.GetDbConnection());
        Assert.Equal("Ada Lovelace", fromScopeB.Author);
        Assert.Equal(new QuoteDto(seeded.Id, "Ada Lovelace", "Imagination is the discovery faculty."), fromHttp);
    }

    [Fact]
    public async Task NewFactory_AfterAnotherTestSeeded_StartsWithEmptyDatabase()
    {
        // Arrange: seed one factory, then dispose it as a finished test would.
        var other = new QuotesApiFactory();
        await other.SeedQuoteAsync("Somebody", "Only in the other database.");
        var otherConnection = other.Connection;
        other.Dispose();

        // Act
        var quotes = await _factory.CreateClient().GetFromJsonAsync<List<QuoteDto>>("/api/quotes");

        // Assert
        Assert.Empty(quotes!);
        Assert.Equal(ConnectionState.Closed, otherConnection.State);
    }

    [Fact]
    public async Task Migrations_RollBackToEmptyThenReapply_EveryDownMethodWorks()
    {
        // Arrange: startup applied every migration.
        _factory.CreateClient();
        await using var scope = _factory.Services.CreateAsyncScope();
        var migrator = scope.ServiceProvider.GetRequiredService<QuotesDbContext>().GetService<IMigrator>();

        // Act: run every Down() newest first, then every Up() again.
        await migrator.MigrateAsync(Migration.InitialDatabase);
        // EF keeps its own bookkeeping tables (__EFMigrationsHistory, __EFMigrationsLock).
        var appTablesAfterRollback = ReadColumn(
            "SELECT name FROM sqlite_master WHERE type = 'table' " +
            "AND name NOT LIKE 'sqlite_%' AND name NOT LIKE '\\_\\_EFMigrations%' ESCAPE '\\'");
        var historyAfterRollback = ReadColumn("SELECT MigrationId FROM __EFMigrationsHistory");
        await migrator.MigrateAsync();

        // Assert: every app table is gone after the rollback and the history is empty.
        Assert.Empty(appTablesAfterRollback);
        Assert.Empty(historyAfterRollback);
        Assert.Equal(ExpectedMigrations, ReadColumn(
            "SELECT MigrationId FROM __EFMigrationsHistory ORDER BY MigrationId"));
    }

    private List<string> ReadColumn(string sql)
    {
        using var command = _factory.Connection.CreateCommand();
        command.CommandText = sql;
        using var reader = command.ExecuteReader();
        var values = new List<string>();
        while (reader.Read())
        {
            values.Add(reader.GetString(0));
        }

        return values;
    }

    public void Dispose() => _factory.Dispose();
}
