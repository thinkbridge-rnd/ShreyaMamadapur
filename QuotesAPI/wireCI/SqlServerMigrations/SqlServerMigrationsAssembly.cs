using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace QuotesApi.SqlServerMigrations;

public static class SqlServerMigrationsAssembly
{
    // Pass to SqlServerDbContextOptionsBuilder.MigrationsAssembly so EF Core reads
    // migrations from this assembly instead of the API's SQLite ones.
    public static readonly string Name = typeof(SqlServerMigrationsAssembly).Assembly.GetName().Name!;
}

// Used only by `dotnet ef migrations add` in this project. Adding a migration compares
// the model with the snapshot and never opens this connection.
public sealed class SqlServerDesignTimeDbContextFactory : IDesignTimeDbContextFactory<QuotesDbContext>
{
    public QuotesDbContext CreateDbContext(string[] args)
    {
        var options = new DbContextOptionsBuilder<QuotesDbContext>()
            .UseSqlServer(
                "Server=localhost;Database=QuotesDesignTime;Integrated Security=true;TrustServerCertificate=true",
                sql => sql.MigrationsAssembly(SqlServerMigrationsAssembly.Name))
            .Options;
        return new QuotesDbContext(options);
    }
}
