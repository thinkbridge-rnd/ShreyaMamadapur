namespace QuotesApi;

public static class QuoteEndpoints
{
    public static RouteGroupBuilder MapQuoteEndpoints(this WebApplication app)
    {
        var quotes = app.MapGroup("/api/quotes");

        quotes.MapGet("", ListAsync);
        quotes.MapPost("", CreateAsync);
        quotes.MapGet("/{id:int}", GetAsync);
        quotes.MapDelete("/{id:int}", DeleteAsync);

        return quotes;
    }

    private static async Task<IResult> ListAsync(
        int? page, int? size, IQuoteRepository repository,
        CancellationToken cancellationToken)
    {
        int pageNumber = page ?? 1;
        int pageSize = size ?? 10;
        var errors = new Dictionary<string, string[]>();

        if (pageNumber < 1)
        {
            errors["page"] = ["Page must be at least 1."];
        }

        if (pageSize < 1 || pageSize > 100)
        {
            errors["size"] = ["Size must be between 1 and 100."];
        }

        if (errors.Count > 0)
        {
            return Results.ValidationProblem(errors);
        }

        long offset = ((long)pageNumber - 1) * pageSize;
        if (offset > int.MaxValue)
        {
            return Results.ValidationProblem(new Dictionary<string, string[]>
            {
                ["page"] = ["Page is too large for this page size."]
            });
        }

        var quotes = await repository.ListAsync((int)offset, pageSize, cancellationToken);
        return Results.Ok(quotes);
    }

    private static async Task<IResult> CreateAsync(
        CreateQuoteRequest request, IQuoteRepository repository,
        CancellationToken cancellationToken)
    {
        var result = Quote.Create(request.Author, request.Text);

        if (!result.IsSuccess)
        {
            // Domain errors become the same 400 validation response as before.
            return Results.ValidationProblem(result.Errors
                .GroupBy(error => error.Field)
                .ToDictionary(
                    group => group.Key,
                    group => group.Select(error => error.Message).ToArray()));
        }

        var saved = await repository.AddAsync(result.Quote!, cancellationToken);
        return Results.Created($"/api/quotes/{saved.Id}", saved);
    }

    private static async Task<IResult> GetAsync(
        int id, IQuoteRepository repository, CancellationToken cancellationToken)
    {
        var quote = await repository.GetAsync(id, cancellationToken);

        return quote is null
            ? Results.NotFound()
            : Results.Ok(quote);
    }

    private static async Task<IResult> DeleteAsync(
        int id, IQuoteRepository repository, CancellationToken cancellationToken)
    {
        bool deleted = await repository.DeleteAsync(id, cancellationToken);

        return deleted
            ? Results.NoContent()
            : Results.NotFound();
    }

    public sealed record CreateQuoteRequest(string? Author, string? Text);
}