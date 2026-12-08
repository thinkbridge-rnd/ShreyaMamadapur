using System.Net.Http.Headers;
using System.Security.Cryptography;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using QuotesApi;

// Test-only JWT setup: a fresh random signing key per test host, never a stored one.
public static class TestAuth
{
    public static IWebHostBuilder UseRandomJwtKey(this IWebHostBuilder builder) =>
        builder.UseSetting("Jwt:SigningKey",
            Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)));

    // Signs a token with the app's JWT settings and attaches it to the client. Uses the
    // real clock, because a test may replace IClock with a fixed time in the past.
    public static HttpClient CreateAuthorizedClient(this WebApplicationFactory<Program> factory)
    {
        var client = factory.CreateClient();
        string accessToken = new TokenService(
                factory.Services.GetRequiredService<IOptions<JwtOptions>>(), new SystemClock())
            .CreateAccessToken(new User("tester@example.com", "not-a-real-hash"));
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", accessToken);
        return client;
    }
}
