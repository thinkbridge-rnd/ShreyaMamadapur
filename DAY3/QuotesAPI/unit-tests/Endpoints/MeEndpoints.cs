using System.Security.Claims;

namespace QuotesApi;

public static class MeEndpoints
{
    // GET /api/me: shows who signed in. Needs an Entra ID token with the
    // access_as_user scope; this API's own tokens get 403.
    public static RouteHandlerBuilder MapMeEndpoints(this WebApplication app) =>
        app.MapGet("/api/me", GetMe)
            .RequireAuthorization(AuthPolicies.EntraAccessAsUser);

    private static IResult GetMe(ClaimsPrincipal user) =>
        Results.Ok(new
        {
            authenticatedBy = "entra-id",
            name = user.FindFirstValue("name"),
            preferredUsername = user.FindFirstValue("preferred_username"),
            objectId = user.FindFirstValue("oid"),
            tenantId = user.FindFirstValue("tid"),
            scopes = user.FindFirstValue("scp")
        });
}
