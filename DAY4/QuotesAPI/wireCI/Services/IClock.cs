namespace QuotesApi;

public interface IClock
{
    DateTimeOffset UtcNow { get; }
}
