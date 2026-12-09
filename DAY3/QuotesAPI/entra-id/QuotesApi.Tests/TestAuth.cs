using System.Net.Http.Headers;
using System.Security.Cryptography;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using QuotesApi;

// Test-only auth settings: a fresh random signing key per test host, never a stored
// one, and made-up Entra tenant and client IDs (no real tenant is contacted).
public static class TestAuth
{
    public const string EntraTenantId = "11111111-1111-1111-1111-111111111111";
    public const string EntraClientId = "22222222-2222-2222-2222-222222222222";

    public static IWebHostBuilder UseTestAuthSettings(this IWebHostBuilder builder) =>
        builder
            .UseSetting("Jwt:SigningKey", Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)))
            .UseSetting("EntraId:TenantId", EntraTenantId)
            .UseSetting("EntraId:ClientId", EntraClientId);

    // Signs a token with the app's JWT settings and attaches it to the client. Uses the
    // real clock, because a test may replace IClock with a fixed time in the past.
    public static HttpClient CreateAuthorizedClient(this WebApplicationFactory<Program> factory)
    {
        var client = factory.CreateClient();
        var tokens = new TokenService(
                factory.Services.GetRequiredService<IOptions<JwtOptions>>(), new SystemClock())
            .CreateTokens(new User("tester@example.com", "not-a-real-hash"));
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", tokens.AccessToken);
        return client;
    }
}
