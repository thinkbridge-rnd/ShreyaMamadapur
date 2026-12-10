namespace QuotesApi;

public interface IQuoteRepository
{
    Task<List<Quote>> ListAsync(int skip, int size, CancellationToken cancellationToken);
    Task<Quote?> GetAsync(int id, CancellationToken cancellationToken);
    Task<Quote> AddAsync(Quote quote, CancellationToken cancellationToken);
    Task<bool> DeleteAsync(int id, CancellationToken cancellationToken);
}