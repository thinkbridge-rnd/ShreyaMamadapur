using Microsoft.EntityFrameworkCore;

namespace QuotesApi;

public sealed class CollectionRepository(
    QuotesDbContext db,
    ILogger<CollectionRepository> logger) : ICollectionRepository
{
    public Task<Collection?> GetByIdAsync(
        int id, CancellationToken cancellationToken)
    {
        return db.Collections
            .SingleOrDefaultAsync(collection => collection.Id == id, cancellationToken);
    }

    public async Task AddAsync(
        Collection collection, CancellationToken cancellationToken)
    {
        db.Collections.Add(collection);
        await db.SaveChangesAsync(cancellationToken);

        logger.LogInformation("Created collection {CollectionId}", collection.Id);
    }

    public async Task UpdateAsync(
        Collection collection, CancellationToken cancellationToken)
    {
        await db.SaveChangesAsync(cancellationToken);

        logger.LogInformation("Updated collection {CollectionId}", collection.Id);
    }

    public async Task DeleteAsync(
        Collection collection, CancellationToken cancellationToken)
    {
        db.Collections.Remove(collection);
        await db.SaveChangesAsync(cancellationToken);

        logger.LogInformation("Deleted collection {CollectionId}", collection.Id);
    }
}