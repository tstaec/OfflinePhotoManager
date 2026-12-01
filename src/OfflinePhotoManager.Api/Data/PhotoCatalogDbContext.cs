using Microsoft.EntityFrameworkCore;

namespace OfflinePhotoManager.Api.Data;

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
    public DbSet<ReorganizationPlan> ReorganizationPlans => Set<ReorganizationPlan>();
    public DbSet<ReorganizationFolder> ReorganizationFolders => Set<ReorganizationFolder>();
    public DbSet<ReorganizationAssignment> ReorganizationAssignments =>
        Set<ReorganizationAssignment>();
    public DbSet<ReorganizationCopyJob> ReorganizationCopyJobs =>
        Set<ReorganizationCopyJob>();
    public DbSet<ReorganizationCopyJobItem> ReorganizationCopyJobItems =>
        Set<ReorganizationCopyJobItem>();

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
        modelBuilder.Entity<ReorganizationPlan>()
            .HasIndex(plan => plan.LibraryRoot)
            .IsUnique();
        modelBuilder.Entity<ReorganizationFolder>()
            .HasKey(folder => new { folder.PlanId, folder.RelativePath });
        modelBuilder.Entity<ReorganizationAssignment>()
            .HasKey(assignment => new { assignment.PlanId, assignment.MediaItemId });
        modelBuilder.Entity<ReorganizationAssignment>()
            .HasIndex(assignment => new { assignment.PlanId, assignment.FolderPath });
        modelBuilder.Entity<ReorganizationCopyJob>()
            .HasIndex(job => new { job.PlanId, job.CreatedUtc });
        modelBuilder.Entity<ReorganizationCopyJobItem>()
            .HasKey(item => new { item.JobId, item.MediaItemId });
        modelBuilder.Entity<ReorganizationCopyJobItem>()
            .HasIndex(item => new { item.JobId, item.Status });
    }
}
