namespace QuotesApi;

public static class CollectionEndpoints
{
    public static RouteGroupBuilder MapCollectionEndpoints(this WebApplication app)
    {
        var collections = app.MapGroup("/api/collections");

        collections.MapPost("", CreateAsync);
        collections.MapPost("/{id:int}/items", AddItemAsync);
        collections.MapDelete("/{id:int}/items/{quoteId:int}", RemoveItemAsync);

        return collections;
    }

    private static async Task<IResult> CreateAsync(
        CreateCollectionRequest request, ICollectionRepository repository,
        CancellationToken cancellationToken)
    {
        Collection collection;
        try
        {
            collection = new Collection(request.Name ?? string.Empty, request.OwnerId ?? string.Empty);
        }
        catch (CollectionRuleException ex)
        {
            return RuleViolation(ex);
        }

        await repository.AddAsync(collection, cancellationToken);
        return Results.Created($"/api/collections/{collection.Id}", collection);
    }

    private static async Task<IResult> AddItemAsync(
        int id, AddItemRequest request, CollectionItemService service,
        CancellationToken cancellationToken)
    {
        AddItemOutcome outcome;
        try
        {
            outcome = await service.AddItemAsync(id, request.QuoteId, cancellationToken);
        }
        catch (CollectionRuleException ex)
        {
            return RuleViolation(ex);
        }

        return outcome.Status switch
        {
            AddItemStatus.CollectionNotFound => Results.NotFound(),
            AddItemStatus.QuoteNotFound => Results.Problem(
                statusCode: StatusCodes.Status404NotFound,
                title: "Quote not found",
                detail: $"Quote {request.QuoteId} does not exist."),
            _ => Results.Ok(outcome.Collection)
        };
    }

    private static async Task<IResult> RemoveItemAsync(
        int id, int quoteId, ICollectionRepository repository,
        CancellationToken cancellationToken)
    {
        var collection = await repository.GetByIdAsync(id, cancellationToken);
        if (collection is null)
        {
            return Results.NotFound();
        }

        try
        {
            collection.RemoveItem(quoteId);
        }
        catch (CollectionItemNotFoundException)
        {
            return Results.NotFound();
        }

        await repository.UpdateAsync(collection, cancellationToken);
        return Results.NoContent();
    }

    // Aggregate rule violations become 400 Bad Request with a ProblemDetails body.
    private static IResult RuleViolation(CollectionRuleException ex) =>
        Results.Problem(
            statusCode: StatusCodes.Status400BadRequest,
            title: "Collection rule violated",
            detail: ex.Message);

    public sealed record CreateCollectionRequest(string? Name, string? OwnerId);

    public sealed record AddItemRequest(int QuoteId);
}
