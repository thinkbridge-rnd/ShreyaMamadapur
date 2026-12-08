using QuotesApi;

// Unit tests for the Quote factory: no API host, no database.
public sealed class QuoteTests
{
    [Fact]
    public void CreateReturnsQuoteWithTrimmedValues()
    {
        var result = Quote.Create("  Shreya ", " Start small. ");

        Assert.True(result.IsSuccess);
        Assert.Empty(result.Errors);
        Assert.Equal("Shreya", result.Quote!.Author);
        Assert.Equal("Start small.", result.Quote.Text);
        Assert.False(result.Quote.IsDeleted);
    }

    [Fact]
    public void CreateAcceptsMaximumLengths()
    {
        var result = Quote.Create(new string('a', 200), new string('t', 1000));

        Assert.True(result.IsSuccess);
    }

    [Fact]
    public void CreateRejectsBlankAuthorAndText()
    {
        var result = Quote.Create("   ", null);

        Assert.False(result.IsSuccess);
        Assert.Null(result.Quote);
        Assert.Equal(
            [new QuoteError("author", "Author is required."),
             new QuoteError("text", "Quote text is required.")],
            result.Errors);
    }

    [Fact]
    public void CreateRejectsAuthorOver200Characters()
    {
        var result = Quote.Create(new string('a', 201), "Start small.");

        Assert.Equal(
            new QuoteError("author", "Author must be at most 200 characters."),
            Assert.Single(result.Errors));
    }

    [Fact]
    public void CreateRejectsTextOver1000Characters()
    {
        var result = Quote.Create("Shreya", new string('t', 1001));

        Assert.Equal(
            new QuoteError("text", "Quote text must be at most 1000 characters."),
            Assert.Single(result.Errors));
    }

    [Fact]
    public void DeleteSetsSoftDeleteFlag()
    {
        var quote = Quote.Create("Shreya", "Start small.").Quote!;

        quote.Delete();

        Assert.True(quote.IsDeleted);
    }
}
