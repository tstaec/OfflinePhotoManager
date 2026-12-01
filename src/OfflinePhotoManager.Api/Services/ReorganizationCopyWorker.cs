using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using OfflinePhotoManager.Api.Data;

namespace OfflinePhotoManager.Api.Services;

public sealed class ReorganizationCopyWorker(
    IServiceScopeFactory scopeFactory,
    PhotoCatalogPaths catalogPaths,
    ReorganizationCopyQueue queue,
    ILogger<ReorganizationCopyWorker> logger) : BackgroundService
{
    private const int ManifestBatchSize = 500;
    private const int CopyBufferSize = 1024 * 1024;
    private const string StagingFolderName = ".offline-photo-manager-staging";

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
                await UpdateJobStatusAsync(
                    jobId,
                    "Cancelled",
                    "Copying was cancelled. Completed files remain in the destination and can be resumed.",
                    CancellationToken.None);
            }
            catch (Exception exception)
            {
                logger.LogError(exception, "Reorganization copy job {JobId} failed.", jobId);
                await UpdateJobStatusAsync(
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
        var job = await db.ReorganizationCopyJobs.SingleAsync(
            item => item.Id == jobId,
            cancellationToken);
        if (job.Status != "Queued")
        {
            return;
        }

        var existingManifestCount = await db.ReorganizationCopyJobItems
            .CountAsync(item => item.JobId == job.Id, cancellationToken);
        if (!ReorganizationPathPolicy.TryNormalizeTargetRoot(
                job.TargetRoot,
                job.LibraryRoot,
                catalogPaths,
                allowExisting: job.StartedUtc is not null,
                out var targetRoot,
                out var targetError))
        {
            throw new InvalidOperationException(targetError);
        }

        job.Status = "Running";
        job.StartedUtc ??= DateTime.UtcNow;
        job.ErrorMessage = null;
        job.CopiedCount = await db.ReorganizationCopyJobItems
            .CountAsync(item => item.JobId == job.Id && item.Status == "Completed", cancellationToken);
        job.ProcessedCount = job.CopiedCount;
        job.FailedCount = 0;
        await db.SaveChangesAsync(cancellationToken);

        if (!Directory.Exists(targetRoot))
        {
            Directory.CreateDirectory(targetRoot);
        }

        if (ReorganizationPathPolicy.HasReparsePointInPath(targetRoot))
        {
            throw new InvalidOperationException("The destination path now contains a symbolic link.");
        }

        if (existingManifestCount != job.TotalCount)
        {
            await db.ReorganizationCopyJobItems
                .Where(item => item.JobId == job.Id)
                .ExecuteDeleteAsync(cancellationToken);
            await CreateManifestAsync(db, job, cancellationToken);
        }

        var remainingBytes = await db.ReorganizationCopyJobItems
            .Where(item => item.JobId == job.Id && item.Status != "Completed")
            .SumAsync(item => item.SourceFileSize, cancellationToken);
        if (!ReorganizationPathPolicy.TryEnsureFreeSpace(targetRoot, remainingBytes, out var spaceError))
        {
            throw new InvalidOperationException(spaceError);
        }

        var stagingRoot = Path.Combine(targetRoot, StagingFolderName, job.Id.ToString("N"));
        EnsureSafeDirectoryTree(targetRoot, stagingRoot);

        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var item = await db.ReorganizationCopyJobItems
                .Where(item => item.JobId == job.Id && item.Status == "Pending")
                .OrderBy(item => item.SourceRelativePath)
                .FirstOrDefaultAsync(cancellationToken);
            if (item is null)
            {
                break;
            }

            var markedForDeletion = await db.MediaItems.AsNoTracking().AnyAsync(
                media => media.Id == item.MediaItemId &&
                         media.MarkedForDeletionUtc != null,
                cancellationToken);
            if (markedForDeletion)
            {
                db.ReorganizationCopyJobItems.Remove(item);
                job.TotalCount--;
                await db.SaveChangesAsync(cancellationToken);
                db.Entry(item).State = EntityState.Detached;
                continue;
            }

            try
            {
                await CopyItemAsync(
                    targetRoot,
                    stagingRoot,
                    job,
                    item,
                    cancellationToken);
                item.Status = "Completed";
                job.CopiedCount++;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception exception) when (
                exception is IOException or
                UnauthorizedAccessException or
                InvalidOperationException)
            {
                item.Status = "Failed";
                item.ErrorMessage = exception.Message;
                job.FailedCount++;
                logger.LogWarning(
                    exception,
                    "Could not copy {SourcePath} in reorganization job {JobId}.",
                    item.SourceRelativePath,
                    job.Id);
            }

            job.ProcessedCount++;
            await db.SaveChangesAsync(cancellationToken);
            db.Entry(item).State = EntityState.Detached;
        }

        job.Status = job.FailedCount == 0 ? "Completed" : "CompletedWithErrors";
        job.CompletedUtc = DateTime.UtcNow;
        job.ErrorMessage = job.FailedCount == 0
            ? null
            : $"{job.FailedCount} item(s) could not be copied. Review the per-file errors and resume to retry.";
        await db.SaveChangesAsync(cancellationToken);

        if ((job.Status is "Completed" or "CompletedWithErrors") &&
            Directory.Exists(stagingRoot))
        {
            Directory.Delete(stagingRoot, recursive: true);
            var stagingParent = Path.GetDirectoryName(stagingRoot);
            if (stagingParent is not null &&
                Directory.Exists(stagingParent) &&
                !Directory.EnumerateFileSystemEntries(stagingParent).Any())
            {
                Directory.Delete(stagingParent);
            }
        }
    }

    private async Task CreateManifestAsync(
        PhotoCatalogDbContext db,
        ReorganizationCopyJob job,
        CancellationToken cancellationToken)
    {
        var sources = await (
            from assignment in db.ReorganizationAssignments.AsNoTracking()
            join media in db.MediaItems.AsNoTracking()
                on assignment.MediaItemId equals media.Id
            where assignment.PlanId == job.PlanId &&
                  media.LibraryRoot == job.LibraryRoot &&
                  media.MarkedForDeletionUtc == null
            orderby assignment.FolderPath, media.RelativePath
            select new
            {
                media.Id,
                media.RelativePath,
                media.FileSize,
                media.LastModifiedUtc,
                assignment.FolderPath
            })
            .ToListAsync(cancellationToken);

        var usedPaths = new HashSet<string>(OperatingSystem.IsWindows()
            ? StringComparer.OrdinalIgnoreCase
            : StringComparer.Ordinal);
        var batch = new List<ReorganizationCopyJobItem>(ManifestBatchSize);
        foreach (var source in sources)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var fileName = Path.GetFileName(source.RelativePath);
            if (string.IsNullOrEmpty(fileName))
            {
                throw new InvalidOperationException(
                    $"The indexed source path '{source.RelativePath}' has no filename.");
            }

            var destinationName = GetUniqueFileName(
                source.FolderPath,
                fileName,
                usedPaths);
            var destinationPath = string.IsNullOrEmpty(source.FolderPath)
                ? destinationName
                : Path.Combine(
                    source.FolderPath.Replace('/', Path.DirectorySeparatorChar),
                    destinationName);
            batch.Add(new ReorganizationCopyJobItem
            {
                JobId = job.Id,
                MediaItemId = source.Id,
                SourceRelativePath = source.RelativePath,
                DestinationRelativePath = destinationPath,
                SourceFileSize = source.FileSize,
                SourceLastModifiedUtc = source.LastModifiedUtc,
                Status = "Pending"
            });

            if (batch.Count == ManifestBatchSize)
            {
                db.ReorganizationCopyJobItems.AddRange(batch);
                await db.SaveChangesAsync(cancellationToken);
                batch.Clear();
            }
        }

        if (batch.Count > 0)
        {
            db.ReorganizationCopyJobItems.AddRange(batch);
            await db.SaveChangesAsync(cancellationToken);
        }

        job.TotalCount = sources.Count;
        await db.SaveChangesAsync(cancellationToken);
    }

    private static string GetUniqueFileName(
        string folderPath,
        string originalName,
        HashSet<string> usedPaths)
    {
        var extension = Path.GetExtension(originalName);
        var baseName = Path.GetFileNameWithoutExtension(originalName);
        var candidate = originalName;
        var suffix = 2;
        while (!usedPaths.Add(CombineRelative(folderPath, candidate)))
        {
            candidate = $"{baseName} ({suffix++}){extension}";
        }

        return candidate;
    }

    private static string CombineRelative(string folderPath, string fileName) =>
        string.IsNullOrEmpty(folderPath)
            ? fileName
            : $"{folderPath}/{fileName}";

    private static async Task CopyItemAsync(
        string targetRoot,
        string stagingRoot,
        ReorganizationCopyJob job,
        ReorganizationCopyJobItem item,
        CancellationToken cancellationToken)
    {
        if (!MediaPathResolver.TryResolve(
                job.LibraryRoot,
                item.SourceRelativePath,
                out var sourcePath))
        {
            throw new IOException("The indexed original is unavailable or no longer safe to read.");
        }

        var sourceInfo = new FileInfo(sourcePath);
        sourceInfo.Refresh();
        if (sourceInfo.Length != item.SourceFileSize ||
            sourceInfo.LastWriteTimeUtc != item.SourceLastModifiedUtc)
        {
            throw new IOException("The original changed since it was indexed. Scan the library before retrying.");
        }

        var destinationPath = Path.GetFullPath(Path.Combine(
            targetRoot,
            item.DestinationRelativePath));
        if (!ReorganizationPathPolicy.IsWithin(targetRoot, destinationPath) ||
            StringComparerForPaths.Equals(targetRoot, destinationPath))
        {
            throw new InvalidOperationException("The destination file path escaped the selected target folder.");
        }

        var destinationDirectory = Path.GetDirectoryName(destinationPath)
            ?? throw new InvalidOperationException("The destination folder is invalid.");
        EnsureSafeDirectoryTree(targetRoot, destinationDirectory);

        await CopyFileAsync(
            sourcePath,
            destinationPath,
            Path.Combine(stagingRoot, $"{item.MediaItemId:N}.partial"),
            item.SourceFileSize,
            item.SourceLastModifiedUtc,
            cancellationToken);

        // Carry along XMP sidecars (photo.xmp and photo.jpg.xmp) that sit next to the original.
        var sidecars = new[]
        {
            (Source: Path.ChangeExtension(item.SourceRelativePath, ".xmp"),
                Destination: Path.ChangeExtension(destinationPath, ".xmp")),
            (Source: item.SourceRelativePath + ".xmp", Destination: destinationPath + ".xmp")
        };
        var sidecarIndex = 0;
        foreach (var sidecar in sidecars.DistinctBy(entry => entry.Source, StringComparer.Ordinal))
        {
            if (!MediaPathResolver.TryResolve(job.LibraryRoot, sidecar.Source, out var sidecarSource))
            {
                continue;
            }

            var sidecarInfo = new FileInfo(sidecarSource);
            await CopyFileAsync(
                sidecarSource,
                sidecar.Destination,
                Path.Combine(stagingRoot, $"{item.MediaItemId:N}.{sidecarIndex++}.partial"),
                sidecarInfo.Length,
                sidecarInfo.LastWriteTimeUtc,
                cancellationToken);
        }
    }

    private static async Task CopyFileAsync(
        string sourcePath,
        string destinationPath,
        string temporaryPath,
        long expectedLength,
        DateTime expectedWriteUtc,
        CancellationToken cancellationToken)
    {
        var sourceInfo = new FileInfo(sourcePath);

        if (File.Exists(destinationPath))
        {
            if (await FilesMatchAsync(sourcePath, destinationPath, cancellationToken))
            {
                return;
            }

            throw new IOException("A different file already exists at the destination; it was not overwritten.");
        }

        if (File.Exists(temporaryPath))
        {
            File.Delete(temporaryPath);
        }

        try
        {
            await using (var source = new FileStream(
                             sourcePath,
                             FileMode.Open,
                             FileAccess.Read,
                             FileShare.Read,
                             CopyBufferSize,
                             FileOptions.Asynchronous | FileOptions.SequentialScan))
            await using (var destination = new FileStream(
                             temporaryPath,
                             FileMode.CreateNew,
                             FileAccess.Write,
                             FileShare.None,
                             CopyBufferSize,
                             FileOptions.Asynchronous | FileOptions.SequentialScan))
            {
                await source.CopyToAsync(destination, CopyBufferSize, cancellationToken);
                await destination.FlushAsync(cancellationToken);
            }

            sourceInfo.Refresh();
            if (!sourceInfo.Exists ||
                sourceInfo.Length != expectedLength ||
                sourceInfo.LastWriteTimeUtc != expectedWriteUtc)
            {
                throw new IOException("The original changed while it was being copied.");
            }

            File.SetLastWriteTimeUtc(temporaryPath, expectedWriteUtc);

            try
            {
                File.Move(temporaryPath, destinationPath, overwrite: false);
            }
            catch (IOException) when (File.Exists(destinationPath))
            {
                if (!await FilesMatchAsync(sourcePath, destinationPath, cancellationToken))
                {
                    throw new IOException(
                        "A different file appeared at the destination; it was not overwritten.");
                }

                File.Delete(temporaryPath);
            }
        }
        catch
        {
            if (ReorganizationPathPolicy.PathEntryExists(temporaryPath))
            {
                File.Delete(temporaryPath);
            }

            throw;
        }
    }

    private static async Task<bool> FilesMatchAsync(
        string firstPath,
        string secondPath,
        CancellationToken cancellationToken)
    {
        var firstInfo = new FileInfo(firstPath);
        var secondInfo = new FileInfo(secondPath);
        if (firstInfo.Length != secondInfo.Length)
        {
            return false;
        }

        await using var first = new FileStream(
            firstPath,
            FileMode.Open,
            FileAccess.Read,
            FileShare.Read,
            CopyBufferSize,
            FileOptions.Asynchronous | FileOptions.SequentialScan);
        await using var second = new FileStream(
            secondPath,
            FileMode.Open,
            FileAccess.Read,
            FileShare.Read,
            CopyBufferSize,
            FileOptions.Asynchronous | FileOptions.SequentialScan);
        var firstHash = await SHA256.HashDataAsync(first, cancellationToken);
        var secondHash = await SHA256.HashDataAsync(second, cancellationToken);
        return CryptographicOperations.FixedTimeEquals(firstHash, secondHash);
    }

    private static StringComparer StringComparerForPaths =>
        OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    private static void EnsureSafeDirectoryTree(string targetRoot, string directoryPath)
    {
        var relativePath = Path.GetRelativePath(targetRoot, directoryPath);
        if (!ReorganizationPathPolicy.IsWithin(targetRoot, directoryPath))
        {
            throw new IOException("The destination folder escaped the selected target.");
        }

        if (relativePath == ".")
        {
            if (ReorganizationPathPolicy.HasReparsePointInPath(targetRoot))
            {
                throw new IOException("The destination path contains a symbolic link.");
            }

            return;
        }

        var current = targetRoot;
        foreach (var segment in relativePath.Split(Path.DirectorySeparatorChar))
        {
            current = Path.Combine(current, segment);
            if (Directory.Exists(current))
            {
                if (ReorganizationPathPolicy.HasReparsePointInPath(current))
                {
                    throw new IOException("The destination path contains a symbolic link.");
                }

                continue;
            }

            if (ReorganizationPathPolicy.PathEntryExists(current))
            {
                throw new IOException("A destination file blocks a required folder.");
            }

            Directory.CreateDirectory(current);
            if (ReorganizationPathPolicy.HasReparsePointInPath(current))
            {
                throw new IOException("The destination path contains a symbolic link.");
            }
        }
    }

    private async Task UpdateJobStatusAsync(
        Guid jobId,
        string status,
        string? errorMessage,
        CancellationToken cancellationToken)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<PhotoCatalogDbContext>();
        var job = await db.ReorganizationCopyJobs.SingleOrDefaultAsync(
            item => item.Id == jobId,
            cancellationToken);
        if (job is null)
        {
            return;
        }

        job.Status = status;
        job.CompletedUtc = DateTime.UtcNow;
        job.ErrorMessage = errorMessage;
        await db.SaveChangesAsync(cancellationToken);
    }
}
