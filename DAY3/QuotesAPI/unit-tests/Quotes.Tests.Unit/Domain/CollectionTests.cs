namespace Quotes.Tests.Unit.Domain;

public sealed class CollectionTests
{
    private const string OwnerId = "7";

    private static readonly DateTimeOffset Now =
        new(2026, 3, 1, 9, 0, 0, TimeSpan.Zero);

    [Theory]
    [InlineData(3)]
    [InlineData(40)]
    [InlineData(80)]
    public void Constructor_NameLengthWithinBounds_CreatesCollection(int length)
    {
        // Arrange
        string name = new('n', length);

        // Act
        var collection = new Collection(name, OwnerId);

        // Assert
        collection.Name.Should().Be(name);
        collection.OwnerId.Should().Be(OwnerId);
        collection.Items.Should().BeEmpty();
    }

    [Theory]
    [InlineData(0)]
    [InlineData(2)]
    [InlineData(81)]
    public void Constructor_NameLengthOutsideBounds_Throws(int length)
    {
        // Arrange
        string name = new('n', length);

        // Act
        Action act = () => _ = new Collection(name, OwnerId);

        // Assert
        act.Should().Throw<CollectionRuleException>()
            .WithMessage("Collection name must be between 3 and 80 characters.");
    }

    [Fact]
    public void Constructor_NullName_Throws()
    {
        // Arrange
        string name = null!;

        // Act
        Action act = () => _ = new Collection(name, OwnerId);

        // Assert
        act.Should().Throw<CollectionRuleException>();
    }

    [Fact]
    public void Constructor_NameShortOnlyAfterTrimming_Throws()
    {
        // Arrange: 5 characters, but only 2 once trimmed.
        const string name = "  ab ";

        // Act
        Action act = () => _ = new Collection(name, OwnerId);

        // Assert
        act.Should().Throw<CollectionRuleException>();
    }

    [Fact]
    public void Constructor_NameAndOwnerWithWhitespace_StoresTrimmedValues()
    {
        // Arrange
        const string name = "  Favourites  ";
        const string owner = " 7 ";

        // Act
        var collection = new Collection(name, owner);

        // Assert
        collection.Name.Should().Be("Favourites");
        collection.OwnerId.Should().Be("7");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Constructor_MissingOwner_Throws(string? owner)
    {
        // Arrange
        const string name = "Favourites";

        // Act
        Action act = () => _ = new Collection(name, owner!);

        // Assert
        act.Should().Throw<CollectionRuleException>()
            .WithMessage("Collection owner is required.");
    }

    [Fact]
    public void AddItem_NewQuote_AddsItemWithTimestamp()
    {
        // Arrange
        var collection = new Collection("Favourites", OwnerId);

        // Act
        collection.AddItem(5, Now);

        // Assert
        collection.Items.Should().ContainSingle()
            .Which.Should().Be(new CollectionItem(5, Now));
    }

    [Fact]
    public void AddItem_QuoteAlreadyInCollection_Throws()
    {
        // Arrange
        var collection = new Collection("Favourites", OwnerId);
        collection.AddItem(5, Now);

        // Act
        Action act = () => collection.AddItem(5, Now.AddMinutes(1));

        // Assert
        act.Should().Throw<CollectionRuleException>()
            .WithMessage("Quote 5 is already in this collection.");
        collection.Items.Should().ContainSingle();
    }

    [Fact]
    public void AddItem_UpToMaxItems_AcceptsTheLastAllowedItem()
    {
        // Arrange
        var collection = new Collection("Favourites", OwnerId);
        for (int quoteId = 1; quoteId < Collection.MaxItems; quoteId++)
        {
            collection.AddItem(quoteId, Now);
        }

        // Act
        collection.AddItem(Collection.MaxItems, Now);

        // Assert
        collection.Items.Should().HaveCount(Collection.MaxItems);
    }

    [Fact]
    public void AddItem_CollectionFull_Throws()
    {
        // Arrange
        var collection = new Collection("Favourites", OwnerId);
        for (int quoteId = 1; quoteId <= Collection.MaxItems; quoteId++)
        {
            collection.AddItem(quoteId, Now);
        }

        // Act
        Action act = () => collection.AddItem(Collection.MaxItems + 1, Now);

        // Assert
        act.Should().Throw<CollectionRuleException>()
            .WithMessage("A collection can contain at most 50 quotes.");
        collection.Items.Should().HaveCount(Collection.MaxItems);
    }

    [Fact]
    public void RemoveItem_QuoteInCollection_RemovesAndReturnsTrue()
    {
        // Arrange
        var collection = new Collection("Favourites", OwnerId);
        collection.AddItem(5, Now);
        collection.AddItem(6, Now);

        // Act
        bool removed = collection.RemoveItem(5);

        // Assert
        removed.Should().BeTrue();
        collection.Items.Select(item => item.QuoteId).Should().Equal(6);
    }

    [Fact]
    public void RemoveItem_QuoteNotInCollection_ReturnsFalse()
    {
        // Arrange
        var collection = new Collection("Favourites", OwnerId);
        collection.AddItem(5, Now);

        // Act
        bool removed = collection.RemoveItem(99);

        // Assert
        removed.Should().BeFalse();
        collection.Items.Should().ContainSingle();
    }
}
