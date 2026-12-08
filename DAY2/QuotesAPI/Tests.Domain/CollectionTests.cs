using FluentAssertions;
using QuotesApi;

public sealed class CollectionTests
{
    private static readonly DateTimeOffset AddedAt =
        new(2026, 1, 15, 9, 30, 0, TimeSpan.Zero);

    [Fact]
    public void EmptyNameThrows()
    {
        Action create = () => new Collection("", "shreya");

        create.Should().Throw<CollectionRuleException>()
            .WithMessage("Collection name must be between 3 and 80 characters.");
    }

    [Fact]
    public void NameOf81CharactersThrows()
    {
        Action create = () => new Collection(new string('a', 81), "shreya");

        create.Should().Throw<CollectionRuleException>()
            .WithMessage("Collection name must be between 3 and 80 characters.");
    }

    [Fact]
    public void Adding51stUniqueQuoteThrows()
    {
        var collection = new Collection("Favorites", "shreya");
        for (int quoteId = 1; quoteId <= 50; quoteId++)
        {
            collection.AddItem(quoteId, AddedAt);
        }

        Action add = () => collection.AddItem(51, AddedAt);

        add.Should().Throw<CollectionRuleException>()
            .WithMessage("A collection can contain at most 50 quotes.");
    }

    [Fact]
    public void AddingSameQuoteTwiceThrows()
    {
        var collection = new Collection("Favorites", "shreya");
        collection.AddItem(7, AddedAt);

        Action add = () => collection.AddItem(7, AddedAt);

        add.Should().Throw<CollectionRuleException>()
            .WithMessage("Quote 7 is already in this collection.");
    }

    [Fact]
    public void RemovingMissingItemThrows()
    {
        var collection = new Collection("Favorites", "shreya");

        Action remove = () => collection.RemoveItem(7);

        remove.Should().Throw<CollectionItemNotFoundException>()
            .WithMessage("Quote 7 is not in this collection.")
            .Which.QuoteId.Should().Be(7);
    }

    [Fact]
    public void AddingThenRemovingItemLeavesZeroItems()
    {
        var collection = new Collection("Favorites", "shreya");
        collection.AddItem(7, AddedAt);

        collection.RemoveItem(7);

        collection.Items.Should().BeEmpty();
    }
}
