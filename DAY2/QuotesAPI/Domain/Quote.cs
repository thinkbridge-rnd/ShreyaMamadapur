namespace QuotesApi;

public sealed class Quote
{
    public int Id { get; set; }
    public required string Author { get; set; }
    public required string Text { get; set; }
}