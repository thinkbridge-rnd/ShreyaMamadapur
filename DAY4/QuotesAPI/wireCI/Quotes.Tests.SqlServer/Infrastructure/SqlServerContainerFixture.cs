using Microsoft.Data.SqlClient;
using Testcontainers.MsSql;

namespace Quotes.Tests.SqlServer.Infrastructure;

// Starts one SQL Server 2022 container before the first test in the "SQL Server"
// collection and removes it after the last one. Tests share the container, not a
// database: each test's factory asks for a connection string with its own new
// database name, and startup migrations create that database.
public sealed class SqlServerContainerFixture : IAsyncLifetime
{
    // Pinned so every run, locally and in CI, uses the same SQL Server build.
    public const string Image = "mcr.microsoft.com/mssql/server:2022-CU27-ubuntu-22.04";

    private readonly MsSqlContainer _container = new MsSqlBuilder(Image).Build();

    public Task InitializeAsync() => _container.StartAsync();

    public Task DisposeAsync() => _container.DisposeAsync().AsTask();

    // The container's connection string (sa login, mapped host port), pointed at a
    // database the caller names instead of master.
    public string GetConnectionString(string databaseName) =>
        new SqlConnectionStringBuilder(_container.GetConnectionString())
        {
            InitialCatalog = databaseName
        }.ConnectionString;

    public static string NewDatabaseName() => $"quotes_test_{Guid.NewGuid():N}";
}

// Every SQL Server test class joins this collection, so the whole suite shares one
// container. Classes in one collection run one after another.
[CollectionDefinition(Name)]
public sealed class SqlServerCollection : ICollectionFixture<SqlServerContainerFixture>
{
    public const string Name = "SQL Server";
}
