namespace QuotesApi;

public sealed record CollectionItem(int QuoteId, DateTimeOffset AddedAt)
{
    public int QuoteId { get; } = QuoteId;
    public DateTimeOffset AddedAt { get; } = AddedAt;
}