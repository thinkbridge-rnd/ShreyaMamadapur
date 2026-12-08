using Microsoft.EntityFrameworkCore;

namespace QuotesApi;

public sealed class QuotesDbContext : DbContext
{
    public QuotesDbContext(DbContextOptions<QuotesDbContext> options)
        : base(options)
    {
    }

    public DbSet<Quote> Quotes => Set<Quote>();

    public DbSet<Collection> Collections => Set<Collection>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        // Soft-deleted quotes are hidden from every ordinary query.
        modelBuilder.Entity<Quote>()
            .HasQueryFilter(quote => !quote.IsDeleted);

        var collections = modelBuilder.Entity<Collection>();

        collections.Property(collection => collection.Name)
            .IsRequired()
            .HasMaxLength(80);

        collections.Property(collection => collection.OwnerId)
            .IsRequired();

        collections.OwnsMany(collection => collection.Items, items =>
        {
            items.ToTable("CollectionItems");
            items.WithOwner().HasForeignKey("CollectionId");

            // QuoteId comes from the caller; it must never be database-generated.
            items.Property(item => item.QuoteId).ValueGeneratedNever();
            items.Property(item => item.AddedAt);

            items.HasKey("CollectionId", nameof(CollectionItem.QuoteId));
        });

        collections.Navigation(collection => collection.Items)
            .HasField("_items")
            .UsePropertyAccessMode(PropertyAccessMode.Field);
    }
}