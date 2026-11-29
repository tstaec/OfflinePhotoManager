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
    public DbSet<DuplicateAnalysisJob> DuplicateAnalysisJobs => Set<DuplicateAnalysisJob>();
    public DbSet<DuplicateSuggestion> DuplicateSuggestions => Set<DuplicateSuggestion>();
    public DbSet<QualityAnalysisJob> QualityAnalysisJobs => Set<QualityAnalysisJob>();
    public DbSet<QualityIssue> QualityIssues => Set<QualityIssue>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<MediaItem>()
            .HasIndex(media => new { media.LibraryRoot, media.RelativePath })
            .IsUnique();
        modelBuilder.Entity<MediaItem>()
            .HasIndex(media => media.DateTakenUtc);
        modelBuilder.Entity<MediaItem>()
            .HasIndex(media => media.Sha256);
        modelBuilder.Entity<MediaItem>()
            .HasIndex(media => new { media.LibraryRoot, media.MarkedForDeletionUtc });
        modelBuilder.Entity<IndexJob>()
            .HasIndex(job => job.CreatedUtc);
        modelBuilder.Entity<DuplicateAnalysisJob>()
            .HasIndex(job => new { job.LibraryRoot, job.CreatedUtc });
        modelBuilder.Entity<DuplicateSuggestion>()
            .HasIndex(suggestion => new
            {
                suggestion.AnalysisJobId,
                suggestion.MatchType,
                suggestion.ReviewDecision
            });
        modelBuilder.Entity<DuplicateSuggestion>()
            .HasIndex(suggestion => new
            {
                suggestion.AnalysisJobId,
                suggestion.FirstMediaItemId,
                suggestion.SecondMediaItemId
            })
            .IsUnique();
        modelBuilder.Entity<QualityAnalysisJob>()
            .HasIndex(job => new { job.LibraryRoot, job.CreatedUtc });
        modelBuilder.Entity<QualityIssue>()
            .HasIndex(issue => new { issue.AnalysisJobId, issue.IssueType });
        modelBuilder.Entity<QualityIssue>()
            .HasIndex(issue => new { issue.AnalysisJobId, issue.MediaItemId })
            .IsUnique();
    }
}
