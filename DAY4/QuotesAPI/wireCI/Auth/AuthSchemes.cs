namespace QuotesApi;

public static class AuthSchemes
{
    // Default scheme: a policy scheme that forwards to one of the handlers below.
    public const string Selector = "Bearer";

    // Tokens this API issues itself at POST /api/auth/login.
    public const string Internal = "InternalJwt";

    // Access tokens issued by Microsoft Entra ID for this API.
    public const string Entra = "EntraId";
}

public static class AuthPolicies
{
    // Only users signed in with this API's own tokens (quote writes).
    public const string InternalUser = "InternalUser";

    // Entra users whose token carries the access_as_user scope.
    public const string EntraAccessAsUser = "EntraAccessAsUser";

    // The token carries scope=quotes.write. Required to create quotes and to change collections.
    public const string CanEditQuotes = "can-edit-quotes";

    // Resource-based: the signed-in user must own the quote (see QuoteOwnerAuthorizationHandler).
    public const string CanDeleteOwnQuotes = "can-delete-own-quotes";

    // Resource-based: the signed-in user must own the collection (see CollectionOwnerAuthorizationHandler).
    public const string CanEditOwnCollections = "can-edit-own-collections";
}
