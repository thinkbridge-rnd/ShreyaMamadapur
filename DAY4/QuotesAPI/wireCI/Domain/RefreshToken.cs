namespace QuotesApi;

public enum RefreshTokenStatus
{
    Redeemable,
    Revoked,
    Reused,
    Expired
}

public sealed class RefreshToken
{
    public int Id { get; set; }
    public int UserId { get; set; }
    public Guid FamilyId { get; set; }
    public string TokenHash { get; set; } = string.Empty;
    public DateTimeOffset ExpiresAt { get; set; }
    public DateTimeOffset? UsedAt { get; set; }
    public DateTimeOffset? RevokedAt { get; set; }

    // Decides whether this stored token can be redeemed at the given time. Checks run in
    // this order: revoked first, then already used (a replay, which revokes the family),
    // then expired. A token is expired from the instant ExpiresAt is reached.
    public RefreshTokenStatus GetStatus(DateTimeOffset now)
    {
        if (RevokedAt is not null)
        {
            return RefreshTokenStatus.Revoked;
        }

        if (UsedAt is not null)
        {
            return RefreshTokenStatus.Reused;
        }

        if (ExpiresAt <= now)
        {
            return RefreshTokenStatus.Expired;
        }

        return RefreshTokenStatus.Redeemable;
    }
}
