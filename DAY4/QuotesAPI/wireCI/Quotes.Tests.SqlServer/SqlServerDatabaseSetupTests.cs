using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Quotes.Tests.Integration.Infrastructure;
using Quotes.Tests.SqlServer.Infrastructure;

namespace Quotes.Tests.SqlServer;

// Checks the container-backed test host itself: the provider is really SQL Server,
// startup applied the SQL Server migration set (not the SQLite one), and each test
// gets its own database in the shared container.
[Collection(SqlServerCollection.Name)]
public sealed class SqlServerDatabaseSetupTests(SqlServerContainerFixture sqlServer) : IDisposable
{
    private static readonly string[] ExpectedSqlServerMigrations = ["20261209135237_SqlServerInitialCreate"];

    private readonly SqlServerQuotesApiFactory _factory = new(sqlServer);

    [Fact]
    public async Task Startup_NewDatabase_UsesSqlServerProviderAndAppliesSqlServerMigrations()
    {
        // Arrange: starting the host runs Program.cs, which calls MigrateAsync.
        _factory.CreateClient();

        // Act
        var (provider, isSqlServer, applied, pending, inAssembly) = await _factory.QueryAsync(async db => (
            db.Database.ProviderName,
            db.Database.IsSqlServer(),
            (await db.Database.GetAppliedMigrationsAsync()).ToList(),
            (await db.Database.GetPendingMigrationsAsync()).ToList(),
            db.Database.GetMigrations().ToList()));

        // Assert: the EF provider and the migration set it selected.
        Assert.Equal("Microsoft.EntityFrameworkCore.SqlServer", provider);
        Assert.True(isSqlServer);
        Assert.Equal(ExpectedSqlServerMigrations, inAssembly);
        Assert.Equal(ExpectedSqlServerMigrations, applied);
        Assert.Empty(pending);

        // Assert: read the server itself, outside EF Core.
        Assert.Equal(_factory.DatabaseName, await ScalarAsync("SELECT DB_NAME() AS Value"));
        Assert.Contains("Microsoft SQL Server 2022", await ScalarAsync("SELECT @@VERSION AS Value"));

        // The history table proves Migrate ran (EnsureCreated writes none), and it holds
        // only the SQL Server migration, none of the six SQLite ones.
        Assert.Equal(ExpectedSqlServerMigrations, await ColumnAsync(
            "SELECT MigrationId AS Value FROM __EFMigrationsHistory"));

        // Column types come from the SQL Server migration; the SQLite ones would be TEXT.
        Assert.Equal("datetimeoffset", await ColumnTypeAsync("CollectionItems", "AddedAt"));
        Assert.Equal("datetimeoffset", await ColumnTypeAsync("RefreshTokens", "ExpiresAt"));
        Assert.Equal("uniqueidentifier", await ColumnTypeAsync("RefreshTokens", "FamilyId"));
        Assert.Equal("nvarchar", await ColumnTypeAsync("Users", "Email"));
    }

    [Fact]
    public async Task NewFactory_SameContainer_GetsItsOwnEmptyDatabase()
    {
        // Arrange: another test's factory seeds its own database.
        await _factory.SeedQuoteAsync("Somebody", "Only in the first database.");
        using var other = new SqlServerQuotesApiFactory(sqlServer);

        // Act
        var quotes = await other.CreateClient().GetFromJsonAsync<List<QuoteDto>>("/api/quotes");

        // Assert: same server, different database, no shared rows.
        Assert.Empty(quotes!);
        var first = new SqlConnectionStringBuilder(_factory.ConnectionString);
        var second = new SqlConnectionStringBuilder(other.ConnectionString);
        Assert.Equal(first.DataSource, second.DataSource);
        Assert.NotEqual(first.InitialCatalog, second.InitialCatalog);
    }

    // Raw SQL straight to the server. EF Core maps a single column named Value.
    private Task<string> ScalarAsync(string sql) =>
        _factory.QueryAsync(db => db.Database.SqlQueryRaw<string>(sql).SingleAsync());

    private Task<List<string>> ColumnAsync(string sql) =>
        _factory.QueryAsync(async db => (await db.Database.SqlQueryRaw<string>(sql).ToListAsync()).Order().ToList());

    private Task<string> ColumnTypeAsync(string table, string column) =>
        _factory.QueryAsync(db => db.Database.SqlQuery<string>($"""
            SELECT DATA_TYPE AS Value FROM INFORMATION_SCHEMA.COLUMNS
            WHERE TABLE_NAME = {table} AND COLUMN_NAME = {column}
            """).SingleAsync());

    public void Dispose() => _factory.Dispose();
}
