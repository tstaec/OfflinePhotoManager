using ImageMagick;
using Microsoft.EntityFrameworkCore;
using OpenCvSharp;
using OfflinePhotoManager.Api.Data;
using OfflinePhotoManager.Api.Endpoints;

namespace OfflinePhotoManager.Api.Services;

public sealed class PeopleDetectionWorker(
    IServiceScopeFactory scopeFactory,
    PhotoCatalogPaths catalogPaths,
    PeopleAnalysisQueue queue,
    PeopleModelStore modelStore,
    ILogger<PeopleDetectionWorker> logger) : BackgroundService
{
    private const int PageSize = 100;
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
                logger.LogError(exception, "People analysis job {JobId} failed.", jobId);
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
        var job = await db.PeopleAnalysisJobs.SingleAsync(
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

        var photoQuery = db.MediaItems.AsNoTracking()
            .Where(item =>
                item.LibraryRoot == root &&
                item.MediaType == "image" &&
                item.MarkedForDeletionUtc == null);
        job.DiscoveredCount = await photoQuery.CountAsync(cancellationToken);
        await db.SaveChangesAsync(cancellationToken);

        var modelFiles = await modelStore.EnsureAvailableAsync(cancellationToken);
        using var recognizer = new PhotoFaceRecognizer(modelFiles);
        var firstErrors = new List<string>(5);
        var offset = 0;
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var items = await photoQuery
                .OrderBy(item => item.Id)
                .Skip(offset)
                .Take(PageSize)
                .ToListAsync(cancellationToken);
            if (items.Count == 0)
            {
                break;
            }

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

                    var faces = recognizer.Detect(path, cancellationToken);
                    var after = new FileInfo(path);
                    after.Refresh();
                    if (!after.Exists ||
                        after.Length != before.Length ||
                        after.LastWriteTimeUtc != before.LastWriteTimeUtc)
                    {
                        throw new IOException("The photo changed during face analysis. Scan it again.");
                    }

                    db.DetectedFaces.AddRange(faces.Select(face => new DetectedFace
                    {
                        Id = Guid.NewGuid(),
                        AnalysisJobId = job.Id,
                        LibraryRoot = root,
                        MediaItemId = item.Id,
                        X = face.X,
                        Y = face.Y,
                        Width = face.Width,
                        Height = face.Height,
                        Embedding = face.Embedding,
                        CreatedUtc = DateTime.UtcNow
                    }));
                    job.FoundCount += faces.Count;
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception exception) when (
                    exception is IOException or
                    UnauthorizedAccessException or
                    InvalidDataException or
                    MagickException or
                    OpenCVException)
                {
                    job.FailedCount++;
                    if (firstErrors.Count < 5)
                    {
                        firstErrors.Add($"{item.FileName}: {exception.Message}");
                    }

                    logger.LogWarning(
                        exception,
                        "Could not analyze faces in photo for job {JobId}.",
                        jobId);
                }

                job.ProcessedCount++;
                if (job.ProcessedCount % ProgressSaveInterval == 0)
                {
                    await db.SaveChangesAsync(cancellationToken);
                }
            }

            offset += items.Count;
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await db.DetectedFaces
            .Where(face => face.LibraryRoot == root && face.AnalysisJobId != job.Id)
            .ExecuteDeleteAsync(cancellationToken);
        if (job.FailedCount > 0)
        {
            job.ErrorMessage =
                $"{job.FailedCount} images could not be checked. " +
                $"First issues: {string.Join("; ", firstErrors)}";
        }

        job.Status = "Completed";
        job.CompletedUtc = DateTime.UtcNow;
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    private async Task UpdateJobAsync(
        Guid jobId,
        string status,
        string? error = null,
        CancellationToken cancellationToken = default)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<PhotoCatalogDbContext>();
        var job = await db.PeopleAnalysisJobs.SingleOrDefaultAsync(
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
