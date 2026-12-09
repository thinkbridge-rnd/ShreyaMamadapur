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

        return auth;
    }

    private static async Task<IResult> LoginAsync(
        LoginRequest request, IUserRepository users, TokenService tokens,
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

        return Results.Ok(tokens.CreateTokens(user));
    }

    public sealed record LoginRequest(string? Email, string? Password);
}
