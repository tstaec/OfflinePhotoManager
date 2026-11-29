using Microsoft.EntityFrameworkCore;

namespace PhotoManager.Api.Data;

public sealed class PhotoCatalogDbContext : DbContext
{
    public PhotoCatalogDbContext(DbContextOptions<PhotoCatalogDbContext> options)
        : base(options)
    {
    }

    public DbSet<MediaItem> MediaItems => Set<MediaItem>();
    public DbSet<IndexJob> IndexJobs => Set<IndexJob>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<MediaItem>()
            .HasIndex(media => new { media.LibraryRoot, media.RelativePath })
            .IsUnique();
        modelBuilder.Entity<MediaItem>()
            .HasIndex(media => media.DateTakenUtc);
        modelBuilder.Entity<MediaItem>()
            .HasIndex(media => media.Sha256);
        modelBuilder.Entity<IndexJob>()
            .HasIndex(job => job.CreatedUtc);
    }
}
