using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.IdentityModel.JsonWebTokens;

namespace QuotesApi;

// Requirement behind the "can-delete-own-quotes" policy: the signed-in user owns the quote.
public sealed class QuoteOwnerRequirement : IAuthorizationRequirement;

// Resource-based: runs only when a Quote is passed to IAuthorizationService.AuthorizeAsync.
// Succeeds when the user's ID (the "sub" claim of an internal token) matches Quote.OwnerId.
// Quotes without an owner never match, so the requirement fails for them.
public sealed class QuoteOwnerAuthorizationHandler
    : AuthorizationHandler<QuoteOwnerRequirement, Quote>
{
    protected override Task HandleRequirementAsync(
        AuthorizationHandlerContext context, QuoteOwnerRequirement requirement, Quote resource)
    {
        if (resource.OwnerId is int ownerId
            && UserClaims.TryGetUserId(context.User, out int userId)
            && userId == ownerId)
        {
            context.Succeed(requirement);
        }

        return Task.CompletedTask;
    }
}

// Requirement behind the "can-edit-own-collections" policy: the signed-in user owns the collection.
public sealed class CollectionOwnerRequirement : IAuthorizationRequirement;

// Resource-based, like the quote handler. Collection.OwnerId holds the internal user's ID
// as a string; collections created before ownership came from the token (with a free-text
// owner such as "shreya") never match, so nobody can change them.
public sealed class CollectionOwnerAuthorizationHandler
    : AuthorizationHandler<CollectionOwnerRequirement, Collection>
{
    protected override Task HandleRequirementAsync(
        AuthorizationHandlerContext context, CollectionOwnerRequirement requirement, Collection resource)
    {
        if (UserClaims.TryGetUserId(context.User, out int userId)
            && resource.OwnerId == userId.ToString(System.Globalization.CultureInfo.InvariantCulture))
        {
            context.Succeed(requirement);
        }

        return Task.CompletedTask;
    }
}

public static class UserClaims
{
    // Internal tokens carry the user's ID in "sub". Inbound claim mapping is off,
    // so the claim keeps that name instead of becoming ClaimTypes.NameIdentifier.
    public static bool TryGetUserId(ClaimsPrincipal user, out int userId) =>
        int.TryParse(user.FindFirstValue(JwtRegisteredClaimNames.Sub), out userId);
}
