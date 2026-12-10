namespace QuotesApi;

// Bound from the "EntraId" configuration section: the Microsoft Entra tenant and
// the app registration that represents this API.
public sealed class EntraIdOptions
{
    public const string SectionName = "EntraId";
    public const string AccessAsUserScope = "access_as_user";

    public string TenantId { get; set; } = string.Empty;

    // Application (client) ID of the API's app registration; used as the audience.
    public string ClientId { get; set; } = string.Empty;

    // The tenant's v2.0 endpoint. For v2.0 access tokens it is also the issuer.
    public string Authority => $"https://login.microsoftonline.com/{TenantId}/v2.0";

    public string Issuer => Authority;
}
