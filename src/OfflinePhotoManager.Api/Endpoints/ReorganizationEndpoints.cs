using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using OfflinePhotoManager.Api.Data;
using OfflinePhotoManager.Api.Services;

namespace OfflinePhotoManager.Api.Endpoints;

public static class ReorganizationEndpoints
{
    private const int MaximumAssignmentBatchSize = 100;

    public static void MapReorganizationEndpoints(this WebApplication app)
    {
        app.MapGet("/api/library/reorganization/plan", async (
            PhotoCatalogDbContext db,
            IConfiguration configuration,
            PhotoLibrarySelection librarySelection,
            CancellationToken cancellationToken) =>
        {
            var root = librarySelection.GetRoot(configuration);
            if (root is null)
            {
                return Results.Conflict(new ErrorResponse("Choose a photo library before creating a plan."));
            }

            var plan = await db.ReorganizationPlans.AsNoTracking()
                .SingleOrDefaultAsync(item => item.LibraryRoot == root, cancellationToken);
            var totalCount = await GetActiveMediaQuery(db, root).CountAsync(cancellationToken);
            var assignedCount = plan is null
                ? 0
                : await db.ReorganizationAssignments.CountAsync(
                    assignment =>
                        assignment.PlanId == plan.Id &&
                        db.MediaItems.Any(media =>
                            media.Id == assignment.MediaItemId &&
                            media.LibraryRoot == root &&
                            media.MarkedForDeletionUtc == null),
                    cancellationToken);
            var folders = plan is null
                ? Array.Empty<string>()
                : await db.ReorganizationFolders.AsNoTracking()
                    .Where(folder => folder.PlanId == plan.Id)
                    .OrderBy(folder => folder.RelativePath)
                    .Select(folder => folder.RelativePath)
                    .ToArrayAsync(cancellationToken);
            var latestJob = plan is null
                ? null
                : await db.ReorganizationCopyJobs.AsNoTracking()
                    .Where(job => job.PlanId == plan.Id)
                    .OrderByDescending(job => job.CreatedUtc)
                    .FirstOrDefaultAsync(cancellationToken);

            return Results.Ok(new ReorganizationPlanResponse(
                plan?.Id,
                plan?.TargetRoot,
                folders,
                assignedCount,
                totalCount,
                latestJob is null ? null : ToResponse(latestJob)));
        });

        app.MapPut("/api/library/reorganization/plan", async (
            [FromBody] SavePlanRequest request,
            PhotoCatalogDbContext db,
            IConfiguration configuration,
            PhotoCatalogPaths catalogPaths,
            PhotoLibrarySelection librarySelection,
            CancellationToken cancellationToken) =>
        {
            using var selectionLock = await librarySelection.AcquireLockAsync(cancellationToken);
            var root = librarySelection.GetRoot(configuration);
            if (root is null || !LibraryEndpoints.IsSafeRoot(root, catalogPaths))
            {
                return Results.Conflict(new ErrorResponse("Choose a safe photo library before creating a plan."));
            }

            var activeCopy = await db.ReorganizationCopyJobs.AnyAsync(
                job =>
                    job.LibraryRoot == root &&
                    (job.Status == "Queued" ||
                     job.Status == "Running" ||
                     job.Status == "Cancelling"),
                cancellationToken);
            if (activeCopy)
            {
                return Results.Conflict(new ErrorResponse("Wait for copying to finish or cancel it before editing the plan."));
            }

            var plan = await db.ReorganizationPlans.SingleOrDefaultAsync(
                item => item.LibraryRoot == root,
                cancellationToken);
            var currentTarget = plan?.TargetRoot;
            var allowExistingTarget = currentTarget is not null &&
                StringComparerForPaths.Equals(currentTarget, request.TargetRoot);
            if (!ReorganizationPathPolicy.TryNormalizeTargetRoot(
                    request.TargetRoot,
                    root,
                    catalogPaths,
                    allowExistingTarget,
                    out var targetRoot,
                    out var targetError))
            {
                return Results.BadRequest(new ErrorResponse(targetError!));
            }

            if (request.FolderPaths is null)
            {
                return Results.BadRequest(new ErrorResponse("Provide the destination folder tree."));
            }

            var folderPaths = new HashSet<string>(StringComparer.Ordinal);
            foreach (var requestedPath in request.FolderPaths)
            {
                if (!ReorganizationPathPolicy.TryNormalizeFolderPath(
                        requestedPath,
                        out var normalizedPath,
                        out var folderError))
                {
                    return Results.BadRequest(new ErrorResponse(folderError!));
                }

                var segments = normalizedPath.Split('/');
                for (var index = 1; index <= segments.Length; index++)
                {
                    folderPaths.Add(string.Join('/', segments.Take(index)));
                }
            }

            if (plan is not null)
            {
                var assignedFolderPaths = await db.ReorganizationAssignments
                    .Where(assignment => assignment.PlanId == plan.Id)
                    .Select(assignment => assignment.FolderPath)
                    .Distinct()
                    .ToListAsync(cancellationToken);
                if (assignedFolderPaths.Any(path => !folderPaths.Contains(path)))
                {
                    return Results.Conflict(new ErrorResponse(
                        "Unassign photos from a folder before removing it from the tree."));
                }
            }
            else
            {
                plan = new ReorganizationPlan
                {
                    Id = Guid.NewGuid(),
                    LibraryRoot = root,
                    TargetRoot = targetRoot,
                    CreatedUtc = DateTime.UtcNow,
                    UpdatedUtc = DateTime.UtcNow
                };
                db.ReorganizationPlans.Add(plan);
            }

            plan.TargetRoot = targetRoot;
            plan.UpdatedUtc = DateTime.UtcNow;
            var existingFolders = await db.ReorganizationFolders
                .Where(folder => folder.PlanId == plan.Id)
                .ToListAsync(cancellationToken);
            var removedFolders = existingFolders
                .Where(folder => !folderPaths.Contains(folder.RelativePath))
                .ToArray();
            db.ReorganizationFolders.RemoveRange(removedFolders);
            var existingPaths = existingFolders
                .Select(folder => folder.RelativePath)
                .ToHashSet(StringComparer.Ordinal);
            foreach (var folderPath in folderPaths)
            {
                if (!existingPaths.Contains(folderPath))
                {
                    db.ReorganizationFolders.Add(new ReorganizationFolder
                    {
                        PlanId = plan.Id,
                        RelativePath = folderPath
                    });
                }
            }

            await db.SaveChangesAsync(cancellationToken);
            return Results.Ok(new ReorganizationPlanSavedResponse(
                plan.Id,
                plan.TargetRoot,
                folderPaths.OrderBy(path => path, StringComparer.Ordinal).ToArray()));
        });

        app.MapGet("/api/library/reorganization/photos", async (
            int? page,
            int? pageSize,
            string? filter,
            DateOnly? date,
            DateOnly? fromDate,
            DateOnly? toDate,
            Guid? personId,
            string? mediaType,
            PhotoCatalogDbContext db,
            IConfiguration configuration,
            PhotoLibrarySelection librarySelection,
            CancellationToken cancellationToken) =>
        {
            var pageNumber = page ?? 1;
            var size = pageSize ?? 60;
            if (pageNumber < 1 || size is < 1 or > 100 ||
                pageNumber - 1 > int.MaxValue / size)
            {
                return Results.BadRequest(new ErrorResponse(
                    "Page must be positive, pageSize must be between 1 and 100, and the requested page must be in range."));
            }

            if (filter is not (null or "unassigned"))
            {
                return Results.BadRequest(new ErrorResponse("The requested photo filter is not supported."));
            }

            if (mediaType is not (null or "image" or "video"))
            {
                return Results.BadRequest(new ErrorResponse("mediaType must be 'image' or 'video'."));
            }

            var root = librarySelection.GetRoot(configuration);
            if (root is null)
            {
                return Results.Conflict(new ErrorResponse("Choose a photo library before reviewing a plan."));
            }

            var planId = await db.ReorganizationPlans.AsNoTracking()
                .Where(plan => plan.LibraryRoot == root)
                .Select(plan => (Guid?)plan.Id)
                .SingleOrDefaultAsync(cancellationToken);
            var query = GetActiveMediaQuery(db, root);
            if (filter == "unassigned")
            {
                query = query.Where(media =>
                    planId == null ||
                    !db.ReorganizationAssignments.Any(assignment =>
                        assignment.PlanId == planId &&
                        assignment.MediaItemId == media.Id));
            }

            if (mediaType is not null)
            {
                query = query.Where(media => media.MediaType == mediaType);
            }

            if (personId is { } selectedPersonId)
            {
                query = query.Where(media =>
                    db.People.Any(person =>
                        person.Id == selectedPersonId &&
                        person.LibraryRoot == root) &&
                    db.PhotoPeople.Any(photoPerson =>
                        photoPerson.MediaItemId == media.Id &&
                        photoPerson.PersonId == selectedPersonId));
            }

            var filtered = LibraryEndpoints.ApplyDateFilter(query, date, fromDate, toDate);
            if (filtered.Error is not null)
            {
                return Results.BadRequest(new ErrorResponse(filtered.Error));
            }

            query = filtered.Query;
            var totalCount = await query.CountAsync(cancellationToken);
            var items = await query
                .OrderByDescending(item => item.DateTakenUtc.HasValue)
                .ThenByDescending(item => item.DateTakenUtc)
                .ThenByDescending(item => item.LastModifiedUtc)
                .ThenBy(item => item.Id)
                .Skip((pageNumber - 1) * size)
                .Take(size)
                .Select(item => new ReorganizationPhotoResponse(
                    item.Id,
                    item.FileName,
                    item.RelativePath,
                    item.MediaType,
                    item.FileSize,
                    item.DateTakenUtc,
                    item.LastModifiedUtc,
                    item.Width,
                    item.Height,
                    item.ThumbnailFileName == null
                        ? null
                        : $"/api/photos/{item.Id}/thumbnail",
                    item.MediaType == "image"
                        ? $"/api/photos/{item.Id}/original"
                        : null,
                    item.ProcessingError,
                    planId == null
                        ? null
                        : db.ReorganizationAssignments
                            .Where(assignment =>
                                assignment.PlanId == planId &&
                                assignment.MediaItemId == item.Id)
                            .Select(assignment => assignment.FolderPath)
                            .FirstOrDefault()))
                .ToListAsync(cancellationToken);

            return Results.Ok(new ReorganizationPhotoPageResponse(
                items,
                pageNumber,
                size,
                totalCount));
        });

        app.MapPut("/api/library/reorganization/assignments", async (
            [FromBody] SavePlanAssignmentsRequest request,
            PhotoCatalogDbContext db,
            IConfiguration configuration,
            PhotoLibrarySelection librarySelection,
            CancellationToken cancellationToken) =>
        {
            var root = librarySelection.GetRoot(configuration);
            if (root is null)
            {
                return Results.Conflict(new ErrorResponse("Choose a photo library before assigning photos."));
            }

            var ids = request.MediaItemIds?.Distinct().ToArray() ?? [];
            if (ids.Length is < 1 or > MaximumAssignmentBatchSize)
            {
                return Results.BadRequest(new ErrorResponse(
                    $"Select between 1 and {MaximumAssignmentBatchSize} photos at a time."));
            }

            var plan = await db.ReorganizationPlans.SingleOrDefaultAsync(
                item => item.LibraryRoot == root,
                cancellationToken);
            if (plan is null)
            {
                return Results.Conflict(new ErrorResponse("Choose a destination before assigning photos."));
            }

            var activeCopy = await db.ReorganizationCopyJobs.AnyAsync(
                job =>
                    job.PlanId == plan.Id &&
                    (job.Status == "Queued" ||
                     job.Status == "Running" ||
                     job.Status == "Cancelling"),
                cancellationToken);
            if (activeCopy)
            {
                return Results.Conflict(new ErrorResponse("Wait for copying to finish or cancel it before changing assignments."));
            }

            string? folderPath = null;
            if (request.FolderPath is not null)
            {
                if (!ReorganizationPathPolicy.TryNormalizeFolderPath(
                        request.FolderPath,
                        out folderPath,
                        out var folderError))
                {
                    return Results.BadRequest(new ErrorResponse(folderError!));
                }

                if (!await db.ReorganizationFolders.AnyAsync(
                        folder =>
                            folder.PlanId == plan.Id &&
                            folder.RelativePath == folderPath,
                        cancellationToken))
                {
                    return Results.BadRequest(new ErrorResponse(
                        "Choose a folder from the destination tree."));
                }
            }

            var validMediaCount = await GetActiveMediaQuery(db, root)
                .CountAsync(media => ids.Contains(media.Id), cancellationToken);
            if (validMediaCount != ids.Length)
            {
                return Results.BadRequest(new ErrorResponse(
                    "One or more selected photos are no longer available in the active library."));
            }

            var existingAssignments = await db.ReorganizationAssignments
                .Where(assignment =>
                    assignment.PlanId == plan.Id &&
                    ids.Contains(assignment.MediaItemId))
                .ToListAsync(cancellationToken);
            var assignedIds = existingAssignments
                .Select(assignment => assignment.MediaItemId)
                .ToHashSet();
            foreach (var assignment in existingAssignments)
            {
                if (folderPath is null)
                {
                    db.ReorganizationAssignments.Remove(assignment);
                }
                else
                {
                    assignment.FolderPath = folderPath;
                }
            }

            if (folderPath is not null)
            {
                foreach (var mediaItemId in ids.Where(id => !assignedIds.Contains(id)))
                {
                    db.ReorganizationAssignments.Add(new ReorganizationAssignment
                    {
                        PlanId = plan.Id,
                        MediaItemId = mediaItemId,
                        FolderPath = folderPath
                    });
                }
            }

            plan.UpdatedUtc = DateTime.UtcNow;
            await db.SaveChangesAsync(cancellationToken);
            return Results.NoContent();
        });

        app.MapPost("/api/library/reorganization/copy", async (
            [FromBody] ConfirmCopyRequest request,
            PhotoCatalogDbContext db,
            IConfiguration configuration,
            PhotoCatalogPaths catalogPaths,
            PhotoLibrarySelection librarySelection,
            ReorganizationCopyQueue queue,
            CancellationToken cancellationToken) =>
        {
            if (!request.Confirmed)
            {
                return Results.BadRequest(new ErrorResponse(
                    "Confirm the copy warning before creating the destination structure."));
            }

            using var selectionLock = await librarySelection.AcquireLockAsync(cancellationToken);
            var root = librarySelection.GetRoot(configuration);
            if (root is null || !LibraryEndpoints.IsSafeRoot(root, catalogPaths))
            {
                return Results.Conflict(new ErrorResponse("Choose a safe photo library before copying."));
            }

            var plan = await db.ReorganizationPlans.SingleOrDefaultAsync(
                item => item.LibraryRoot == root,
                cancellationToken);
            if (plan is null)
            {
                return Results.Conflict(new ErrorResponse("Save a destination and folder tree before copying."));
            }

            if (await HasActiveOperationAsync(db, cancellationToken))
            {
                return Results.Conflict(new ErrorResponse(
                    "Wait for the current scan, analysis, or copy to finish before starting another copy."));
            }

            if (!ReorganizationPathPolicy.TryNormalizeTargetRoot(
                    plan.TargetRoot,
                    root,
                    catalogPaths,
                    allowExisting: false,
                    out var targetRoot,
                    out var targetError))
            {
                return Results.Conflict(new ErrorResponse(targetError!));
            }

            var totalCount = await GetActiveMediaQuery(db, root).CountAsync(cancellationToken);
            if (totalCount == 0)
            {
                return Results.Conflict(new ErrorResponse("The selected library has no available photos or videos."));
            }

            var unassignedCount = await GetActiveMediaQuery(db, root)
                .CountAsync(
                    media => !db.ReorganizationAssignments.Any(assignment =>
                        assignment.PlanId == plan.Id &&
                        assignment.MediaItemId == media.Id),
                    cancellationToken);
            if (unassignedCount > 0)
            {
                return Results.Conflict(new ErrorResponse(
                    $"Assign all {totalCount} photos and videos before copying. {unassignedCount} remain unassigned."));
            }

            var brokenAssignments = await db.ReorganizationAssignments.AnyAsync(
                assignment =>
                    assignment.PlanId == plan.Id &&
                    !db.ReorganizationFolders.Any(folder =>
                        folder.PlanId == assignment.PlanId &&
                        folder.RelativePath == assignment.FolderPath),
                cancellationToken);
            if (brokenAssignments)
            {
                return Results.Conflict(new ErrorResponse(
                    "Some assignments point to folders outside the destination tree. Review the plan before copying."));
            }

            var assigned = await (
                from assignment in db.ReorganizationAssignments.AsNoTracking()
                join media in db.MediaItems.AsNoTracking()
                    on assignment.MediaItemId equals media.Id
                where assignment.PlanId == plan.Id &&
                      media.LibraryRoot == root &&
                      media.MarkedForDeletionUtc == null
                select new { assignment.FolderPath, media.RelativePath, media.FileSize })
                .ToListAsync(cancellationToken);
            foreach (var entry in assigned)
            {
                var name = Path.GetFileName(entry.RelativePath);
                var destination = string.IsNullOrEmpty(entry.FolderPath)
                    ? name
                    : $"{entry.FolderPath}/{name}";
                // Reserve room for a collision suffix such as " (12)" and a ".xmp" sidecar.
                if (!ReorganizationPathPolicy.TryValidateLength(targetRoot, destination, 10, out var lengthError))
                {
                    return Results.Conflict(new ErrorResponse(lengthError!));
                }
            }

            if (!ReorganizationPathPolicy.TryEnsureFreeSpace(
                    targetRoot,
                    assigned.Sum(entry => entry.FileSize),
                    out var spaceError))
            {
                return Results.Conflict(new ErrorResponse(spaceError!));
            }

            var job = new ReorganizationCopyJob
            {
                Id = Guid.NewGuid(),
                PlanId = plan.Id,
                LibraryRoot = root,
                TargetRoot = targetRoot,
                Status = "Queued",
                CreatedUtc = DateTime.UtcNow,
                TotalCount = totalCount
            };
            db.ReorganizationCopyJobs.Add(job);
            await db.SaveChangesAsync(cancellationToken);
            await queue.QueueAsync(job.Id, CancellationToken.None);
            return Results.Accepted(
                $"/api/library/reorganization/copy/{job.Id}",
                ToResponse(job));
        });

        app.MapGet("/api/library/reorganization/copy/{jobId:guid}", async (
            Guid jobId,
            PhotoCatalogDbContext db,
            IConfiguration configuration,
            PhotoLibrarySelection librarySelection,
            CancellationToken cancellationToken) =>
        {
            var root = librarySelection.GetRoot(configuration);
            var job = await db.ReorganizationCopyJobs.AsNoTracking()
                .SingleOrDefaultAsync(
                    item => item.Id == jobId && root != null && item.LibraryRoot == root,
                    cancellationToken);
            return job is null ? Results.NotFound() : Results.Ok(ToResponse(job));
        });

        app.MapGet("/api/library/reorganization/copy/{jobId:guid}/errors", async (
            Guid jobId,
            int? page,
            int? pageSize,
            PhotoCatalogDbContext db,
            IConfiguration configuration,
            PhotoLibrarySelection librarySelection,
            CancellationToken cancellationToken) =>
        {
            var pageNumber = page ?? 1;
            var size = pageSize ?? 20;
            if (pageNumber < 1 || size is < 1 or > 100 ||
                pageNumber - 1 > int.MaxValue / size)
            {
                return Results.BadRequest(new ErrorResponse(
                    "Page must be positive and pageSize must be between 1 and 100."));
            }

            var root = librarySelection.GetRoot(configuration);
            var jobExists = await db.ReorganizationCopyJobs.AnyAsync(
                item => item.Id == jobId && root != null && item.LibraryRoot == root,
                cancellationToken);
            if (!jobExists)
            {
                return Results.NotFound();
            }

            var query = db.ReorganizationCopyJobItems.AsNoTracking()
                .Where(item => item.JobId == jobId && item.Status == "Failed");
            var totalCount = await query.CountAsync(cancellationToken);
            var items = await query
                .OrderBy(item => item.SourceRelativePath)
                .Skip((pageNumber - 1) * size)
                .Take(size)
                .Select(item => new ReorganizationCopyErrorResponse(
                    item.SourceRelativePath,
                    item.DestinationRelativePath,
                    item.ErrorMessage ?? "The file could not be copied."))
                .ToListAsync(cancellationToken);
            return Results.Ok(new ReorganizationCopyErrorPageResponse(
                items,
                pageNumber,
                size,
                totalCount));
        });

        app.MapPost("/api/library/reorganization/copy/{jobId:guid}/cancel", async (
            Guid jobId,
            PhotoCatalogDbContext db,
            IConfiguration configuration,
            PhotoLibrarySelection librarySelection,
            ReorganizationCopyQueue queue,
            CancellationToken cancellationToken) =>
        {
            var root = librarySelection.GetRoot(configuration);
            var job = await db.ReorganizationCopyJobs.SingleOrDefaultAsync(
                item => item.Id == jobId && root != null && item.LibraryRoot == root,
                cancellationToken);
            if (job is null)
            {
                return Results.NotFound();
            }

            if (job.Status is not ("Queued" or "Running"))
            {
                return Results.Conflict(new ErrorResponse("This copy job is no longer active."));
            }

            job.Status = "Cancelling";
            await db.SaveChangesAsync(cancellationToken);
            queue.Cancel(job.Id);
            return Results.Accepted(
                $"/api/library/reorganization/copy/{job.Id}",
                ToResponse(job));
        });

        app.MapPost("/api/library/reorganization/copy/{jobId:guid}/resume", async (
            Guid jobId,
            PhotoCatalogDbContext db,
            IConfiguration configuration,
            PhotoCatalogPaths catalogPaths,
            PhotoLibrarySelection librarySelection,
            ReorganizationCopyQueue queue,
            CancellationToken cancellationToken) =>
        {
            using var selectionLock = await librarySelection.AcquireLockAsync(cancellationToken);
            var root = librarySelection.GetRoot(configuration);
            if (root is null)
            {
                return Results.Conflict(new ErrorResponse("Choose the original photo library before resuming."));
            }

            if (await HasActiveOperationAsync(db, cancellationToken))
            {
                return Results.Conflict(new ErrorResponse(
                    "Wait for the current scan, analysis, or copy to finish before resuming this job."));
            }

            var job = await db.ReorganizationCopyJobs.SingleOrDefaultAsync(
                item => item.Id == jobId && item.LibraryRoot == root,
                cancellationToken);
            if (job is null)
            {
                return Results.NotFound();
            }

            if (job.Status is not ("Cancelled" or "Interrupted" or "Failed" or "CompletedWithErrors"))
            {
                return Results.Conflict(new ErrorResponse("This copy job cannot be resumed in its current state."));
            }

            if (!ReorganizationPathPolicy.TryNormalizeTargetRoot(
                    job.TargetRoot,
                    root,
                    catalogPaths,
                    allowExisting: job.StartedUtc is not null,
                    out var targetRoot,
                    out var targetError))
            {
                return Results.Conflict(new ErrorResponse(targetError!));
            }

            job.TargetRoot = targetRoot;
            var items = await db.ReorganizationCopyJobItems
                .Where(item => item.JobId == job.Id)
                .ToListAsync(cancellationToken);
            foreach (var item in items.Where(item => item.Status != "Completed"))
            {
                item.Status = "Pending";
                item.ErrorMessage = null;
            }

            job.CopiedCount = items.Count(item => item.Status == "Completed");
            job.ProcessedCount = job.CopiedCount;
            job.FailedCount = 0;
            job.Status = "Queued";
            job.CompletedUtc = null;
            job.ErrorMessage = null;
            await db.SaveChangesAsync(cancellationToken);
            await queue.QueueAsync(job.Id, CancellationToken.None);
            return Results.Accepted(
                $"/api/library/reorganization/copy/{job.Id}",
                ToResponse(job));
        });
    }

    private static IQueryable<MediaItem> GetActiveMediaQuery(
        PhotoCatalogDbContext db,
        string root) =>
        db.MediaItems.AsNoTracking()
            .Where(item => item.LibraryRoot == root && item.MarkedForDeletionUtc == null);

    private static async Task<bool> HasActiveOperationAsync(
        PhotoCatalogDbContext db,
        CancellationToken cancellationToken) =>
        await db.IndexJobs.AnyAsync(
            job => job.Status == "Queued" || job.Status == "Running",
            cancellationToken) ||
        await db.DuplicateAnalysisJobs.AnyAsync(
            job => job.Status == "Queued" || job.Status == "Running",
            cancellationToken) ||
        await db.QualityAnalysisJobs.AnyAsync(
            job => job.Status == "Queued" || job.Status == "Running",
            cancellationToken) ||
        await db.PeopleAnalysisJobs.AnyAsync(
            job => job.Status == "Queued" || job.Status == "Running",
            cancellationToken) ||
        await db.ReorganizationCopyJobs.AnyAsync(
            job =>
                job.Status == "Queued" ||
                job.Status == "Running" ||
                job.Status == "Cancelling",
            cancellationToken);

    private static ReorganizationCopyJobResponse ToResponse(ReorganizationCopyJob job) =>
        new(
            job.Id,
            job.Status,
            job.TargetRoot,
            job.CreatedUtc,
            job.StartedUtc,
            job.CompletedUtc,
            job.TotalCount,
            job.ProcessedCount,
            job.CopiedCount,
            job.FailedCount,
            job.ErrorMessage);

    private static StringComparer StringComparerForPaths =>
        OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    private sealed record ErrorResponse(string Message);
    private sealed record SavePlanRequest(string? TargetRoot, IReadOnlyList<string>? FolderPaths);
    private sealed record SavePlanAssignmentsRequest(Guid[]? MediaItemIds, string? FolderPath);
    private sealed record ConfirmCopyRequest(bool Confirmed);
    private sealed record ReorganizationPlanSavedResponse(
        Guid Id,
        string TargetRoot,
        IReadOnlyList<string> FolderPaths);
    private sealed record ReorganizationPlanResponse(
        Guid? Id,
        string? TargetRoot,
        IReadOnlyList<string> FolderPaths,
        int AssignedCount,
        int TotalCount,
        ReorganizationCopyJobResponse? LatestCopyJob);
    private sealed record ReorganizationPhotoResponse(
        Guid Id,
        string FileName,
        string RelativePath,
        string MediaType,
        long FileSize,
        DateTime? DateTakenUtc,
        DateTime LastModifiedUtc,
        int? Width,
        int? Height,
        string? ThumbnailUrl,
        string? OriginalUrl,
        string? ProcessingError,
        string? DestinationFolder);
    private sealed record ReorganizationPhotoPageResponse(
        IReadOnlyList<ReorganizationPhotoResponse> Items,
        int Page,
        int PageSize,
        int TotalCount);
    private sealed record ReorganizationCopyJobResponse(
        Guid Id,
        string Status,
        string TargetRoot,
        DateTime CreatedUtc,
        DateTime? StartedUtc,
        DateTime? CompletedUtc,
        int TotalCount,
        int ProcessedCount,
        int CopiedCount,
        int FailedCount,
        string? ErrorMessage);
    private sealed record ReorganizationCopyErrorResponse(
        string SourceRelativePath,
        string DestinationRelativePath,
        string ErrorMessage);
    private sealed record ReorganizationCopyErrorPageResponse(
        IReadOnlyList<ReorganizationCopyErrorResponse> Items,
        int Page,
        int PageSize,
        int TotalCount);
}
