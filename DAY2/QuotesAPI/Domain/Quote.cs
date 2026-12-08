using System.Text.Json.Serialization;

namespace QuotesApi;

public sealed class Quote
{
    public const int MaxAuthorLength = 200;
    public const int MaxTextLength = 1000;

    // Used by Create and by EF Core when loading rows; callers go through Create.
    private Quote(string author, string text)
    {
        Author = author;
        Text = text;
    }

    public int Id { get; private set; }
    public string Author { get; private set; }

    // No method changes the text, so it is fixed once the quote is created.
    public string Text { get; private set; }

    // Soft-delete flag. Ordinary reads hide deleted quotes (see QuotesDbContext).
    [JsonIgnore]
    public bool IsDeleted { get; private set; }

    public static QuoteCreateResult Create(string? author, string? text)
    {
        string trimmedAuthor = author?.Trim() ?? string.Empty;
        string trimmedText = text?.Trim() ?? string.Empty;
        var errors = new List<QuoteError>();

        if (trimmedAuthor.Length == 0)
        {
            errors.Add(new QuoteError("author", "Author is required."));
        }
        else if (trimmedAuthor.Length > MaxAuthorLength)
        {
            errors.Add(new QuoteError(
                "author", $"Author must be at most {MaxAuthorLength} characters."));
        }

        if (trimmedText.Length == 0)
        {
            errors.Add(new QuoteError("text", "Quote text is required."));
        }
        else if (trimmedText.Length > MaxTextLength)
        {
            errors.Add(new QuoteError(
                "text", $"Quote text must be at most {MaxTextLength} characters."));
        }

        return errors.Count > 0
            ? QuoteCreateResult.Failure(errors)
            : QuoteCreateResult.Success(new Quote(trimmedAuthor, trimmedText));
    }

    public void Delete() => IsDeleted = true;
}

public sealed record QuoteError(string Field, string Message);

// Either a valid Quote or the domain errors that prevented creating one.
public sealed class QuoteCreateResult
{
    private QuoteCreateResult(Quote? quote, IReadOnlyList<QuoteError> errors)
    {
        Quote = quote;
        Errors = errors;
    }

    public Quote? Quote { get; }
    public IReadOnlyList<QuoteError> Errors { get; }
    public bool IsSuccess => Quote is not null;

    public static QuoteCreateResult Success(Quote quote) => new(quote, []);

    public static QuoteCreateResult Failure(IReadOnlyList<QuoteError> errors) => new(null, errors);
}
