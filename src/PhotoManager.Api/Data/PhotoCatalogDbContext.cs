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
    public DbSet<PeopleAnalysisJob> PeopleAnalysisJobs => Set<PeopleAnalysisJob>();
    public DbSet<Person> People => Set<Person>();
    public DbSet<DetectedFace> DetectedFaces => Set<DetectedFace>();
    public DbSet<PhotoPerson> PhotoPeople => Set<PhotoPerson>();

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
        modelBuilder.Entity<PeopleAnalysisJob>()
            .HasIndex(job => new { job.LibraryRoot, job.CreatedUtc });
        modelBuilder.Entity<Person>()
            .HasIndex(person => new { person.LibraryRoot, person.NameKey })
            .IsUnique();
        modelBuilder.Entity<DetectedFace>()
            .HasIndex(face => new { face.AnalysisJobId, face.MediaItemId });
        modelBuilder.Entity<DetectedFace>()
            .HasIndex(face => face.LibraryRoot);
        modelBuilder.Entity<PhotoPerson>()
            .HasKey(photoPerson => new { photoPerson.MediaItemId, photoPerson.PersonId });
        modelBuilder.Entity<PhotoPerson>()
            .HasOne<Person>()
            .WithMany()
            .HasForeignKey(photoPerson => photoPerson.PersonId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
