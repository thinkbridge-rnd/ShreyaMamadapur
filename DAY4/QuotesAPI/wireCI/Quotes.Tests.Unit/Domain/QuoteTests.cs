namespace Quotes.Tests.Unit.Domain;

public sealed class QuoteTests
{
    private const int OwnerId = 42;

    [Fact]
    public void Create_ValidAuthorAndText_ReturnsQuoteWithOwner()
    {
        // Arrange
        const string author = "Ada Lovelace";
        const string text = "That brain of mine is something more than merely mortal.";

        // Act
        var result = Quote.Create(author, text, OwnerId);

        // Assert
        result.IsSuccess.Should().BeTrue();
        result.Errors.Should().BeEmpty();
        result.Quote.Should().NotBeNull();
        result.Quote!.Author.Should().Be(author);
        result.Quote.Text.Should().Be(text);
        result.Quote.OwnerId.Should().Be(OwnerId);
        result.Quote.Id.Should().Be(0, "the database assigns the ID on save");
    }

    [Fact]
    public void Create_AuthorAndTextWithSurroundingWhitespace_StoresTrimmedValues()
    {
        // Arrange
        const string author = "  Grace Hopper\t";
        const string text = "\n It's easier to ask forgiveness than it is to get permission.  ";

        // Act
        var result = Quote.Create(author, text, OwnerId);

        // Assert
        result.IsSuccess.Should().BeTrue();
        result.Quote!.Author.Should().Be("Grace Hopper");
        result.Quote.Text.Should().Be("It's easier to ask forgiveness than it is to get permission.");
    }

    [Fact]
    public void Create_SingleCharacterAuthorAndText_IsAccepted()
    {
        // Arrange
        const string author = "A";
        const string text = "B";

        // Act
        var result = Quote.Create(author, text, OwnerId);

        // Assert
        result.IsSuccess.Should().BeTrue();
        result.Quote!.Author.Should().Be("A");
        result.Quote.Text.Should().Be("B");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("\t\r\n")]
    public void Create_MissingAuthor_FailsWithAuthorErrorOnly(string? author)
    {
        // Arrange
        const string text = "Valid text";

        // Act
        var result = Quote.Create(author, text, OwnerId);

        // Assert
        result.IsSuccess.Should().BeFalse();
        result.Quote.Should().BeNull();
        result.Errors.Should().ContainSingle()
            .Which.Should().BeEquivalentTo(
                new KeyValuePair<string, string[]>("author", ["Author is required."]));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("\t\r\n")]
    public void Create_MissingText_FailsWithTextErrorOnly(string? text)
    {
        // Arrange
        const string author = "Valid author";

        // Act
        var result = Quote.Create(author, text, OwnerId);

        // Assert
        result.IsSuccess.Should().BeFalse();
        result.Quote.Should().BeNull();
        result.Errors.Should().ContainSingle()
            .Which.Should().BeEquivalentTo(
                new KeyValuePair<string, string[]>("text", ["Quote text is required."]));
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData("", " ")]
    [InlineData("  ", null)]
    public void Create_MissingAuthorAndText_ReportsBothErrors(string? author, string? text)
    {
        // Arrange
        // (inputs come from InlineData)

        // Act
        var result = Quote.Create(author, text, OwnerId);

        // Assert
        result.IsSuccess.Should().BeFalse();
        result.Quote.Should().BeNull();
        result.Errors.Should().HaveCount(2);
        result.Errors["author"].Should().Equal("Author is required.");
        result.Errors["text"].Should().Equal("Quote text is required.");
    }
}
