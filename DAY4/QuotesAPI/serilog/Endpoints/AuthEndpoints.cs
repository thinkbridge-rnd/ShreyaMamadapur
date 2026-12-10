using System.Text.Json.Serialization;

namespace QuotesApi;

public static class AuthEndpoints
{
    // Checked when the email is unknown, so that case takes about as long as a
    // wrong password and does not reveal which emails have accounts.
    private static readonly Lazy<string> UnknownUserHash =
        new(() => BCrypt.Net.BCrypt.HashPassword(Guid.NewGuid().ToString()));

    public static RouteGroupBuilder MapAuthEndpoints(this WebApplication app)
    {
        var auth = app.MapGroup("/api/auth");

        // Login checks the password and refresh checks the refresh token, so neither
        // needs an access token. Refresh must work after the access token has expired.
        auth.MapPost("/login", LoginAsync).AllowAnonymous();
        auth.MapPost("/refresh", RefreshAsync).AllowAnonymous();

        return auth;
    }

    private static async Task<IResult> LoginAsync(
        LoginRequest request, IUserRepository users, RefreshTokenService refreshTokens,
        CancellationToken cancellationToken)
    {
        var errors = new Dictionary<string, string[]>();

        if (string.IsNullOrWhiteSpace(request.Email))
        {
            errors["email"] = ["Email is required."];
        }

        if (string.IsNullOrEmpty(request.Password))
        {
            errors["password"] = ["Password is required."];
        }

        if (errors.Count > 0)
        {
            return Results.ValidationProblem(errors);
        }

        var user = await users.GetByEmailAsync(request.Email!, cancellationToken);
        bool passwordMatches = BCrypt.Net.BCrypt.Verify(
            request.Password, user?.PasswordHash ?? UnknownUserHash.Value);

        if (user is null || !passwordMatches)
        {
            return Results.Problem(
                statusCode: StatusCodes.Status401Unauthorized,
                title: "Invalid email or password");
        }

        return Results.Ok(await refreshTokens.IssueForLoginAsync(user, cancellationToken));
    }

    private static async Task<IResult> RefreshAsync(
        RefreshRequest request, RefreshTokenService refreshTokens,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(request.RefreshToken))
        {
            return Results.ValidationProblem(new Dictionary<string, string[]>
            {
                ["refresh_token"] = ["Refresh token is required."]
            });
        }

        var response = await refreshTokens.RefreshAsync(request.RefreshToken, cancellationToken);

        // One message for every failure, so the response doesn't say why the token was refused.
        return response is null
            ? Results.Problem(
                statusCode: StatusCodes.Status401Unauthorized,
                title: "Invalid refresh token")
            : Results.Ok(response);
    }

    public sealed record LoginRequest(string? Email, string? Password);

    public sealed record RefreshRequest(
        [property: JsonPropertyName("refresh_token")] string? RefreshToken);
}
