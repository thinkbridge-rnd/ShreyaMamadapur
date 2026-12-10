namespace Quotes.Tests.Unit.Services;

public sealed class CollectionItemServiceTests
{
    private const int CollectionId = 3;
    private const int QuoteId = 11;

    private static readonly DateTimeOffset FixedNow =
        new(2026, 3, 1, 9, 30, 15, TimeSpan.Zero);

    private readonly ICollectionRepository _collections = Substitute.For<ICollectionRepository>();
    private readonly IQuoteRepository _quotes = Substitute.For<IQuoteRepository>();
    private readonly IClock _clock = Substitute.For<IClock>();
    private readonly CollectionItemService _service;

    public CollectionItemServiceTests()
    {
        _clock.UtcNow.Returns(FixedNow);
        _service = new CollectionItemService(_collections, _quotes, _clock);
    }

    private static Quote ExistingQuote() => new() { Id = QuoteId, Author = "A", Text = "T", OwnerId = 7 };

    [Fact]
    public async Task AddItemAsync_CollectionAndQuoteExist_AddsItemStampedWithClockTimeAndSaves()
    {
        // Arrange
        var collection = new Collection("Favourites", "7");
        _collections.GetByIdAsync(CollectionId, Arg.Any<CancellationToken>()).Returns(collection);
        _quotes.GetAsync(QuoteId, Arg.Any<CancellationToken>()).Returns(ExistingQuote());

        // Act
        var outcome = await _service.AddItemAsync(CollectionId, QuoteId, CancellationToken.None);

        // Assert
        outcome.Status.Should().Be(AddItemStatus.Added);
        outcome.Collection.Should().BeSameAs(collection);
        collection.Items.Should().ContainSingle()
            .Which.Should().Be(new CollectionItem(QuoteId, FixedNow));
        await _collections.Received(1).UpdateAsync(collection, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task AddItemAsync_CollectionMissing_ReturnsCollectionNotFoundWithoutLookingUpQuote()
    {
        // Arrange
        _collections.GetByIdAsync(CollectionId, Arg.Any<CancellationToken>()).Returns((Collection?)null);

        // Act
        var outcome = await _service.AddItemAsync(CollectionId, QuoteId, CancellationToken.None);

        // Assert
        outcome.Should().Be(new AddItemOutcome(AddItemStatus.CollectionNotFound));
        await _quotes.DidNotReceiveWithAnyArgs().GetAsync(default, default);
        await _collections.DidNotReceiveWithAnyArgs().UpdateAsync(default!, default);
    }

    [Fact]
    public async Task AddItemAsync_QuoteMissing_ReturnsQuoteNotFoundAndDoesNotSave()
    {
        // Arrange
        var collection = new Collection("Favourites", "7");
        _collections.GetByIdAsync(CollectionId, Arg.Any<CancellationToken>()).Returns(collection);
        _quotes.GetAsync(QuoteId, Arg.Any<CancellationToken>()).Returns((Quote?)null);

        // Act
        var outcome = await _service.AddItemAsync(CollectionId, QuoteId, CancellationToken.None);

        // Assert
        outcome.Should().Be(new AddItemOutcome(AddItemStatus.QuoteNotFound));
        collection.Items.Should().BeEmpty();
        await _collections.DidNotReceiveWithAnyArgs().UpdateAsync(default!, default);
    }

    [Fact]
    public async Task AddItemAsync_QuoteAlreadyInCollection_ThrowsAndDoesNotSave()
    {
        // Arrange
        var collection = new Collection("Favourites", "7");
        var earlier = FixedNow.AddDays(-1);
        collection.AddItem(QuoteId, earlier);
        _collections.GetByIdAsync(CollectionId, Arg.Any<CancellationToken>()).Returns(collection);
        _quotes.GetAsync(QuoteId, Arg.Any<CancellationToken>()).Returns(ExistingQuote());

        // Act
        Func<Task> act = () => _service.AddItemAsync(CollectionId, QuoteId, CancellationToken.None);

        // Assert
        await act.Should().ThrowAsync<CollectionRuleException>();
        collection.Items.Should().ContainSingle().Which.AddedAt.Should().Be(earlier);
        await _collections.DidNotReceiveWithAnyArgs().UpdateAsync(default!, default);
    }

    [Fact]
    public async Task AddItemAsync_ClockMovesBetweenCalls_EachItemGetsTheTimeOfItsOwnCall()
    {
        // Arrange
        var collection = new Collection("Favourites", "7");
        var later = FixedNow.AddSeconds(1);
        _clock.UtcNow.Returns(FixedNow, later);
        _collections.GetByIdAsync(CollectionId, Arg.Any<CancellationToken>()).Returns(collection);
        _quotes.GetAsync(Arg.Any<int>(), Arg.Any<CancellationToken>()).Returns(ExistingQuote());

        // Act
        await _service.AddItemAsync(CollectionId, 1, CancellationToken.None);
        await _service.AddItemAsync(CollectionId, 2, CancellationToken.None);

        // Assert
        collection.Items.Should().Equal(
            new CollectionItem(1, FixedNow),
            new CollectionItem(2, later));
    }

    [Fact]
    public async Task AddItemAsync_CancellationToken_IsPassedToRepositories()
    {
        // Arrange
        using var cts = new CancellationTokenSource();
        var collection = new Collection("Favourites", "7");
        _collections.GetByIdAsync(CollectionId, cts.Token).Returns(collection);
        _quotes.GetAsync(QuoteId, cts.Token).Returns(ExistingQuote());

        // Act
        var outcome = await _service.AddItemAsync(CollectionId, QuoteId, cts.Token);

        // Assert
        outcome.Status.Should().Be(AddItemStatus.Added);
        await _collections.Received(1).UpdateAsync(collection, cts.Token);
    }
}
