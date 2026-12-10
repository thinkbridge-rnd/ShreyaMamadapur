using Microsoft.EntityFrameworkCore;

namespace QuotesApi;

public static class InfrastructureExtensions
{
    public static IServiceCollection AddInfrastructure(this IServiceCollection services)
    {
        services.AddDbContext<QuotesDbContext>(options =>
            options.UseSqlite("Data Source=quotes.db"));

        services.AddScoped<IQuoteRepository, QuoteRepository>();
        services.AddScoped<ICollectionRepository, CollectionRepository>();

        services.AddSingleton<IClock, SystemClock>();
        services.AddTransient<CollectionItemService>();

        services.AddProblemDetails();

        return services;
    }
}