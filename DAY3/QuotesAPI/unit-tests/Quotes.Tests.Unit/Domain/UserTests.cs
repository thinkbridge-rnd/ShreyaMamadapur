namespace Quotes.Tests.Unit.Domain;

public sealed class UserTests
{
    [Theory]
    [InlineData("reader@example.com", "reader@example.com")]
    [InlineData("Reader@Example.COM", "reader@example.com")]
    [InlineData("  reader@example.com\t", "reader@example.com")]
    public void NormalizeEmail_AnyCasingOrPadding_ReturnsTrimmedLowerCase(string input, string expected)
    {
        // Arrange
        // (inputs come from InlineData)

        // Act
        string normalized = User.NormalizeEmail(input);

        // Assert
        normalized.Should().Be(expected);
    }

    [Fact]
    public void Constructor_MixedCaseEmail_StoresNormalizedEmailAndHash()
    {
        // Arrange
        const string email = " Reader@Example.com ";
        const string hash = "$2a$11$hash";

        // Act
        var user = new User(email, hash);

        // Assert
        user.Email.Should().Be("reader@example.com");
        user.PasswordHash.Should().Be(hash);
    }

    [Fact]
    public void ChangePasswordHash_NewHash_ReplacesStoredHash()
    {
        // Arrange
        var user = new User("reader@example.com", "old");

        // Act
        user.ChangePasswordHash("new");

        // Assert
        user.PasswordHash.Should().Be("new");
    }
}
