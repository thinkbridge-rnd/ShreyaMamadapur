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

        auth.MapPost("/login", LoginAsync);
        auth.MapPost("/refresh", RefreshAsync);
        auth.MapPost("/logout", LogoutAsync);

        return auth;
    }

    private static async Task<IResult> LoginAsync(
        LoginRequest request, IUserRepository users, TokenService tokens,
        RefreshTokenService refreshTokens, CancellationToken cancellationToken)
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

        string refreshToken = await refreshTokens.IssueAsync(user, cancellationToken);
        return Results.Ok(new LoginResponse(
            tokens.CreateAccessToken(user), refreshToken, TokenService.ExpiresInSeconds));
    }

    private static async Task<IResult> RefreshAsync(
        RefreshRequest request, TokenService tokens, RefreshTokenService refreshTokens,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(request.RefreshToken))
        {
            return RefreshTokenRequired();
        }

        var result = await refreshTokens.RotateAsync(request.RefreshToken, cancellationToken);

        // Same response for unknown, expired, revoked and reused tokens.
        if (result is null)
        {
            return Results.Problem(
                statusCode: StatusCodes.Status401Unauthorized,
                title: "Invalid refresh token");
        }

        return Results.Ok(new LoginResponse(
            tokens.CreateAccessToken(result.User), result.RefreshToken, TokenService.ExpiresInSeconds));
    }

    // Always 204, so the response doesn't reveal whether the token existed.
    private static async Task<IResult> LogoutAsync(
        RefreshRequest request, RefreshTokenService refreshTokens,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(request.RefreshToken))
        {
            return RefreshTokenRequired();
        }

        await refreshTokens.LogoutAsync(request.RefreshToken, cancellationToken);
        return Results.NoContent();
    }

    private static IResult RefreshTokenRequired() =>
        Results.ValidationProblem(new Dictionary<string, string[]>
        {
            ["refresh_token"] = ["Refresh token is required."]
        });

    public sealed record LoginRequest(string? Email, string? Password);

    public sealed record RefreshRequest(
        [property: JsonPropertyName("refresh_token")] string? RefreshToken);
}
