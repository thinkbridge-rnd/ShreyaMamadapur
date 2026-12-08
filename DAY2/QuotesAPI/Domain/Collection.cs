namespace QuotesApi;

public sealed class Collection
{
    public const int MinNameLength = 3;
    public const int MaxNameLength = 80;
    public const int MaxItems = 50;

    private readonly List<CollectionItem> _items = new();

    public int Id { get; private set; }
    public string Name { get; private set; }
    public string OwnerId { get; private set; }
    public IReadOnlyList<CollectionItem> Items => _items.AsReadOnly();

    public Collection(string name, string ownerId)
    {
        string trimmedName = name?.Trim() ?? string.Empty;

        if (trimmedName.Length < MinNameLength || trimmedName.Length > MaxNameLength)
        {
            throw new CollectionRuleException(
                $"Collection name must be between {MinNameLength} and {MaxNameLength} characters.");
        }

        if (string.IsNullOrWhiteSpace(ownerId))
        {
            throw new CollectionRuleException("Collection owner is required.");
        }

        Name = trimmedName;
        OwnerId = ownerId.Trim();
    }

    public void AddItem(int quoteId, DateTimeOffset addedAt)
    {
        if (_items.Any(item => item.QuoteId == quoteId))
        {
            throw new CollectionRuleException(
                $"Quote {quoteId} is already in this collection.");
        }

        if (_items.Count >= MaxItems)
        {
            throw new CollectionRuleException(
                $"A collection can contain at most {MaxItems} quotes.");
        }

        _items.Add(new CollectionItem(quoteId, addedAt));
    }

    public void RemoveItem(int quoteId)
    {
        if (_items.RemoveAll(item => item.QuoteId == quoteId) == 0)
        {
            throw new CollectionItemNotFoundException(quoteId);
        }
    }
}
