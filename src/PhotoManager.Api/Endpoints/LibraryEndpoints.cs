using Microsoft.EntityFrameworkCore;
using PhotoManager.Api.Data;
using PhotoManager.Api.Services;

namespace PhotoManager.Api.Endpoints;

public static class LibraryEndpoints
{
    public static void MapLibraryEndpoints(this WebApplication app)
    {
        app.MapGet("/api/library", async (
            PhotoCatalogDbContext db,
            IConfiguration configuration,
            PhotoCatalogPaths catalogPaths,
            PhotoLibrarySelection librarySelection,
            CancellationToken cancellationToken) =>
        {
            var root = librarySelection.GetRoot(configuration);
            return Results.Ok(await GetLibraryStatusAsync(
                db,
                root,
                catalogPaths,
                cancellationToken));
        });

        app.MapGet("/api/library/directories", (string? path) =>
        {
            string directory;
            try
            {
                directory = Path.GetFullPath(
                    string.IsNullOrWhiteSpace(path)
                        ? Path.GetPathRoot(Environment.CurrentDirectory)!
                        : path);
            }
            catch (Exception exception) when (
                exception is ArgumentException or
                NotSupportedException or
                PathTooLongException)
            {
                return Results.BadRequest(new ErrorResponse("The requested folder path is invalid."));
            }

            if (!IsSafeBrowseLocation(directory))
            {
                return Results.BadRequest(new ErrorResponse(
                    "This folder is unavailable, is a symbolic link, or is a protected system directory."));
            }

            try
            {
                var directories = Directory.EnumerateDirectories(directory)
                    .Select(child => new DirectoryEntryResponse(
                        Path.GetFileName(child),
                        Path.GetFullPath(child)))
                    .Where(child => IsSafeBrowseLocation(child.Path))
                    .OrderBy(child => child.Name, StringComparer.OrdinalIgnoreCase)
                    .ToArray();
                var parent = Directory.GetParent(directory)?.FullName;

                return Results.Ok(new DirectoryListingResponse(
                    directory,
                    parent,
                    directories));
            }
            catch (UnauthorizedAccessException)
            {
                return Results.Problem(
                    "The application does not have permission to browse this folder.",
                    statusCode: StatusCodes.Status403Forbidden);
            }
            catch (IOException)
            {
                return Results.Problem(
                    "The folder could not be read. It may have become unavailable.",
                    statusCode: StatusCodes.Status500InternalServerError);
            }
        });

        app.MapPost("/api/library/selection", async (
            LibrarySelectionRequest request,
            PhotoCatalogDbContext db,
            IConfiguration configuration,
            PhotoCatalogPaths catalogPaths,
            PhotoLibrarySelection librarySelection,
            CancellationToken cancellationToken) =>
        {
            if (string.IsNullOrWhiteSpace(request.RootPath) ||
                !Path.IsPathFullyQualified(request.RootPath))
            {
                return Results.BadRequest(new ErrorResponse(
                    "Choose an existing absolute folder path."));
            }

            string root;
            try
            {
                root = Path.GetFullPath(request.RootPath);
            }
            catch (Exception exception) when (
                exception is ArgumentException or
                NotSupportedException or
                PathTooLongException)
            {
                return Results.BadRequest(new ErrorResponse("The selected folder path is invalid."));
            }

            if (!IsSafeRoot(root, catalogPaths))
            {
                return Results.BadRequest(new ErrorResponse(
                    "Choose an existing folder that is not a symbolic link and does not contain app data."));
            }

            using var selectionLock = await librarySelection.AcquireLockAsync(cancellationToken);
            var active = await db.IndexJobs.AnyAsync(
                job => job.Status == "Queued" || job.Status == "Running",
                cancellationToken);
            if (active)
            {
                return Results.Conflict(new ErrorResponse(
                    "The selected library cannot be changed while a scan is active."));
            }

            await librarySelection.SaveRootAsync(root, cancellationToken);
            return Results.Ok(await GetLibraryStatusAsync(
                db,
                librarySelection.GetRoot(configuration),
                catalogPaths,
                cancellationToken));
        });

        app.MapPost("/api/library/scans", async (
            PhotoCatalogDbContext db,
            IConfiguration configuration,
            PhotoCatalogPaths catalogPaths,
            PhotoLibrarySelection librarySelection,
            IndexScanQueue queue,
            CancellationToken cancellationToken) =>
        {
            using var selectionLock = await librarySelection.AcquireLockAsync(cancellationToken);
            var configuredRoot = librarySelection.GetRoot(configuration);
            if (configuredRoot is null || !IsSafeRoot(configuredRoot, catalogPaths))
            {
                return Results.Conflict(new ErrorResponse(
                    "Choose an existing photo library folder in the app before scanning."));
            }

            var active = await db.IndexJobs.AnyAsync(
                job => job.Status == "Queued" || job.Status == "Running",
                cancellationToken);
            if (active)
            {
                return Results.Conflict(new ErrorResponse("A library scan is already running."));
            }

            var job = new IndexJob
            {
                Id = Guid.NewGuid(),
                LibraryRoot = configuredRoot,
                Status = "Queued",
                CreatedUtc = DateTime.UtcNow
            };
            db.IndexJobs.Add(job);
            await db.SaveChangesAsync(cancellationToken);
            await queue.QueueAsync(job.Id, cancellationToken);

            return Results.Accepted(
                $"/api/library/scans/{job.Id}",
                ToResponse(job));
        });

        app.MapGet("/api/library/scans/{id:guid}", async (
            Guid id,
            PhotoCatalogDbContext db,
            CancellationToken cancellationToken) =>
        {
            var job = await db.IndexJobs.AsNoTracking()
                .SingleOrDefaultAsync(item => item.Id == id, cancellationToken);
            return job is null
                ? Results.NotFound()
                : Results.Ok(ToResponse(job));
        });

        app.MapPost("/api/library/scans/{id:guid}/cancel", async (
            Guid id,
            PhotoCatalogDbContext db,
            IndexScanQueue queue,
            CancellationToken cancellationToken) =>
        {
            var job = await db.IndexJobs.SingleOrDefaultAsync(
                item => item.Id == id,
                cancellationToken);
            if (job is null)
            {
                return Results.NotFound();
            }

            if (job.Status is not ("Queued" or "Running"))
            {
                return Results.Conflict(new ErrorResponse("This scan is no longer active."));
            }

            queue.Cancel(id);
            return Results.Accepted($"/api/library/scans/{id}", ToResponse(job));
        });

        app.MapGet("/api/photos", async (
            int? page,
            int? pageSize,
            PhotoCatalogDbContext db,
            IConfiguration configuration,
            PhotoLibrarySelection librarySelection,
            CancellationToken cancellationToken) =>
        {
            var pageNumber = page ?? 1;
            var size = pageSize ?? 60;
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
            var query = db.MediaItems.AsNoTracking()
                .Where(item => root != null && item.LibraryRoot == root);
            var totalCount = await query.CountAsync(cancellationToken);
            var items = await query
                .OrderByDescending(item => item.DateTakenUtc.HasValue)
                .ThenByDescending(item => item.DateTakenUtc)
                .ThenByDescending(item => item.LastModifiedUtc)
                .ThenBy(item => item.Id)
                .Skip((pageNumber - 1) * size)
                .Take(size)
                .Select(item => new PhotoResponse(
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
                    item.ProcessingError))
                .ToListAsync(cancellationToken);

            return Results.Ok(new PhotoPageResponse(items, pageNumber, size, totalCount));
        });

        app.MapGet("/api/photos/{id:guid}/thumbnail", async (
            Guid id,
            PhotoCatalogDbContext db,
            IConfiguration configuration,
            PhotoCatalogPaths catalogPaths,
            PhotoLibrarySelection librarySelection,
            CancellationToken cancellationToken) =>
        {
            var root = librarySelection.GetRoot(configuration);
            if (root is null)
            {
                return Results.NotFound();
            }

            var hasThumbnail = await db.MediaItems.AsNoTracking()
                .AnyAsync(
                    item => item.Id == id &&
                            item.LibraryRoot == root &&
                            item.ThumbnailFileName != null,
                    cancellationToken);
            if (!hasThumbnail)
            {
                return Results.NotFound();
            }

            var path = Path.Combine(catalogPaths.Thumbnails, $"{id:N}.jpg");
            return File.Exists(path)
                ? Results.File(path, "image/jpeg")
                : Results.NotFound();
        });
    }

    private static async Task<LibraryStatusResponse> GetLibraryStatusAsync(
        PhotoCatalogDbContext db,
        string? root,
        PhotoCatalogPaths catalogPaths,
        CancellationToken cancellationToken)
    {
        var job = await db.IndexJobs.AsNoTracking()
            .Where(item => root != null && item.LibraryRoot == root)
            .OrderByDescending(item => item.CreatedUtc)
            .FirstOrDefaultAsync(cancellationToken);

        return new LibraryStatusResponse(
            root is not null && IsSafeRoot(root, catalogPaths),
            root is null ? null : Path.GetFileName(root.TrimEnd(Path.DirectorySeparatorChar)),
            root is null
                ? 0
                : await db.MediaItems.CountAsync(
                    item => item.LibraryRoot == root,
                    cancellationToken),
            root,
            catalogPaths.Root,
            job is null ? null : ToResponse(job));
    }

    private static bool IsSafeRoot(string root, PhotoCatalogPaths catalogPaths)
    {
        var directory = new DirectoryInfo(root);
        if (!directory.Exists ||
            IsProtectedSystemDirectory(root) ||
            HasReparsePointInPath(root))
        {
            return false;
        }

        var relativeToRoot = Path.GetRelativePath(root, catalogPaths.Root);
        var rootContainsAppData = relativeToRoot == "." ||
                                  (relativeToRoot != ".." &&
                                   !relativeToRoot.StartsWith(
                                       $"..{Path.DirectorySeparatorChar}",
                                       StringComparison.Ordinal));
        var relativeToAppData = Path.GetRelativePath(catalogPaths.Root, root);
        var rootIsInsideAppData = relativeToAppData == "." ||
                                 (relativeToAppData != ".." &&
                                  !relativeToAppData.StartsWith(
                                      $"..{Path.DirectorySeparatorChar}",
                                      StringComparison.Ordinal));
        return !rootContainsAppData && !rootIsInsideAppData;
    }

    private static bool IsSafeBrowseLocation(string path) =>
        Directory.Exists(path) &&
        !IsProtectedSystemDirectory(path) &&
        !HasReparsePointInPath(path);

    private static bool IsProtectedSystemDirectory(string path)
    {
        string[] protectedDirectories = ["/proc", "/sys", "/dev"];
        return protectedDirectories.Any(protectedDirectory =>
        {
            var relative = Path.GetRelativePath(protectedDirectory, path);
            return relative == "." ||
                   (relative != ".." &&
                    !relative.StartsWith(
                        $"..{Path.DirectorySeparatorChar}",
                        StringComparison.Ordinal));
        });
    }

    private static bool HasReparsePointInPath(string path)
    {
        for (var directory = new DirectoryInfo(path);
             directory is not null;
             directory = directory.Parent)
        {
            if ((directory.Attributes & FileAttributes.ReparsePoint) != 0)
            {
                return true;
            }
        }

        return false;
    }

    private static ScanJobResponse ToResponse(IndexJob job) =>
        new(
            job.Id,
            job.Status,
            job.CreatedUtc,
            job.StartedUtc,
            job.CompletedUtc,
            job.DiscoveredCount,
            job.ProcessedCount,
            job.FailedCount,
            job.ErrorMessage);

    private sealed record LibraryStatusResponse(
        bool IsConfigured,
        string? FolderName,
        int MediaCount,
        string? RootPath,
        string DataDirectory,
        ScanJobResponse? LatestScan);

    private sealed record DirectoryListingResponse(
        string Path,
        string? ParentPath,
        IReadOnlyList<DirectoryEntryResponse> Directories);

    private sealed record DirectoryEntryResponse(string Name, string Path);

    private sealed record LibrarySelectionRequest(string? RootPath);

    private sealed record ScanJobResponse(
        Guid Id,
        string Status,
        DateTime CreatedUtc,
        DateTime? StartedUtc,
        DateTime? CompletedUtc,
        int DiscoveredCount,
        int ProcessedCount,
        int FailedCount,
        string? ErrorMessage);

    private sealed record PhotoResponse(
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
        string? ProcessingError);

    private sealed record PhotoPageResponse(
        IReadOnlyList<PhotoResponse> Items,
        int Page,
        int PageSize,
        int TotalCount);

    private sealed record ErrorResponse(string Message);
}
