namespace QuotesApi;

// Thrown when removing a quote that is not in the collection. Kept separate from
// CollectionRuleException (400) so callers can map it to 404 Not Found.
public sealed class CollectionItemNotFoundException(int quoteId)
    : Exception($"Quote {quoteId} is not in this collection.")
{
    public int QuoteId { get; } = quoteId;
}
