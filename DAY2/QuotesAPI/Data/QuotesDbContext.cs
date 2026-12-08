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

    public DbSet<User> Users => Set<User>();

    public DbSet<RefreshToken> RefreshTokens => Set<RefreshToken>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        var users = modelBuilder.Entity<User>();

        users.Property(user => user.Email)
            .IsRequired()
            .HasMaxLength(User.MaxEmailLength);

        users.HasIndex(user => user.Email)
            .IsUnique();

        users.Property(user => user.PasswordHash)
            .IsRequired();

        var refreshTokens = modelBuilder.Entity<RefreshToken>();

        refreshTokens.Property(token => token.TokenHash)
            .IsRequired()
            .HasMaxLength(64);

        refreshTokens.HasIndex(token => token.TokenHash)
            .IsUnique();

        refreshTokens.HasIndex(token => token.FamilyId);

        refreshTokens.Property(token => token.ReplacedByTokenHash)
            .HasMaxLength(64);

        refreshTokens.Property(token => token.RevokedReason)
            .HasMaxLength(20);

        refreshTokens.HasOne<User>()
            .WithMany()
            .HasForeignKey(token => token.UserId)
            .OnDelete(DeleteBehavior.Cascade);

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