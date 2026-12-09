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
}
