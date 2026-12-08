namespace QuotesApi;

// One refresh token in a login chain. Only the SHA-256 hash of the token is stored.
public sealed class RefreshToken
{
    public static readonly TimeSpan Lifetime = TimeSpan.FromDays(7);

    // Reasons recorded in RevokedReason.
    public const string Rotated = "rotated";
    public const string LoggedOut = "logout";
    public const string ReuseDetected = "reuse-detected";

    public RefreshToken(int userId, Guid familyId, string tokenHash, DateTimeOffset createdAt)
    {
        UserId = userId;
        FamilyId = familyId;
        TokenHash = tokenHash;
        CreatedAt = createdAt;
        ExpiresAt = createdAt.Add(Lifetime);
    }

    public int Id { get; private set; }
    public int UserId { get; private set; }

    // Shared by every token issued from the same login.
    public Guid FamilyId { get; private set; }

    public string TokenHash { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset ExpiresAt { get; private set; }
    public DateTimeOffset? RevokedAt { get; private set; }

    // Hash of the token that replaced this one when it was rotated.
    public string? ReplacedByTokenHash { get; private set; }

    public string? RevokedReason { get; private set; }
}
