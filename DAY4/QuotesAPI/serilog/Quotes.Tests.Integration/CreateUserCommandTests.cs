using Microsoft.EntityFrameworkCore;
using Quotes.Tests.Integration.Infrastructure;

namespace Quotes.Tests.Integration;

// `dotnet run -- create-user <email>`: the HTTP test host never passes that argument,
// so these tests call the command directly with the app's own services and database.
// The password and the console output go through the command's TextReader/TextWriter
// seams instead of the process-wide Console.
public sealed class CreateUserCommandTests : IDisposable
{
    private const string Email = "admin@example.com";
    private const string Password = "twelve-chars";   // exactly the 12-character minimum

    private readonly QuotesApiFactory _factory = new();
    private readonly StringWriter _output = new();
    private readonly StringWriter _error = new();

    [Theory]
    [InlineData("no-at-sign.example.com")]
    [InlineData("")]
    public async Task InvalidEmail_Returns1WithoutAskingForAPassword(string email)
    {
        // Arrange
        bool asked = false;

        // Act
        int exitCode = await RunAsync(email, () => { asked = true; return Password; });

        // Assert
        Assert.Equal(1, exitCode);
        Assert.False(asked);
        Assert.Equal("Enter a valid email address.", _error.ToString().Trim());
        Assert.Equal(0, await CountUsersAsync());
    }

    [Fact]
    public async Task EmailOneCharacterOverTheLimit_Returns1AndCreatesNothing()
    {
        // Arrange: 255 characters once trimmed; User.MaxEmailLength is 254.
        string email = new string('a', User.MaxEmailLength - "@example.com".Length + 1) + "@example.com";

        // Act
        int exitCode = await RunAsync(email, () => Password);

        // Assert
        Assert.Equal(User.MaxEmailLength + 1, email.Length);
        Assert.Equal(1, exitCode);
        Assert.Equal(0, await CountUsersAsync());
    }

    [Fact]
    public async Task EmailExactlyAtTheLimitWithPadding_IsAccepted()
    {
        // Arrange: 254 characters plus surrounding spaces, which the length check trims.
        string email = "  " + new string('a', User.MaxEmailLength - "@example.com".Length) + "@example.com  ";

        // Act
        int exitCode = await RunAsync(email, () => Password);

        // Assert
        Assert.Equal(0, exitCode);
        Assert.Equal(1, await CountUsersAsync());
    }

    [Fact]
    public async Task PasswordOneCharacterShort_Returns1AndCreatesNothing()
    {
        // Act
        int exitCode = await RunAsync(Email, () => Password[..^1]);

        // Assert
        Assert.Equal(1, exitCode);
        Assert.Equal("The password must be at least 12 characters.", _error.ToString().Trim());
        Assert.Equal(0, await CountUsersAsync());
    }

    [Fact]
    public async Task NewEmail_CreatesNormalizedUserWhoCanLogIn()
    {
        // Act
        int exitCode = await RunAsync("  Admin@Example.COM ", () => Password);

        // Assert
        Assert.Equal(0, exitCode);
        Assert.Equal($"Created user {Email}.", _output.ToString().Trim());
        Assert.Empty(_error.ToString());

        var user = await _factory.QueryAsync(db => db.Users.SingleAsync());
        Assert.Equal(Email, user.Email);
        Assert.NotEqual(Password, user.PasswordHash);
        Assert.Equal(HttpStatusCode.OK, (await LoginAsync(Password)).StatusCode);
    }

    [Fact]
    public async Task ExistingEmail_ResetsPasswordInPlace()
    {
        // Arrange
        var existing = await _factory.SeedUserAsync(Email, "the old password");
        const string newPassword = "a brand new password";

        // Act: different casing still finds the same user.
        int exitCode = await RunAsync("ADMIN@example.com", () => newPassword);

        // Assert
        Assert.Equal(0, exitCode);
        Assert.Equal($"Updated the password for {Email}.", _output.ToString().Trim());

        var user = await _factory.QueryAsync(db => db.Users.SingleAsync());
        Assert.Equal(existing.Id, user.Id);
        Assert.Equal(HttpStatusCode.Unauthorized, (await LoginAsync("the old password")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await LoginAsync(newPassword)).StatusCode);
    }

    private Task<int> RunAsync(string email, Func<string> readPassword) =>
        CreateUserCommand.RunAsync(_factory.Services, email, readPassword, _output, _error);

    private Task<int> CountUsersAsync() => _factory.QueryAsync(db => db.Users.CountAsync());

    private Task<HttpResponseMessage> LoginAsync(string password) =>
        _factory.CreateClient().PostAsJsonAsync("/api/auth/login", new { email = Email, password });

    public void Dispose()
    {
        _factory.Dispose();
        _output.Dispose();
        _error.Dispose();
    }
}
