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
        long started = Stopwatch.GetTimestamp();
        var quote = await db.Quotes
            .AsNoTracking()
            .SingleOrDefaultAsync(quote => quote.Id == id, cancellationToken);
        double elapsedMs = Stopwatch.GetElapsedTime(started).TotalMilliseconds;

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