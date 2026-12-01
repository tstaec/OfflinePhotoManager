using Microsoft.EntityFrameworkCore;
using OfflinePhotoManager.Api.Data;
using OfflinePhotoManager.Api.Services;

namespace OfflinePhotoManager.Api.Endpoints;

public static class QualityAnalysisEndpoints
{
    public static void MapQualityAnalysisEndpoints(this WebApplication app)
    {
        app.MapPost("/api/library/quality", async (
            PhotoCatalogDbContext db,
            IConfiguration configuration,
            PhotoCatalogPaths catalogPaths,
            PhotoLibrarySelection librarySelection,
            QualityAnalysisQueue queue,
            CancellationToken cancellationToken) =>
        {
            using var selectionLock = await librarySelection.AcquireLockAsync(cancellationToken);
            var root = librarySelection.GetRoot(configuration);
            if (root is null || !LibraryEndpoints.IsSafeRoot(root, catalogPaths))
            {
                return Results.Conflict(new ErrorResponse(
                    "Choose an existing photo library folder before checking photo quality."));
            }

            var scanActive = await db.IndexJobs.AnyAsync(
                job => job.Status == "Queued" || job.Status == "Running",
                cancellationToken);
            var duplicateAnalysisActive = await db.DuplicateAnalysisJobs.AnyAsync(
                job => job.Status == "Queued" || job.Status == "Running",
                cancellationToken);
            var qualityAnalysisActive = await db.QualityAnalysisJobs.AnyAsync(
                job => job.Status == "Queued" || job.Status == "Running",
                cancellationToken);
            var peopleAnalysisActive = await db.PeopleAnalysisJobs.AnyAsync(
                job => job.Status == "Queued" || job.Status == "Running",
                cancellationToken);
            var reorganizationActive = await db.ReorganizationCopyJobs.AnyAsync(
                job => job.Status == "Queued" ||
                       job.Status == "Running" ||
                       job.Status == "Cancelling",
                cancellationToken);
            if (scanActive || duplicateAnalysisActive || qualityAnalysisActive ||
                peopleAnalysisActive || reorganizationActive)
            {
                return Results.Conflict(new ErrorResponse(
                    "A library scan, analysis, or reorganization copy is already running."));
            }

            var hasIndexedImages = await db.MediaItems.AnyAsync(
                item =>
                    item.LibraryRoot == root &&
                    item.MediaType == "image" &&
                    item.MarkedForDeletionUtc == null,
                cancellationToken);
            if (!hasIndexedImages)
            {
                return Results.Conflict(new ErrorResponse(
                    "Scan the selected library before checking photo quality."));
            }

            var job = new QualityAnalysisJob
            {
                Id = Guid.NewGuid(),
                LibraryRoot = root,
                Status = "Queued",
                CreatedUtc = DateTime.UtcNow
            };
            db.QualityAnalysisJobs.Add(job);
            await db.SaveChangesAsync(cancellationToken);
            await queue.QueueAsync(job.Id, cancellationToken);

            return Results.Accepted(
                $"/api/library/quality/{job.Id}",
                ToResponse(job));
        });

        app.MapGet("/api/library/quality/{id:guid}", async (
            Guid id,
            PhotoCatalogDbContext db,
            IConfiguration configuration,
            PhotoLibrarySelection librarySelection,
            CancellationToken cancellationToken) =>
        {
            var root = librarySelection.GetRoot(configuration);
            var job = await db.QualityAnalysisJobs.AsNoTracking()
                .SingleOrDefaultAsync(
                    item => item.Id == id && root != null && item.LibraryRoot == root,
                    cancellationToken);
            return job is null
                ? Results.NotFound()
                : Results.Ok(ToResponse(job));
        });

        app.MapPost("/api/library/quality/{id:guid}/cancel", async (
            Guid id,
            PhotoCatalogDbContext db,
            IConfiguration configuration,
            PhotoLibrarySelection librarySelection,
            QualityAnalysisQueue queue,
            CancellationToken cancellationToken) =>
        {
            var root = librarySelection.GetRoot(configuration);
            var job = await db.QualityAnalysisJobs.SingleOrDefaultAsync(
                item => item.Id == id && root != null && item.LibraryRoot == root,
                cancellationToken);
            if (job is null)
            {
                return Results.NotFound();
            }

            if (job.Status is not ("Queued" or "Running"))
            {
                return Results.Conflict(new ErrorResponse(
                    "This photo quality check is no longer active."));
            }

            queue.Cancel(id);
            return Results.Accepted($"/api/library/quality/{id}", ToResponse(job));
        });

        app.MapGet("/api/library/quality/{id:guid}/issues", async (
            Guid id,
            int? page,
            int? pageSize,
            PhotoCatalogDbContext db,
            IConfiguration configuration,
            PhotoLibrarySelection librarySelection,
            CancellationToken cancellationToken) =>
        {
            var pageNumber = page ?? 1;
            var size = pageSize ?? 30;
            if (pageNumber < 1 || size is < 1 or > 100)
            {
                return Results.BadRequest(new ErrorResponse(
                    "Page must be positive and pageSize must be between 1 and 100."));
            }

            if (pageNumber - 1 > int.MaxValue / size)
            {
                return Results.BadRequest(new ErrorResponse("The requested page is too large."));
            }

            var root = librarySelection.GetRoot(configuration);
            var job = await db.QualityAnalysisJobs.AsNoTracking()
                .SingleOrDefaultAsync(
                    item => item.Id == id && root != null && item.LibraryRoot == root,
                    cancellationToken);
            if (job is null)
            {
                return Results.NotFound();
            }

            if (job.Status != "Completed")
            {
                return Results.Conflict(new ErrorResponse(
                    "Quality results are available after the check completes."));
            }

            var query = db.QualityIssues.AsNoTracking()
                .Where(issue =>
                    issue.AnalysisJobId == id &&
                    issue.LibraryRoot == root &&
                    db.MediaItems.Any(photo =>
                        photo.Id == issue.MediaItemId &&
                        photo.LibraryRoot == root &&
                        photo.MarkedForDeletionUtc == null));
            var totalCount = await query.CountAsync(cancellationToken);
            var issues = await (
                from issue in query
                join photo in db.MediaItems.AsNoTracking()
                    on new { issue.MediaItemId, issue.LibraryRoot }
                    equals new { MediaItemId = photo.Id, photo.LibraryRoot }
                orderby issue.IssueType, issue.MetricValue, issue.CreatedUtc
                select new QualityIssueResponse(
                    issue.Id,
                    issue.IssueType,
                    issue.MetricValue,
                    new QualityPhotoResponse(
                        photo.Id,
                        photo.FileName,
                        photo.RelativePath,
                        photo.FileSize,
                        photo.Width,
                        photo.Height,
                        $"/api/photos/{photo.Id}/thumbnail",
                        $"/api/photos/{photo.Id}/original")))
                .Skip((pageNumber - 1) * size)
                .Take(size)
                .ToListAsync(cancellationToken);

            return Results.Ok(new QualityIssuePageResponse(
                issues,
                pageNumber,
                size,
                totalCount));
        });
    }

    private static QualityAnalysisJobResponse ToResponse(QualityAnalysisJob job) =>
        new(
            job.Id,
            job.Status,
            job.CreatedUtc,
            job.StartedUtc,
            job.CompletedUtc,
            job.DiscoveredCount,
            job.ProcessedCount,
            job.FoundCount,
            job.FailedCount,
            job.ErrorMessage);

    private sealed record ErrorResponse(string Message);

    private sealed record QualityAnalysisJobResponse(
        Guid Id,
        string Status,
        DateTime CreatedUtc,
        DateTime? StartedUtc,
        DateTime? CompletedUtc,
        int DiscoveredCount,
        int ProcessedCount,
        int FoundCount,
        int FailedCount,
        string? ErrorMessage);

    private sealed record QualityPhotoResponse(
        Guid Id,
        string FileName,
        string RelativePath,
        long FileSize,
        int? Width,
        int? Height,
        string ThumbnailUrl,
        string OriginalUrl);

    private sealed record QualityIssueResponse(
        Guid Id,
        string IssueType,
        double MetricValue,
        QualityPhotoResponse Photo);

    private sealed record QualityIssuePageResponse(
        IReadOnlyList<QualityIssueResponse> Items,
        int Page,
        int PageSize,
        int TotalCount);
}
