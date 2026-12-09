using System.Net.Http.Headers;
using System.Security.Cryptography;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Quotes.Tests.Integration.Infrastructure;
using QuotesApi.SqlServerMigrations;

namespace Quotes.Tests.SqlServer.Infrastructure;

// Hosts the real API in memory against SQL Server. Like the SQLite factory, it
// swaps only two services:
//   - QuotesDbContext uses UseSqlServer on this factory's own database in the shared
//     container, and reads migrations from the QuotesApi.SqlServerMigrations assembly.
//   - IClock is the Task 6 FakeClock.
// Program.cs is unchanged: its MigrateAsync call creates the database and applies the
// SQL Server migrations at startup.
//
// Create one factory per test. Disposing it stops the host and drops its database.
public sealed class SqlServerQuotesApiFactory : WebApplicationFactory<Program>
{
    private const string EntraTenantId = "11111111-1111-1111-1111-111111111111";
    private const string EntraClientId = "22222222-2222-2222-2222-222222222222";

    private readonly string _signingKey = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));

    public SqlServerQuotesApiFactory(SqlServerContainerFixture sqlServer, FakeClock? clock = null)
    {
        DatabaseName = SqlServerContainerFixture.NewDatabaseName();
        ConnectionString = sqlServer.GetConnectionString(DatabaseName);
        Clock = clock ?? FakeClock.StartingAtCurrentSecond();
    }

    public string DatabaseName { get; }

    public string ConnectionString { get; }

    public FakeClock Clock { get; }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        // Not Development, so user secrets are never loaded. The app validates these
        // settings at startup; the SQL Server tests do not use Entra tokens.
        builder.UseEnvironment("Testing");
        builder.UseSetting("Jwt:SigningKey", _signingKey);
        builder.UseSetting("EntraId:TenantId", EntraTenantId);
        builder.UseSetting("EntraId:ClientId", EntraClientId);

        builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<DbContextOptions<QuotesDbContext>>();
            services.RemoveAll<IDbContextOptionsConfiguration<QuotesDbContext>>();
            services.AddDbContext<QuotesDbContext>(options => options.UseSqlServer(
                ConnectionString,
                sql => sql.MigrationsAssembly(SqlServerMigrationsAssembly.Name)));

            services.RemoveAll<IClock>();
            services.AddSingleton<IClock>(Clock);
        });
    }

    public HttpClient CreateClient(string accessToken)
    {
        var client = CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        return client;
    }

    // Logs in through POST /api/auth/login, as a real client would.
    public async Task<TokenDto> LoginAsync(string email, string password)
    {
        var response = await CreateClient().PostAsJsonAsync("/api/auth/login", new { email, password });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<TokenDto>())!;
    }

    // Seeds exactly the rows a test needs, through its own DI scope and DbContext.
    public async Task<T> SeedAsync<T>(Func<QuotesDbContext, T> add)
    {
        await using var scope = Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<QuotesDbContext>();
        T entity = add(db);
        await db.SaveChangesAsync();
        return entity;
    }

    public Task<User> SeedUserAsync(string email, string password) =>
        SeedAsync(db => db.Users.Add(
            new User(email, BCrypt.Net.BCrypt.HashPassword(password, workFactor: 4))).Entity);

    public Task<Quote> SeedQuoteAsync(string author, string text, int? ownerId = null) =>
        SeedAsync(db => db.Quotes.Add(new Quote { Author = author, Text = text, OwnerId = ownerId }).Entity);

    public Task<Collection> SeedCollectionAsync(string name, int ownerId) =>
        SeedAsync(db => db.Collections.Add(new Collection(name, ownerId.ToString())).Entity);

    // Reads through a new DI scope, so results come from SQL Server and not from an
    // entity another DbContext is tracking.
    public async Task<T> QueryAsync<T>(Func<QuotesDbContext, Task<T>> query)
    {
        await using var scope = Services.CreateAsyncScope();
        return await query(scope.ServiceProvider.GetRequiredService<QuotesDbContext>());
    }

    protected override void Dispose(bool disposing)
    {
        // Stop the host first so the app holds no connections, then drop the database
        // so the shared container does not fill up with finished tests' data.
        base.Dispose(disposing);
        if (disposing)
        {
            DropDatabase();
        }
    }

    private void DropDatabase()
    {
        // Pooled connections still point at the database; close them before dropping it.
        SqlConnection.ClearAllPools();

        var master = new SqlConnectionStringBuilder(ConnectionString) { InitialCatalog = "master" };
        using var connection = new SqlConnection(master.ConnectionString);
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = $"""
            IF DB_ID(N'{DatabaseName}') IS NOT NULL
            BEGIN
                ALTER DATABASE [{DatabaseName}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE;
                DROP DATABASE [{DatabaseName}];
            END
            """;
        command.ExecuteNonQuery();
    }
}
