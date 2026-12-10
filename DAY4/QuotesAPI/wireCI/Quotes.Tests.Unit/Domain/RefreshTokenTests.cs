namespace Quotes.Tests.Unit.Domain;

// Unit tests for the redemption decision RefreshTokenService makes on a stored token.
// The database side of reuse handling (revoking every token in the family and the
// conditional "claim" update) is covered by the integration tests in QuotesApi.Tests.
public sealed class RefreshTokenTests
{
    private static readonly DateTimeOffset IssuedAt =
        new(2026, 3, 1, 9, 0, 0, TimeSpan.Zero);

    private static readonly DateTimeOffset ExpiresAt =
        IssuedAt.Add(JwtOptions.RefreshTokenLifetime);

    private static RefreshToken NewToken(Guid? familyId = null) => new()
    {
        Id = 1,
        UserId = 7,
        FamilyId = familyId ?? Guid.NewGuid(),
        TokenHash = TokenService.HashRefreshToken("token-a"),
        ExpiresAt = ExpiresAt
    };

    [Fact]
    public void GetStatus_UnusedTokenBeforeExpiry_IsRedeemable()
    {
        // Arrange
        var token = NewToken();
        var now = IssuedAt.AddMinutes(5);

        // Act
        var status = token.GetStatus(now);

        // Assert
        status.Should().Be(RefreshTokenStatus.Redeemable);
    }

    [Fact]
    public void GetStatus_OneTickBeforeExpiry_IsRedeemable()
    {
        // Arrange
        var token = NewToken();
        var now = ExpiresAt.AddTicks(-1);

        // Act
        var status = token.GetStatus(now);

        // Assert
        status.Should().Be(RefreshTokenStatus.Redeemable);
    }

    [Fact]
    public void GetStatus_ExactlyAtExpiry_IsExpired()
    {
        // Arrange
        var token = NewToken();
        var now = ExpiresAt;

        // Act
        var status = token.GetStatus(now);

        // Assert
        status.Should().Be(RefreshTokenStatus.Expired);
    }

    [Fact]
    public void GetStatus_AfterExpiry_IsExpired()
    {
        // Arrange
        var token = NewToken();
        var now = ExpiresAt.AddDays(1);

        // Act
        var status = token.GetStatus(now);

        // Assert
        status.Should().Be(RefreshTokenStatus.Expired);
    }

    [Fact]
    public void GetStatus_TokenPresentedAgainAfterBeingUsed_IsReused()
    {
        // Arrange: the first refresh redeemed it, which records UsedAt.
        var token = NewToken();
        var firstUse = IssuedAt.AddMinutes(10);
        token.GetStatus(firstUse).Should().Be(RefreshTokenStatus.Redeemable);
        token.UsedAt = firstUse;
        var replayAt = firstUse.AddSeconds(30);

        // Act
        var status = token.GetStatus(replayAt);

        // Assert
        status.Should().Be(RefreshTokenStatus.Reused);
    }

    [Fact]
    public void GetStatus_UsedTokenReplayedAfterExpiry_IsReusedNotExpired()
    {
        // Arrange: reuse must still be detected (and the family revoked) after expiry.
        var token = NewToken();
        token.UsedAt = IssuedAt.AddMinutes(10);
        var replayAt = ExpiresAt.AddDays(1);

        // Act
        var status = token.GetStatus(replayAt);

        // Assert
        status.Should().Be(RefreshTokenStatus.Reused);
    }

    [Fact]
    public void GetStatus_UsedTokenAlreadyRevoked_IsRevokedNotReused()
    {
        // Arrange: once the family is revoked, a further replay is just rejected.
        var token = NewToken();
        token.UsedAt = IssuedAt.AddMinutes(10);
        token.RevokedAt = IssuedAt.AddMinutes(11);

        // Act
        var status = token.GetStatus(IssuedAt.AddMinutes(12));

        // Assert
        status.Should().Be(RefreshTokenStatus.Revoked);
    }

    [Fact]
    public void GetStatus_UnusedReplacementInRevokedFamily_IsRevoked()
    {
        // Arrange: B was issued when A rotated, then A's replay revoked the family.
        var family = Guid.NewGuid();
        var replacement = NewToken(family);
        replacement.RevokedAt = IssuedAt.AddMinutes(11);

        // Act
        var status = replacement.GetStatus(IssuedAt.AddMinutes(12));

        // Assert
        status.Should().Be(RefreshTokenStatus.Revoked);
    }

    [Fact]
    public void GetStatus_RevokedTokenPastExpiry_IsRevoked()
    {
        // Arrange
        var token = NewToken();
        token.RevokedAt = IssuedAt.AddMinutes(1);

        // Act
        var status = token.GetStatus(ExpiresAt.AddDays(1));

        // Assert
        status.Should().Be(RefreshTokenStatus.Revoked);
    }
}
