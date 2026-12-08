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

    public Task<Quote?> GetAsync(int id, CancellationToken cancellationToken)
    {
        return db.Quotes
            .AsNoTracking()
            .SingleOrDefaultAsync(quote => quote.Id == id, cancellationToken);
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
        // The query filter skips quotes that are already deleted, so they return false.
        var quote = await db.Quotes
            .SingleOrDefaultAsync(quote => quote.Id == id, cancellationToken);

        if (quote is null)
        {
            return false;
        }

        quote.Delete();
        await db.SaveChangesAsync(cancellationToken);

        logger.LogInformation("Soft-deleted quote {QuoteId}", id);
        return true;
    }
}