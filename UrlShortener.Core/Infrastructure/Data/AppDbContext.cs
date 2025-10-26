using Microsoft.EntityFrameworkCore;
using UrlShortener.Messaging.Contracts.Models;

namespace UrlShortener.Core.Infrastructure.Data;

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
            entity.Property(x => x.Id).ValueGeneratedNever(); // ID is generated in code
            entity.HasIndex(x => x.HashValue).IsUnique();
            entity.HasIndex(x => x.LongUrlNorm).IsUnique();
            entity.Property(x => x.HashValue).HasMaxLength(7).IsFixedLength();
        });
    }
}
