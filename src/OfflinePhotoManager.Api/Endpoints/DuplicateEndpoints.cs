using Microsoft.EntityFrameworkCore;
using OfflinePhotoManager.Api.Data;
using OfflinePhotoManager.Api.Services;

namespace OfflinePhotoManager.Api.Endpoints;

public static class DuplicateEndpoints
{
    public static void MapDuplicateEndpoints(this WebApplication app)
    {
        app.MapPost("/api/library/duplicates", async (
            PhotoCatalogDbContext db,
            IConfiguration configuration,
            PhotoCatalogPaths catalogPaths,
            PhotoLibrarySelection librarySelection,
            DuplicateAnalysisQueue queue,
            CancellationToken cancellationToken) =>
        {
            using var selectionLock = await librarySelection.AcquireLockAsync(cancellationToken);
            var root = librarySelection.GetRoot(configuration);
            if (root is null || !LibraryEndpoints.IsSafeRoot(root, catalogPaths))
            {
                return Results.Conflict(new ErrorResponse(
                    "Choose an existing photo library folder before analyzing duplicates."));
            }

            var scanActive = await db.IndexJobs.AnyAsync(
                job => job.Status == "Queued" || job.Status == "Running",
                cancellationToken);
            var analysisActive = await db.DuplicateAnalysisJobs.AnyAsync(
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
            if (scanActive || analysisActive || qualityAnalysisActive ||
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
                    "Scan the selected library before starting duplicate analysis."));
            }

            var job = new DuplicateAnalysisJob
            {
                Id = Guid.NewGuid(),
                LibraryRoot = root,
                Status = "Queued",
                CreatedUtc = DateTime.UtcNow
            };
            db.DuplicateAnalysisJobs.Add(job);
            await db.SaveChangesAsync(cancellationToken);
            await queue.QueueAsync(job.Id, cancellationToken);

            return Results.Accepted(
                $"/api/library/duplicates/{job.Id}",
                ToResponse(job));
        });

        app.MapGet("/api/library/duplicates/{id:guid}", async (
            Guid id,
            PhotoCatalogDbContext db,
            IConfiguration configuration,
            PhotoLibrarySelection librarySelection,
            CancellationToken cancellationToken) =>
        {
            var root = librarySelection.GetRoot(configuration);
            var job = await db.DuplicateAnalysisJobs.AsNoTracking()
                .SingleOrDefaultAsync(
                    item => item.Id == id && root != null && item.LibraryRoot == root,
                    cancellationToken);
            return job is null
                ? Results.NotFound()
                : Results.Ok(ToResponse(job));
        });

        app.MapPost("/api/library/duplicates/{id:guid}/cancel", async (
            Guid id,
            PhotoCatalogDbContext db,
            IConfiguration configuration,
            PhotoLibrarySelection librarySelection,
            DuplicateAnalysisQueue queue,
            CancellationToken cancellationToken) =>
        {
            var root = librarySelection.GetRoot(configuration);
            var job = await db.DuplicateAnalysisJobs.SingleOrDefaultAsync(
                item => item.Id == id && root != null && item.LibraryRoot == root,
                cancellationToken);
            if (job is null)
            {
                return Results.NotFound();
            }

            if (job.Status is not ("Queued" or "Running"))
            {
                return Results.Conflict(new ErrorResponse(
                    "This duplicate analysis is no longer active."));
            }

            queue.Cancel(id);
            return Results.Accepted($"/api/library/duplicates/{id}", ToResponse(job));
        });

        app.MapGet("/api/library/duplicates/{id:guid}/suggestions", async (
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
            var job = await db.DuplicateAnalysisJobs.AsNoTracking()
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
                    "Duplicate suggestions are available after analysis completes."));
            }

            var query = db.DuplicateSuggestions.AsNoTracking()
                .Where(item =>
                    item.AnalysisJobId == id &&
                    item.LibraryRoot == root &&
                    db.MediaItems.Any(photo =>
                        photo.Id == item.FirstMediaItemId &&
                        photo.LibraryRoot == root &&
                        photo.MarkedForDeletionUtc == null) &&
                    db.MediaItems.Any(photo =>
                        photo.Id == item.SecondMediaItemId &&
                        photo.LibraryRoot == root &&
                        photo.MarkedForDeletionUtc == null));
            var totalCount = await query.CountAsync(cancellationToken);
            var suggestions = await query
                .OrderBy(item => item.MatchType == "Exact" ? 0 : 1)
                .ThenBy(item => item.CreatedUtc)
                .ThenBy(item => item.Id)
                .Skip((pageNumber - 1) * size)
                .Take(size)
                .ToListAsync(cancellationToken);
            var mediaIds = suggestions
                .SelectMany(item => new[] { item.FirstMediaItemId, item.SecondMediaItemId })
                .Distinct()
                .ToArray();
            var mediaById = await db.MediaItems.AsNoTracking()
                .Where(item => item.LibraryRoot == root && mediaIds.Contains(item.Id))
                .ToDictionaryAsync(item => item.Id, cancellationToken);

            var response = suggestions
                .Where(item => mediaById.ContainsKey(item.FirstMediaItemId) &&
                               mediaById.ContainsKey(item.SecondMediaItemId))
                .Select(item => new DuplicateSuggestionResponse(
                    item.Id,
                    item.MatchType,
                    item.HammingDistance,
                    item.ReviewDecision,
                    ToPhotoSummary(mediaById[item.FirstMediaItemId]),
                    ToPhotoSummary(mediaById[item.SecondMediaItemId])))
                .ToArray();

            return Results.Ok(new DuplicateSuggestionPageResponse(
                response,
                pageNumber,
                size,
                totalCount));
        });

        app.MapPost("/api/library/duplicates/suggestions/{id:guid}/review", async (
            Guid id,
            ReviewRequest request,
            PhotoCatalogDbContext db,
            IConfiguration configuration,
            PhotoLibrarySelection librarySelection,
            CancellationToken cancellationToken) =>
        {
            if (request.Decision is not ("Duplicate" or "NotDuplicate"))
            {
                return Results.BadRequest(new ErrorResponse(
                    "Decision must be Duplicate or NotDuplicate."));
            }

            var root = librarySelection.GetRoot(configuration);
            var suggestion = await db.DuplicateSuggestions.SingleOrDefaultAsync(
                item => item.Id == id && root != null && item.LibraryRoot == root,
                cancellationToken);
            if (suggestion is null)
            {
                return Results.NotFound();
            }

            var analysisCompleted = await db.DuplicateAnalysisJobs.AnyAsync(
                job => job.Id == suggestion.AnalysisJobId &&
                       job.LibraryRoot == root &&
                       job.Status == "Completed",
                cancellationToken);
            if (!analysisCompleted)
            {
                return Results.Conflict(new ErrorResponse(
                    "Suggestions can be reviewed after duplicate analysis completes."));
            }

            suggestion.ReviewDecision = request.Decision;
            suggestion.ReviewedUtc = DateTime.UtcNow;
            await db.SaveChangesAsync(cancellationToken);
            return Results.Ok(new ReviewResponse(
                suggestion.Id,
                suggestion.ReviewDecision,
                suggestion.ReviewedUtc.Value));
        });
    }

    private static PhotoSummaryResponse ToPhotoSummary(MediaItem item) =>
        new(
            item.Id,
            item.FileName,
            item.RelativePath,
            item.FileSize,
            item.Width,
            item.Height,
            $"/api/photos/{item.Id}/thumbnail",
            $"/api/photos/{item.Id}/original");

    private static DuplicateAnalysisJobResponse ToResponse(DuplicateAnalysisJob job) =>
        new(
            job.Id,
            job.Status,
            job.CreatedUtc,
            job.StartedUtc,
            job.CompletedUtc,
            job.DiscoveredCount,
            job.ProcessedCount,
            job.FailedCount,
            job.ErrorMessage,
            DuplicateAnalysisWorker.MaximumVisualDistance);

    private sealed record ErrorResponse(string Message);
    private sealed record ReviewRequest(string? Decision);
    private sealed record ReviewResponse(Guid Id, string? Decision, DateTime ReviewedUtc);

    private sealed record DuplicateAnalysisJobResponse(
        Guid Id,
        string Status,
        DateTime CreatedUtc,
        DateTime? StartedUtc,
        DateTime? CompletedUtc,
        int DiscoveredCount,
        int ProcessedCount,
        int FailedCount,
        string? ErrorMessage,
        int MaximumVisualDistance);

    private sealed record PhotoSummaryResponse(
        Guid Id,
        string FileName,
        string RelativePath,
        long FileSize,
        int? Width,
        int? Height,
        string ThumbnailUrl,
        string OriginalUrl);

    private sealed record DuplicateSuggestionResponse(
        Guid Id,
        string MatchType,
        int? HammingDistance,
        string? ReviewDecision,
        PhotoSummaryResponse First,
        PhotoSummaryResponse Second);

    private sealed record DuplicateSuggestionPageResponse(
        IReadOnlyList<DuplicateSuggestionResponse> Items,
        int Page,
        int PageSize,
        int TotalCount);
}
