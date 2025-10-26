using Microsoft.EntityFrameworkCore;
using UrlShortener.Messaging.Contracts.Models;

namespace UrlShortener.Consumers.Infrastructure.Data;

/// <summary>
/// Database context for consumer services
/// Minimal context focused on write operations for event processing
/// </summary>
public class AppDbContext : DbContext
{
    public AppDbContext(DbContextOptions<AppDbContext> options) : base(options)
    {
    }

    public DbSet<UrlEntity> Urls => Set<UrlEntity>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<UrlEntity>(entity =>
        {
            entity.ToTable("urls");
            entity.HasKey(x => x.Id);
            entity.HasIndex(x => x.HashValue).IsUnique();
            entity.HasIndex(x => x.LongUrlNorm).IsUnique();
            entity.Property(x => x.HashValue).HasMaxLength(7).IsFixedLength();
        });
    }
}
