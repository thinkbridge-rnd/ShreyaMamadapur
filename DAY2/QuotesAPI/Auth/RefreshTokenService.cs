using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;

namespace QuotesApi;

public sealed record RefreshResult(User User, string RefreshToken);

// Issues, rotates and revokes refresh tokens. Token values are returned to the
// client once and never stored or logged; the database holds only their hashes.
public sealed class RefreshTokenService(
    QuotesDbContext db,
    IClock clock,
    ILogger<RefreshTokenService> logger)
{
    public static readonly EventId ReuseDetectedEvent = new(4001, "RefreshTokenReuseDetected");

    // Starts a new chain at login.
    public async Task<string> IssueAsync(User user, CancellationToken cancellationToken)
    {
        var (token, entity) = Create(user.Id, Guid.NewGuid(), clock.UtcNow);
        db.RefreshTokens.Add(entity);
        await db.SaveChangesAsync(cancellationToken);
        return token;
    }

    // Exchanges a refresh token for a new one in the same chain. Returns null if the
    // token is unknown, expired, revoked or reused.
    public async Task<RefreshResult?> RotateAsync(string presented, CancellationToken cancellationToken)
    {
        DateTimeOffset now = clock.UtcNow;
        var current = await FindAsync(presented, cancellationToken);

        if (current is null)
        {
            return null;
        }

        if (current.RevokedAt is not null)
        {
            if (current.ReplacedByTokenHash is not null)
            {
                await RevokeChainAfterReuseAsync(current, cancellationToken);
            }

            return null;
        }

        if (current.ExpiresAt <= now)
        {
            return null;
        }

        var user = await db.Users.AsNoTracking()
            .SingleOrDefaultAsync(user => user.Id == current.UserId, cancellationToken);
        if (user is null)
        {
            return null;
        }

        var (newToken, replacement) = Create(current.UserId, current.FamilyId, now);

        // Revoking and linking the old token and storing the new one happen together.
        // The conditional UPDATE is the first statement in the transaction, so SQLite
        // makes concurrent requests wait for the write lock; once the winner commits,
        // the others match no row because RevokedAt is no longer null.
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        int claimed = await db.RefreshTokens
            .Where(token => token.Id == current.Id && token.RevokedAt == null)
            .ExecuteUpdateAsync(set => set
                .SetProperty(token => token.RevokedAt, now)
                .SetProperty(token => token.RevokedReason, RefreshToken.Rotated)
                .SetProperty(token => token.ReplacedByTokenHash, replacement.TokenHash),
                cancellationToken);

        if (claimed == 0)
        {
            // Another request used or revoked this token first.
            await transaction.RollbackAsync(cancellationToken);

            var latest = await db.RefreshTokens.AsNoTracking()
                .SingleAsync(token => token.Id == current.Id, cancellationToken);
            if (latest.ReplacedByTokenHash is not null)
            {
                await RevokeChainAfterReuseAsync(latest, cancellationToken);
            }

            return null;
        }

        db.RefreshTokens.Add(replacement);
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return new RefreshResult(user, newToken);
    }

    // Revokes the token if it is still active. Unknown or already revoked tokens are ignored.
    public async Task LogoutAsync(string presented, CancellationToken cancellationToken)
    {
        string hash = Hash(presented);
        await db.RefreshTokens
            .Where(token => token.TokenHash == hash && token.RevokedAt == null)
            .ExecuteUpdateAsync(set => set
                .SetProperty(token => token.RevokedAt, clock.UtcNow)
                .SetProperty(token => token.RevokedReason, RefreshToken.LoggedOut),
                cancellationToken);
    }

    public static string Hash(string token) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));

    private Task<RefreshToken?> FindAsync(string presented, CancellationToken cancellationToken)
    {
        string hash = Hash(presented);
        return db.RefreshTokens.AsNoTracking()
            .SingleOrDefaultAsync(token => token.TokenHash == hash, cancellationToken);
    }

    // A token that was already rotated has been presented again: either the client
    // or an attacker holds a copy. Revoke every active token in the chain.
    private async Task RevokeChainAfterReuseAsync(RefreshToken reused, CancellationToken cancellationToken)
    {
        int revoked = await db.RefreshTokens
            .Where(token => token.FamilyId == reused.FamilyId && token.RevokedAt == null)
            .ExecuteUpdateAsync(set => set
                .SetProperty(token => token.RevokedAt, clock.UtcNow)
                .SetProperty(token => token.RevokedReason, RefreshToken.ReuseDetected),
                cancellationToken);

        logger.LogWarning(ReuseDetectedEvent,
            "Security: reuse of rotated refresh token {RefreshTokenId} for user {UserId}. " +
            "Revoked {RevokedCount} active token(s) in chain {FamilyId}.",
            reused.Id, reused.UserId, revoked, reused.FamilyId);
    }

    private static (string Token, RefreshToken Entity) Create(
        int userId, Guid familyId, DateTimeOffset now)
    {
        string token = Base64UrlEncoder.Encode(RandomNumberGenerator.GetBytes(32));
        return (token, new RefreshToken(userId, familyId, Hash(token), now));
    }
}
