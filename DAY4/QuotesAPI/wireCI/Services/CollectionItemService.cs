namespace QuotesApi;

public enum AddItemStatus
{
    Added,
    CollectionNotFound,
    QuoteNotFound
}

public sealed record AddItemOutcome(AddItemStatus Status, Collection? Collection = null);

public sealed class CollectionItemService(
    ICollectionRepository collections,
    IQuoteRepository quotes,
    IClock clock)
{
    // Throws CollectionRuleException when an aggregate rule is violated.
    public async Task<AddItemOutcome> AddItemAsync(
        int collectionId, int quoteId, CancellationToken cancellationToken)
    {
        var collection = await collections.GetByIdAsync(collectionId, cancellationToken);
        if (collection is null)
        {
            return new AddItemOutcome(AddItemStatus.CollectionNotFound);
        }

        if (await quotes.GetAsync(quoteId, cancellationToken) is null)
        {
            return new AddItemOutcome(AddItemStatus.QuoteNotFound);
        }

        collection.AddItem(quoteId, clock.UtcNow);

        await collections.UpdateAsync(collection, cancellationToken);
        return new AddItemOutcome(AddItemStatus.Added, collection);
    }
}
