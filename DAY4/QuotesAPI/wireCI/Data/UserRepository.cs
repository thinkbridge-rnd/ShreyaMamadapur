using Microsoft.EntityFrameworkCore;

namespace QuotesApi;

public sealed class UserRepository(
    QuotesDbContext db,
    ILogger<UserRepository> logger) : IUserRepository
{
    public Task<User?> GetByEmailAsync(string email, CancellationToken cancellationToken)
    {
        string normalized = User.NormalizeEmail(email);
        return db.Users.SingleOrDefaultAsync(user => user.Email == normalized, cancellationToken);
    }

    public async Task AddAsync(User user, CancellationToken cancellationToken)
    {
        db.Users.Add(user);
        await db.SaveChangesAsync(cancellationToken);

        logger.LogInformation("Created user {UserId}", user.Id);
    }

    public async Task UpdateAsync(User user, CancellationToken cancellationToken)
    {
        await db.SaveChangesAsync(cancellationToken);

        logger.LogInformation("Updated user {UserId}", user.Id);
    }
}
