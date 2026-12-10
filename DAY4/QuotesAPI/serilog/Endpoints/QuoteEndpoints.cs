using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;

namespace QuotesApi;

public static class QuoteEndpoints
{
    public static RouteGroupBuilder MapQuoteEndpoints(this WebApplication app)
    {
        var quotes = app.MapGroup("/api/quotes");

        quotes.MapGet("", ListAsync);
        quotes.MapPost("", CreateAsync).RequireAuthorization(AuthPolicies.InternalUser, AuthPolicies.CanEditQuotes);
        quotes.MapGet("/{id:int}", GetAsync);
        quotes.MapDelete("/{id:int}", DeleteAsync).RequireAuthorization(AuthPolicies.InternalUser);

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
        CreateQuoteRequest request, ClaimsPrincipal user, IQuoteRepository repository,
        HttpResponse response, CancellationToken cancellationToken)
    {
        // The internal-user policy has already run; its tokens always carry a numeric "sub".
        if (!UserClaims.TryGetUserId(user, out int ownerId))
        {
            return Results.Forbid();
        }

        var created = Quote.Create(request.Author, request.Text, ownerId);
        if (!created.IsSuccess)
        {
            return Results.ValidationProblem(created.Errors);
        }

        var saved = await repository.AddAsync(created.Quote!, cancellationToken);

        // The exercise expects 200 OK; the Location header still points to the new quote.
        response.Headers.Location = $"/api/quotes/{saved.Id}";
        return Results.Ok(saved);
    }

    private static async Task<IResult> GetAsync(
        int id, IQuoteRepository repository, ILoggerFactory loggerFactory,
        CancellationToken cancellationToken)
    {
        // Logs the quote ID only: never the quote text, author or owner.
        var logger = loggerFactory.CreateLogger(typeof(QuoteEndpoints).FullName!);
        logger.LogInformation("Fetching quote {QuoteId}", id);

        var quote = await repository.GetAsync(id, cancellationToken);
        if (quote is null)
        {
            logger.LogInformation("Quote {QuoteId} not found, returning {StatusCode}",
                id, StatusCodes.Status404NotFound);
            return Results.NotFound();
        }

        logger.LogInformation("Returning quote {QuoteId} with {StatusCode}",
            quote.Id, StatusCodes.Status200OK);
        return Results.Ok(quote);
    }

    private static async Task<IResult> DeleteAsync(
        int id, ClaimsPrincipal user, IQuoteRepository repository,
        IAuthorizationService authorization, CancellationToken cancellationToken)
    {
        var quote = await repository.GetAsync(id, cancellationToken);
        if (quote is null)
        {
            return Results.NotFound();
        }

        // Resource-based check: only the quote's owner may delete it.
        var result = await authorization.AuthorizeAsync(user, quote, AuthPolicies.CanDeleteOwnQuotes);
        if (!result.Succeeded)
        {
            return Results.Forbid();
        }

        bool deleted = await repository.DeleteAsync(id, cancellationToken);

        return deleted
            ? Results.NoContent()
            : Results.NotFound();
    }

    public sealed record CreateQuoteRequest(string? Author, string? Text);
}