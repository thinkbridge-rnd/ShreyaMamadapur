using System.Security.Cryptography;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;

namespace Quotes.Tests.Unit.Auth;

public sealed class TokenServiceTests
{
    // Whole seconds: JWT time claims have one-second precision.
    private static readonly DateTimeOffset FixedNow =
        new(2026, 3, 1, 9, 0, 0, TimeSpan.Zero);

    private readonly IClock _clock = Substitute.For<IClock>();

    private readonly JwtOptions _options = new()
    {
        Issuer = "https://quotes.test",
        Audience = "quotes-api",
        SigningKey = Convert.ToBase64String(RandomNumberGenerator.GetBytes(JwtOptions.MinKeyBytes))
    };

    public TokenServiceTests()
    {
        _clock.UtcNow.Returns(FixedNow);
    }

    private TokenService CreateService() => new(Options.Create(_options), _clock);

    private static User NewUser() => new("Reader@Example.com", "hash");

    [Fact]
    public void CreateAccessToken_FixedClock_UsesClockForIssuedNotBeforeAndExpiry()
    {
        // Arrange
        var service = CreateService();

        // Act
        string jwt = service.CreateAccessToken(NewUser());

        // Assert
        var token = new JsonWebToken(jwt);
        token.IssuedAt.Should().Be(FixedNow.UtcDateTime);
        token.ValidFrom.Should().Be(FixedNow.UtcDateTime);
        token.ValidTo.Should().Be(FixedNow.Add(JwtOptions.DefaultAccessTokenLifetime).UtcDateTime);
    }

    [Fact]
    public void CreateAccessToken_ValidUser_IncludesIssuerAudienceSubjectEmailAndScope()
    {
        // Arrange
        var service = CreateService();
        var user = NewUser();

        // Act
        string jwt = service.CreateAccessToken(user);

        // Assert
        var token = new JsonWebToken(jwt);
        token.Issuer.Should().Be(_options.Issuer);
        token.Audiences.Should().Equal(_options.Audience);
        token.Subject.Should().Be(user.Id.ToString());
        token.GetClaim(JwtRegisteredClaimNames.Email).Value.Should().Be("reader@example.com");
        token.GetClaim("scope").Value.Should().Be("quotes.write");
        token.Alg.Should().Be("HS256");
    }

    [Fact]
    public void CreateAccessToken_CalledTwice_GivesEachTokenAUniqueId()
    {
        // Arrange
        var service = CreateService();
        var user = NewUser();

        // Act
        var first = new JsonWebToken(service.CreateAccessToken(user));
        var second = new JsonWebToken(service.CreateAccessToken(user));

        // Assert
        first.Id.Should().NotBeNullOrEmpty();
        first.Id.Should().NotBe(second.Id);
    }

    [Theory]
    [InlineData("")]
    [InlineData("not base64!")]
    [InlineData("c2hvcnQ=")] // "short": valid base64 but under 32 bytes
    public void CreateAccessToken_MissingOrInvalidSigningKey_Throws(string signingKey)
    {
        // Arrange
        var service = new TokenService(Options.Create(_options with { SigningKey = signingKey }), _clock);

        // Act
        Action act = () => service.CreateAccessToken(NewUser());

        // Assert
        act.Should().Throw<InvalidOperationException>()
            .WithMessage("Jwt:SigningKey is missing or invalid.");
    }

    [Fact]
    public void HashRefreshToken_SameInput_ReturnsSame64CharacterUpperHexHash()
    {
        // Arrange
        const string refreshToken = "abc";

        // Act
        string first = TokenService.HashRefreshToken(refreshToken);
        string second = TokenService.HashRefreshToken(refreshToken);

        // Assert
        first.Should().Be("BA7816BF8F01CFEA414140DE5DAE2223B00361A396177A9CB410FF61F20015AD");
        second.Should().Be(first);
    }

    [Fact]
    public void CreateRefreshToken_CalledTwice_ReturnsDistinct256BitValues()
    {
        // Arrange
        // (no setup: the generator is static)

        // Act
        string first = TokenService.CreateRefreshToken();
        string second = TokenService.CreateRefreshToken();

        // Assert
        first.Should().HaveLength(43, "32 bytes in unpadded base64url is 43 characters");
        first.Should().MatchRegex("^[A-Za-z0-9_-]+$");
        first.Should().NotBe(second);
        TokenService.HashRefreshToken(first).Should().NotBe(TokenService.HashRefreshToken(second));
    }
}
