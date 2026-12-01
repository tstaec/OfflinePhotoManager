using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using MetadataExtractor;
using OfflinePhotoManager.Api.Data;
using ImageMagick;
using ImageReader = MetadataExtractor.ImageMetadataReader;

namespace OfflinePhotoManager.Api.Services;

public sealed class LibraryIndexer(
    IServiceScopeFactory scopeFactory,
    PhotoCatalogPaths catalogPaths,
    IndexScanQueue queue,
    ILogger<LibraryIndexer> logger) : BackgroundService
{
    private const int SaveBatchSize = 100;

    private static readonly HashSet<string> ImageExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".jpg", ".jpeg", ".png", ".gif", ".webp", ".bmp", ".tif", ".tiff",
        ".heic", ".heif", ".dng", ".cr2", ".cr3", ".nef", ".arw", ".raf", ".orf", ".rw2", ".pef", ".srw"
    };

    private static readonly HashSet<string> VideoExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".mp4", ".mov", ".mkv", ".avi", ".webm", ".3gp", ".m4v", ".mts", ".m2ts"
    };

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await foreach (var jobId in queue.ReadAllAsync(stoppingToken))
        {
            using var cancellation = queue.Start(jobId, stoppingToken);
            try
            {
                await ProcessJobAsync(jobId, cancellation.Token);
            }
            catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
            {
                await UpdateJobAsync(jobId, "Cancelled", cancellationToken: CancellationToken.None);
            }
            catch (Exception exception)
            {
                logger.LogError(exception, "Photo library scan {JobId} failed.", jobId);
                await UpdateJobAsync(
                    jobId,
                    "Failed",
                    exception.Message,
                    CancellationToken.None);
            }
            finally
            {
                queue.Complete(jobId);
            }
        }
    }

    private async Task ProcessJobAsync(Guid jobId, CancellationToken cancellationToken)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<PhotoCatalogDbContext>();
        var job = await db.IndexJobs.SingleAsync(item => item.Id == jobId, cancellationToken);
        var root = job.LibraryRoot;
        var rootInfo = new DirectoryInfo(root);
        if (!rootInfo.Exists ||
            HasReparsePointInPath(root) ||
            IsInsideCatalog(root))
        {
            throw new InvalidOperationException(
                "The configured photo library must be an existing directory, not a symbolic link.");
        }

        job.Status = "Running";
        job.StartedUtc = DateTime.UtcNow;
        await db.SaveChangesAsync(cancellationToken);

        var existingItems = await db.MediaItems
            .AsNoTracking()
            .Where(item => item.LibraryRoot == root)
            .ToDictionaryAsync(
                item => item.RelativePath,
                StringComparer.Ordinal,
                cancellationToken);
        var directories = new Stack<string>();
        directories.Push(root);
        var pendingFiles = 0;
        while (directories.TryPop(out var directory))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (IsInsideCatalog(directory))
            {
                continue;
            }

            try
            {
                foreach (var child in System.IO.Directory.EnumerateDirectories(directory))
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var childInfo = new DirectoryInfo(child);
                    if ((childInfo.Attributes & FileAttributes.ReparsePoint) == 0 &&
                        !IsInsideCatalog(child))
                    {
                        directories.Push(child);
                    }
                }

                foreach (var path in System.IO.Directory.EnumerateFiles(directory))
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    FileAttributes attributes;
                    try
                    {
                        attributes = File.GetAttributes(path);
                    }
                    catch (UnauthorizedAccessException exception)
                    {
                        job.FailedCount++;
                        logger.LogWarning(exception, "Cannot inspect a file in scan {JobId}.", jobId);
                        continue;
                    }
                    catch (IOException exception)
                    {
                        job.FailedCount++;
                        logger.LogWarning(exception, "Cannot inspect a file in scan {JobId}.", jobId);
                        continue;
                    }

                    if ((attributes & (FileAttributes.ReparsePoint | FileAttributes.Device)) != 0)
                    {
                        continue;
                    }

                    var extension = Path.GetExtension(path);
                    var isImage = ImageExtensions.Contains(extension);
                    var isVideo = VideoExtensions.Contains(extension);
                    if (!isImage && !isVideo)
                    {
                        continue;
                    }

                    job.DiscoveredCount++;
                    var result = await IndexFileAsync(
                        db,
                        root,
                        path,
                        isImage,
                        existingItems,
                        job.ForceFullVerification,
                        cancellationToken);
                    job.ProcessedCount++;
                    if (result.Failed)
                    {
                        job.FailedCount++;
                    }
                    if (result.Skipped)
                    {
                        job.SkippedCount++;
                    }

                    if (++pendingFiles >= SaveBatchSize)
                    {
                        await SaveBatchAsync(db, cancellationToken);
                        pendingFiles = 0;
                    }
                }
            }
            catch (UnauthorizedAccessException exception)
            {
                job.FailedCount++;
                logger.LogWarning(exception, "Cannot read a directory in scan {JobId}.", jobId);
            }
            catch (IOException exception)
            {
                job.FailedCount++;
                logger.LogWarning(exception, "Cannot enumerate a directory in scan {JobId}.", jobId);
            }

            if (pendingFiles > 0)
            {
                await SaveBatchAsync(db, cancellationToken);
                pendingFiles = 0;
            }
        }

        job.Status = "Completed";
        job.CompletedUtc = DateTime.UtcNow;
        await db.SaveChangesAsync(cancellationToken);
    }

    private async Task<IndexFileResult> IndexFileAsync(
        PhotoCatalogDbContext db,
        string root,
        string path,
        bool isImage,
        IReadOnlyDictionary<string, MediaItem> existingItems,
        bool forceFullVerification,
        CancellationToken cancellationToken)
    {
        var relativePath = Path.GetRelativePath(root, path);
        existingItems.TryGetValue(relativePath, out var item);
        var before = new FileInfo(path);
        before.Refresh();

        if (!forceFullVerification &&
            item is not null &&
            before.Exists &&
            item.FileSize == before.Length &&
            item.LastModifiedUtc == before.LastWriteTimeUtc &&
            HasCompleteCatalogEntry(item, isImage))
        {
            return new IndexFileResult(Failed: false, Skipped: true);
        }

        if (item is null)
        {
            item = new MediaItem
            {
                Id = Guid.NewGuid(),
                LibraryRoot = root,
                RelativePath = relativePath,
                FileName = Path.GetFileName(path),
                MediaType = isImage ? "image" : "video",
                LastModifiedUtc = DateTime.UnixEpoch
            };
            db.MediaItems.Add(item);
        }
        else
        {
            db.MediaItems.Attach(item);
            db.Entry(item).State = EntityState.Modified;
        }

        var previousFileSize = item.FileSize;
        var previousLastModifiedUtc = item.LastModifiedUtc;
        var previousSha256 = item.Sha256;
        var temporaryThumbnail = Path.Combine(catalogPaths.Thumbnails, $"{item.Id:N}.tmp");
        try
        {
            if (!before.Exists)
            {
                throw new IOException("The file is no longer available.");
            }

            item.FileName = before.Name;
            item.MediaType = isImage ? "image" : "video";
            item.FileSize = before.Length;
            item.LastModifiedUtc = before.LastWriteTimeUtc;
            item.DateTakenUtc = null;
            item.Width = null;
            item.Height = null;
            item.Sha256 = null;
            if (previousFileSize != before.Length ||
                previousLastModifiedUtc != before.LastWriteTimeUtc)
            {
                item.VisualSignature = null;
            }
            item.ProcessingError = null;
            item.ThumbnailFileName = null;

            if (isImage)
            {
                await using var hashStream = new FileStream(
                    path,
                    FileMode.Open,
                    FileAccess.Read,
                    FileShare.Read,
                    1024 * 64,
                    FileOptions.Asynchronous | FileOptions.SequentialScan);
                item.Sha256 = Convert.ToHexString(
                    await SHA256.HashDataAsync(hashStream, cancellationToken));
                if (!StringComparer.Ordinal.Equals(previousSha256, item.Sha256))
                {
                    item.VisualSignature = null;
                }

                cancellationToken.ThrowIfCancellationRequested();
                var imageInfo = new MagickImageInfo(path);
                if ((ulong)imageInfo.Width * imageInfo.Height > 100_000_000)
                {
                    throw new InvalidDataException("The image exceeds the 100-megapixel processing limit.");
                }

                using var image = new MagickImage(path);
                image.AutoOrient();
                item.Width = checked((int)image.Width);
                item.Height = checked((int)image.Height);
                if (image.Width > 480 || image.Height > 360)
                {
                    image.Resize(480, 360);
                }

                image.Quality = 82;
                image.Write(temporaryThumbnail, MagickFormat.Jpeg);
                var thumbnailName = $"{item.Id:N}.jpg";
                File.Move(
                    temporaryThumbnail,
                    Path.Combine(catalogPaths.Thumbnails, thumbnailName),
                    overwrite: true);
                item.ThumbnailFileName = thumbnailName;
                cancellationToken.ThrowIfCancellationRequested();
                item.DateTakenUtc = ReadDateTaken(path);
            }

            var after = new FileInfo(path);
            after.Refresh();
            if (!after.Exists ||
                after.Length != before.Length ||
                after.LastWriteTimeUtc != before.LastWriteTimeUtc)
            {
                item.ProcessingError = "The file changed while it was being indexed; scan it again.";
                item.ThumbnailFileName = null;
                item.Sha256 = null;
                item.VisualSignature = null;
                item.DateTakenUtc = null;
                item.Width = null;
                item.Height = null;
                var staleThumbnail = Path.Combine(
                    catalogPaths.Thumbnails,
                    $"{item.Id:N}.jpg");
                if (File.Exists(staleThumbnail))
                {
                    File.Delete(staleThumbnail);
                }
            }
        }
        catch (Exception exception) when (
            exception is IOException or
            UnauthorizedAccessException or
            InvalidDataException or
            MagickException or
            MetadataException)
        {
            item.ProcessingError = exception.Message;
            item.ThumbnailFileName = null;
            item.VisualSignature = null;
        }
        finally
        {
            if (File.Exists(temporaryThumbnail))
            {
                File.Delete(temporaryThumbnail);
            }
        }

        return new IndexFileResult(item.ProcessingError is not null, Skipped: false);
    }

    private bool HasCompleteCatalogEntry(MediaItem item, bool isImage)
    {
        if (item.ProcessingError is not null)
        {
            return false;
        }

        if (!isImage)
        {
            return item.MediaType == "video" && item.ThumbnailFileName is null;
        }

        var thumbnailName = $"{item.Id:N}.jpg";
        return item.MediaType == "image" &&
               item.Sha256 is { Length: 64 } &&
               item.Width is not null &&
               item.Height is not null &&
               StringComparer.Ordinal.Equals(item.ThumbnailFileName, thumbnailName) &&
               File.Exists(Path.Combine(catalogPaths.Thumbnails, thumbnailName));
    }

    private static async Task SaveBatchAsync(
        PhotoCatalogDbContext db,
        CancellationToken cancellationToken)
    {
        await db.SaveChangesAsync(cancellationToken);
        foreach (var entry in db.ChangeTracker.Entries<MediaItem>())
        {
            entry.State = EntityState.Detached;
        }
    }

    private bool IsInsideCatalog(string directory)
    {
        var relative = Path.GetRelativePath(directory, catalogPaths.Root);
        return relative == "." ||
               (relative != ".." &&
                !relative.StartsWith($"..{Path.DirectorySeparatorChar}", StringComparison.Ordinal));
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

    private static DateTime? ReadDateTaken(string path)
    {
        var metadata = ImageReader.ReadMetadata(path);
        foreach (var directory in metadata)
        {
            if (directory.TryGetDateTime(0x9003, out var dateTaken) ||
                directory.TryGetDateTime(0x0132, out dateTaken))
            {
                return DateTime.SpecifyKind(dateTaken, DateTimeKind.Local).ToUniversalTime();
            }
        }

        return null;
    }

    private sealed record IndexFileResult(bool Failed, bool Skipped);

    private async Task UpdateJobAsync(
        Guid jobId,
        string status,
        string? error = null,
        CancellationToken cancellationToken = default)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<PhotoCatalogDbContext>();
        var job = await db.IndexJobs.SingleOrDefaultAsync(
            item => item.Id == jobId,
            cancellationToken);
        if (job is null)
        {
            return;
        }

        job.Status = status;
        job.CompletedUtc = DateTime.UtcNow;
        if (error is not null)
        {
            job.ErrorMessage = error;
        }

        await db.SaveChangesAsync(cancellationToken);
    }
}
