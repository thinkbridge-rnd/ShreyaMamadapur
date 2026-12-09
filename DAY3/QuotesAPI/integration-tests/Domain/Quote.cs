using System.Text.Json.Serialization;

namespace QuotesApi;

public sealed class Quote
{
    public int Id { get; set; }
    public required string Author { get; set; }
    public required string Text { get; set; }

    // ID of the internal user who created the quote. Null for quotes created before
    // ownership was tracked; nobody owns those, so the ownership policy denies deleting them.
    // Kept out of API responses so public quote reads don't expose user IDs.
    [JsonIgnore]
    public int? OwnerId { get; set; }

    // Validates and builds a new quote. Author and text are required (not null, empty or
    // whitespace) and are stored trimmed. Errors are keyed by request field name, ready
    // for a validation problem response.
    public static QuoteCreateResult Create(string? author, string? text, int ownerId)
    {
        var errors = new Dictionary<string, string[]>();

        if (string.IsNullOrWhiteSpace(author))
        {
            errors["author"] = ["Author is required."];
        }

        if (string.IsNullOrWhiteSpace(text))
        {
            errors["text"] = ["Quote text is required."];
        }

        if (errors.Count > 0)
        {
            return new QuoteCreateResult(null, errors);
        }

        var quote = new Quote
        {
            Author = author!.Trim(),
            Text = text!.Trim(),
            OwnerId = ownerId
        };

        return new QuoteCreateResult(quote, errors);
    }
}

public sealed record QuoteCreateResult(Quote? Quote, Dictionary<string, string[]> Errors)
{
    public bool IsSuccess => Quote is not null;
}
