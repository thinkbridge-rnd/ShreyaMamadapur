using System.Globalization;
using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;

namespace QuotesApi;

public static class CollectionEndpoints
{
    public static RouteGroupBuilder MapCollectionEndpoints(this WebApplication app)
    {
        // Every route here changes data, so all of them need an internal token with
        // scope=quotes.write. Item changes also check collection ownership in the handler.
        var collections = app.MapGroup("/api/collections")
            .RequireAuthorization(AuthPolicies.InternalUser, AuthPolicies.CanEditQuotes);

        collections.MapPost("", CreateAsync);
        collections.MapPost("/{id:int}/items", AddItemAsync);
        collections.MapDelete("/{id:int}/items/{quoteId:int}", RemoveItemAsync);

        return collections;
    }

    private static async Task<IResult> CreateAsync(
        CreateCollectionRequest request, ClaimsPrincipal user, ICollectionRepository repository,
        CancellationToken cancellationToken)
    {
        // The owner is the signed-in user, never a value from the request body.
        if (!UserClaims.TryGetUserId(user, out int userId))
        {
            return Results.Forbid();
        }

        Collection collection;
        try
        {
            collection = new Collection(
                request.Name ?? string.Empty, userId.ToString(CultureInfo.InvariantCulture));
        }
        catch (CollectionRuleException ex)
        {
            return RuleViolation(ex);
        }

        await repository.AddAsync(collection, cancellationToken);
        return Results.Created($"/api/collections/{collection.Id}", collection);
    }

    private static async Task<IResult> AddItemAsync(
        int id, AddItemRequest request, ClaimsPrincipal user, ICollectionRepository repository,
        IAuthorizationService authorization, CollectionItemService service,
        CancellationToken cancellationToken)
    {
        // Load first: the owner is in the database, so the check needs the collection.
        var collection = await repository.GetByIdAsync(id, cancellationToken);
        if (collection is null)
        {
            return Results.NotFound();
        }

        if (!(await authorization.AuthorizeAsync(user, collection, AuthPolicies.CanEditOwnCollections)).Succeeded)
        {
            return Results.Forbid();
        }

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
        int id, int quoteId, ClaimsPrincipal user, ICollectionRepository repository,
        IAuthorizationService authorization, CancellationToken cancellationToken)
    {
        var collection = await repository.GetByIdAsync(id, cancellationToken);
        if (collection is null)
        {
            return Results.NotFound();
        }

        if (!(await authorization.AuthorizeAsync(user, collection, AuthPolicies.CanEditOwnCollections)).Succeeded)
        {
            return Results.Forbid();
        }

        if (!collection.RemoveItem(quoteId))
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

    // OwnerId was removed: an "ownerId" sent by an older client is ignored.
    public sealed record CreateCollectionRequest(string? Name);

    public sealed record AddItemRequest(int QuoteId);
}
