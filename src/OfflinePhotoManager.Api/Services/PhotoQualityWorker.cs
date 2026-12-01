using ImageMagick;
using Microsoft.EntityFrameworkCore;
using OfflinePhotoManager.Api.Data;
using OfflinePhotoManager.Api.Endpoints;

namespace OfflinePhotoManager.Api.Services;

public sealed class PhotoQualityWorker(
    IServiceScopeFactory scopeFactory,
    PhotoCatalogPaths catalogPaths,
    QualityAnalysisQueue queue,
    ILogger<PhotoQualityWorker> logger) : BackgroundService
{
    private const int ProgressSaveInterval = 20;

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
                logger.LogError(exception, "Photo quality job {JobId} failed.", jobId);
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
        var job = await db.QualityAnalysisJobs.SingleAsync(
            item => item.Id == jobId,
            cancellationToken);
        var root = Path.GetFullPath(job.LibraryRoot);
        if (!LibraryEndpoints.IsSafeRoot(root, catalogPaths))
        {
            throw new InvalidOperationException(
                "The selected photo library must remain an existing, safe directory.");
        }

        job.Status = "Running";
        job.StartedUtc = DateTime.UtcNow;
        await db.SaveChangesAsync(cancellationToken);

        var items = await db.MediaItems.AsNoTracking()
            .Where(item =>
                item.LibraryRoot == root &&
                item.MediaType == "image" &&
                item.MarkedForDeletionUtc == null)
            .OrderBy(item => item.Id)
            .ToListAsync(cancellationToken);
        job.DiscoveredCount = items.Count;
        await db.SaveChangesAsync(cancellationToken);

        var firstErrors = new List<string>(5);
        foreach (var item in items)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                if (!MediaPathResolver.TryResolve(root, item.RelativePath, out var path))
                {
                    throw new IOException("The indexed photo is unavailable or no longer safe to read.");
                }

                var before = new FileInfo(path);
                before.Refresh();
                if (!before.Exists ||
                    before.Length != item.FileSize ||
                    before.LastWriteTimeUtc != item.LastModifiedUtc)
                {
                    throw new IOException("The photo changed after its last library scan. Scan it again.");
                }

                var result = PhotoQualityDetector.Analyze(path, cancellationToken);

                var after = new FileInfo(path);
                after.Refresh();
                if (!after.Exists ||
                    after.Length != before.Length ||
                    after.LastWriteTimeUtc != before.LastWriteTimeUtc)
                {
                    throw new IOException("The photo changed during quality analysis. Scan it again.");
                }

                if (result is not null)
                {
                    db.QualityIssues.Add(new QualityIssue
                    {
                        Id = Guid.NewGuid(),
                        AnalysisJobId = job.Id,
                        LibraryRoot = root,
                        MediaItemId = item.Id,
                        IssueType = result.IssueType,
                        MetricValue = result.MetricValue,
                        CreatedUtc = DateTime.UtcNow
                    });
                    job.FoundCount++;
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception exception) when (
                exception is IOException or
                UnauthorizedAccessException or
                InvalidDataException or
                MagickException)
            {
                job.FailedCount++;
                if (firstErrors.Count < 5)
                {
                    firstErrors.Add($"{item.FileName}: {exception.Message}");
                }
                logger.LogWarning(
                    exception,
                    "Could not check photo quality in job {JobId}.",
                    jobId);
            }

            job.ProcessedCount++;
            if (job.ProcessedCount % ProgressSaveInterval == 0)
            {
                await db.SaveChangesAsync(cancellationToken);
            }
        }

        if (job.FailedCount > 0)
        {
            job.ErrorMessage =
                $"{job.FailedCount} images could not be checked. " +
                $"First issues: {string.Join("; ", firstErrors)}";
        }
        job.Status = "Completed";
        job.CompletedUtc = DateTime.UtcNow;
        await db.SaveChangesAsync(cancellationToken);
    }

    private async Task UpdateJobAsync(
        Guid jobId,
        string status,
        string? error = null,
        CancellationToken cancellationToken = default)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<PhotoCatalogDbContext>();
        var job = await db.QualityAnalysisJobs.SingleOrDefaultAsync(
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
