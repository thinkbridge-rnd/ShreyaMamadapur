using System.Diagnostics;
using Microsoft.EntityFrameworkCore;

namespace QuotesApi;

public sealed class QuoteRepository(
    QuotesDbContext db,
    ILogger<QuoteRepository> logger) : IQuoteRepository
{
    public Task<List<Quote>> ListAsync(
        int skip, int size, CancellationToken cancellationToken)
    {
        return db.Quotes
            .AsNoTracking()
            .OrderBy(quote => quote.Id)
            .Skip(skip)
            .Take(size)
            .ToListAsync(cancellationToken);
    }

    public async Task<Quote?> GetAsync(int id, CancellationToken cancellationToken)
    {
        // Custom span around the lookup: the EF Core SQL span nests inside it, and it
        // records whether the quote was found. Tags hold the ID and outcome only.
        using Activity? activity = QuotesTelemetry.ActivitySource.StartActivity("QuoteRepository.GetById");
        activity?.SetTag("quote.id", id);

        long started = Stopwatch.GetTimestamp();
        var quote = await db.Quotes
            .AsNoTracking()
            .SingleOrDefaultAsync(quote => quote.Id == id, cancellationToken);
        double elapsedMs = Stopwatch.GetElapsedTime(started).TotalMilliseconds;

        activity?.SetTag("quote.found", quote is not null);

        if (quote is null)
        {
            logger.LogInformation("No quote {QuoteId} in the database ({ElapsedMs:0.0} ms)", id, elapsedMs);
        }
        else
        {
            logger.LogInformation("Loaded quote {QuoteId} in {ElapsedMs:0.0} ms", id, elapsedMs);
        }

        return quote;
    }

    public async Task<Quote> AddAsync(Quote quote, CancellationToken cancellationToken)
    {
        db.Quotes.Add(quote);
        await db.SaveChangesAsync(cancellationToken);

        logger.LogInformation("Created quote {QuoteId}", quote.Id);
        return quote;
    }

    public async Task<bool> DeleteAsync(int id, CancellationToken cancellationToken)
    {
        int deleted = await db.Quotes
            .Where(quote => quote.Id == id)
            .ExecuteDeleteAsync(cancellationToken);

        if (deleted == 0)
        {
            return false;
        }

        logger.LogInformation("Deleted quote {QuoteId}", id);
        return true;
    }
}