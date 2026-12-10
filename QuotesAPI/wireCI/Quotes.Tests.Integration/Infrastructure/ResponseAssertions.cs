using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace Quotes.Tests.Integration.Infrastructure;

public static class ResponseAssertions
{
    private const string ProblemJson = "application/problem+json";

    // 400 from Results.ValidationProblem: a ProblemDetails body with an "errors" map.
    public static async Task<HttpValidationProblemDetails> AssertValidationProblemAsync(
        HttpResponseMessage response, params string[] expectedErrorKeys)
    {
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(ProblemJson, response.Content.Headers.ContentType?.MediaType);

        var problem = await response.Content.ReadFromJsonAsync<HttpValidationProblemDetails>();
        Assert.NotNull(problem);
        Assert.Equal(400, problem.Status);
        Assert.Equal("One or more validation errors occurred.", problem.Title);
        Assert.Equal("https://tools.ietf.org/html/rfc9110#section-15.5.1", problem.Type);
        Assert.Equal(expectedErrorKeys.Order(), problem.Errors.Keys.Order());
        return problem;
    }

    // Any other ProblemDetails response (Results.Problem).
    public static async Task<ProblemDetails> AssertProblemAsync(
        HttpResponseMessage response, HttpStatusCode status, string title)
    {
        Assert.Equal(status, response.StatusCode);
        Assert.Equal(ProblemJson, response.Content.Headers.ContentType?.MediaType);

        var problem = await response.Content.ReadFromJsonAsync<ProblemDetails>();
        Assert.NotNull(problem);
        Assert.Equal((int)status, problem.Status);
        Assert.Equal(title, problem.Title);
        return problem;
    }

    // The JWT bearer handler's challenge: 401 with a Bearer WWW-Authenticate header.
    public static void AssertBearerChallenge(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal("Bearer", Assert.Single(response.Headers.WwwAuthenticate).Scheme);
    }
}

// Response shapes, declared here so the tests read the JSON the API actually sends.
public sealed record QuoteDto(int Id, string Author, string Text);

public sealed record CollectionDto(int Id, string Name, string OwnerId, List<CollectionItemDto> Items);

public sealed record CollectionItemDto(int QuoteId, DateTimeOffset AddedAt);

public sealed record TokenDto(
    [property: JsonPropertyName("access_token")] string AccessToken,
    [property: JsonPropertyName("refresh_token")] string RefreshToken,
    [property: JsonPropertyName("expires_in")] int ExpiresIn);

public sealed record MeDto(
    string AuthenticatedBy, string? Name, string? PreferredUsername,
    string? ObjectId, string? TenantId, string? Scopes);
