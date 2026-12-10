using Microsoft.EntityFrameworkCore;

namespace QuotesApi;

// Stores and redeems refresh tokens. Only SHA-256 hashes reach the database, and log
// messages name user and family IDs, never a token.
//
// Rotation: every successful refresh marks the presented token as used and stores a
// replacement in the same family. Reuse detection: presenting a token that was already
// used means two parties hold the same token, so the whole family is revoked.
public sealed class RefreshTokenService(
    QuotesDbContext db,
    TokenService tokens,
    IClock clock,
    ILogger<RefreshTokenService> logger)
{
    // Starts a new family after a successful login.
    public async Task<LoginResponse> IssueForLoginAsync(User user, CancellationToken cancellationToken)
    {
        var familyId = Guid.NewGuid();
        string refreshToken = AddToken(user.Id, familyId);
        await db.SaveChangesAsync(cancellationToken);

        logger.LogInformation(
            "Started refresh token family {FamilyId} for user {UserId}", familyId, user.Id);
        return CreateResponse(user, refreshToken);
    }

    // Returns null when the token is unknown, expired, revoked or already used.
    public async Task<LoginResponse?> RefreshAsync(string refreshToken, CancellationToken cancellationToken)
    {
        string hash = TokenService.HashRefreshToken(refreshToken);
        var stored = await db.RefreshTokens
            .AsNoTracking()
            .SingleOrDefaultAsync(token => token.TokenHash == hash, cancellationToken);

        if (stored is null)
        {
            return null;
        }

        DateTimeOffset now = clock.UtcNow;
        switch (stored.GetStatus(now))
        {
            case RefreshTokenStatus.Revoked:
                logger.LogWarning(
                    "Rejected revoked refresh token in family {FamilyId} for user {UserId}",
                    stored.FamilyId, stored.UserId);
                return null;

            case RefreshTokenStatus.Reused:
                await RevokeFamilyAfterReuseAsync(stored);
                return null;

            case RefreshTokenStatus.Expired:
                return null;
        }

        var user = await db.Users
            .AsNoTracking()
            .SingleOrDefaultAsync(u => u.Id == stored.UserId, cancellationToken);
        if (user is null)
        {
            return null;
        }

        // Consuming the old token and saving its replacement commit together or not at
        // all. On SQLite, BeginTransaction issues BEGIN IMMEDIATE, so concurrent refreshes
        // take the write lock one at a time.
        string replacement;
        await using (var transaction = await db.Database.BeginTransactionAsync(cancellationToken))
        {
            // The conditional update is the real guard: only a request that still sees
            // the token unused and unrevoked can claim it, so one token yields at most
            // one replacement even if two requests read it as unused above.
            int claimed = await db.RefreshTokens
                .Where(token => token.Id == stored.Id && token.UsedAt == null && token.RevokedAt == null)
                .ExecuteUpdateAsync(
                    setters => setters.SetProperty(token => token.UsedAt, (DateTimeOffset?)now),
                    cancellationToken);

            if (claimed == 0)
            {
                await transaction.RollbackAsync(cancellationToken);
                // Another request redeemed (or revoked) it first: treat this as reuse.
                await RevokeFamilyAfterReuseAsync(stored);
                return null;
            }

            replacement = AddToken(stored.UserId, stored.FamilyId);
            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }

        logger.LogInformation(
            "Rotated refresh token in family {FamilyId} for user {UserId}", stored.FamilyId, stored.UserId);
        return CreateResponse(user, replacement);
    }

    // Revokes every token in the family, including the latest replacement. The update
    // is committed before this returns, so the caller's 401 goes out after it is saved.
    // Not cancellable: a client that disconnects must not stop the revocation.
    private async Task RevokeFamilyAfterReuseAsync(RefreshToken reused)
    {
        DateTimeOffset now = clock.UtcNow;
        int revoked = await db.RefreshTokens
            .Where(token => token.FamilyId == reused.FamilyId && token.RevokedAt == null)
            .ExecuteUpdateAsync(
                setters => setters.SetProperty(token => token.RevokedAt, (DateTimeOffset?)now),
                CancellationToken.None);

        logger.LogWarning(
            "Refresh token reuse detected in family {FamilyId} for user {UserId}; revoked {Count} token(s)",
            reused.FamilyId, reused.UserId, revoked);
    }

    // Generates a token, tracks its hash for the next SaveChanges and returns the raw value.
    private string AddToken(int userId, Guid familyId)
    {
        string refreshToken = TokenService.CreateRefreshToken();
        db.RefreshTokens.Add(new RefreshToken
        {
            UserId = userId,
            FamilyId = familyId,
            TokenHash = TokenService.HashRefreshToken(refreshToken),
            ExpiresAt = clock.UtcNow.Add(JwtOptions.RefreshTokenLifetime)
        });
        return refreshToken;
    }

    private LoginResponse CreateResponse(User user, string refreshToken) =>
        new(tokens.CreateAccessToken(user),
            refreshToken,
            (int)JwtOptions.AccessTokenLifetime.TotalSeconds);
}
