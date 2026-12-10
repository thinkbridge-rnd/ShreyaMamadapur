using System.Security.Cryptography;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Options;
using Quotes.Tests.Integration.Infrastructure;
using static Quotes.Tests.Integration.Infrastructure.ResponseAssertions;

namespace Quotes.Tests.Integration;

// The bearer-token scheme selector and the settings checks that run at startup.
public sealed class AuthConfigurationTests : IDisposable
{
    private readonly QuotesApiFactory _factory = new();

    [Theory]
    [InlineData("not-a-jwt")]          // fails CanReadToken
    [InlineData("e30.e30.c2ln")]       // header "{}" and payload "{}": readable shape, no alg
    [InlineData("YWJj.e30.c2ln")]      // header is "abc", not JSON: ReadJsonWebToken throws
    public async Task MalformedBearerToken_Returns401NotServerError(string token)
    {
        // Arrange
        var client = _factory.CreateClient(token);

        // Act
        var response = await client.PostAsJsonAsync("/api/quotes", new { author = "Shreya", text = "Start small." });

        // Assert: the selector falls back to the internal handler, which rejects the token.
        AssertBearerChallenge(response);
    }

    public static TheoryData<string, string, string> InvalidSettings => new()
    {
        { "Jwt:Issuer", "", "Jwt:Issuer and Jwt:Audience are required." },
        { "Jwt:Audience", "   ", "Jwt:Issuer and Jwt:Audience are required." },
        { "Jwt:SigningKey", "not base64!", "Jwt:SigningKey must be a base64 string" },
        { "Jwt:SigningKey", Convert.ToBase64String(RandomNumberGenerator.GetBytes(31)), "Jwt:SigningKey must be a base64 string" },
        { "EntraId:TenantId", "not-a-guid", "EntraId:TenantId and EntraId:ClientId must be set" },
        { "EntraId:ClientId", "", "EntraId:TenantId and EntraId:ClientId must be set" }
    };

    [Theory]
    [MemberData(nameof(InvalidSettings))]
    public void InvalidSetting_StopsStartupWithAClearMessage(string key, string value, string expectedMessage)
    {
        // Arrange
        using var factory = _factory.WithWebHostBuilder(builder => builder.UseSetting(key, value));

        // Act
        var exception = Record.Exception(() => factory.CreateClient());

        // Assert
        var validation = Assert.IsType<OptionsValidationException>(Unwrap(exception));
        Assert.Contains(validation.Failures, failure => failure.StartsWith(expectedMessage, StringComparison.Ordinal));
    }

    private static Exception? Unwrap(Exception? exception) =>
        exception is AggregateException { InnerExceptions.Count: 1 } aggregate
            ? Unwrap(aggregate.InnerException)
            : exception;

    public void Dispose() => _factory.Dispose();
}
