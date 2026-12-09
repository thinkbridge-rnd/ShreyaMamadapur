using System.Net.Http.Headers;
using System.Security.Cryptography;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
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

    // A valid internal token (app's key, issuer, audience and lifetime) whose claims the
    // test controls, e.g. to leave out scope=quotes.write. It still satisfies the
    // internal-user policy, so only the scope check differs from a login token.
    public static HttpClient CreateClientWithInternalToken(
        this WebApplicationFactory<Program> factory, int userId, string? scope)
    {
        JwtOptions jwt = factory.Services.GetRequiredService<IOptions<JwtOptions>>().Value;
        DateTime now = DateTime.UtcNow;
        var claims = new Dictionary<string, object>
        {
            [JwtRegisteredClaimNames.Sub] = userId.ToString(),
            [JwtRegisteredClaimNames.Email] = "tester@example.com",
            [JwtRegisteredClaimNames.Jti] = Guid.NewGuid().ToString("N")
        };
        if (scope is not null)
        {
            claims["scope"] = scope;
        }

        string token = new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = jwt.Issuer,
            Audience = jwt.Audience,
            IssuedAt = now,
            NotBefore = now,
            Expires = now.Add(JwtOptions.AccessTokenLifetime),
            Claims = claims,
            SigningCredentials = new SigningCredentials(
                new SymmetricSecurityKey(jwt.GetKeyBytes()), SecurityAlgorithms.HmacSha256)
        });

        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }
}
