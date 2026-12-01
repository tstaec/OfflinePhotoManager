using System.Numerics;
using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using OfflinePhotoManager.Api.Data;
using ImageMagick;

namespace OfflinePhotoManager.Api.Services;

public sealed class DuplicateAnalysisWorker(
    IServiceScopeFactory scopeFactory,
    DuplicateAnalysisQueue queue,
    ILogger<DuplicateAnalysisWorker> logger) : BackgroundService
{
    public const int MaximumVisualDistance = 4;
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
                logger.LogError(exception, "Duplicate analysis job {JobId} failed.", jobId);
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
        var job = await db.DuplicateAnalysisJobs.SingleAsync(
            item => item.Id == jobId,
            cancellationToken);
        var root = Path.GetFullPath(job.LibraryRoot);
        if (!Directory.Exists(root) || HasReparsePointInPath(root))
        {
            throw new InvalidOperationException(
                "The selected photo library must remain an existing, non-symbolic-link directory.");
        }

        job.Status = "Running";
        job.StartedUtc = DateTime.UtcNow;
        await db.SaveChangesAsync(cancellationToken);

        var items = await db.MediaItems
            .Where(item =>
                item.LibraryRoot == root &&
                item.MediaType == "image" &&
                item.MarkedForDeletionUtc == null)
            .OrderBy(item => item.Id)
            .ToListAsync(cancellationToken);
        job.DiscoveredCount = items.Count;
        await db.SaveChangesAsync(cancellationToken);

        var analyzedItems = new List<AnalyzedMediaItem>(items.Count);
        var verifiedItems = new List<MediaItem>(items.Count);
        var indexedSha256 = new HashSet<string>(StringComparer.Ordinal);
        var visualIndex = new PerceptualHashIndex();
        var pendingSuggestions = new List<DuplicateSuggestion>();
        var seenPairs = new HashSet<(Guid First, Guid Second)>();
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
                    item.VisualSignature = null;
                    throw new IOException("The photo changed after its last library scan. Scan it again.");
                }

                await using var stream = new FileStream(
                    path,
                    FileMode.Open,
                    FileAccess.Read,
                    FileShare.Read,
                    1024 * 64,
                    FileOptions.Asynchronous | FileOptions.SequentialScan);
                var actualSha256 = Convert.ToHexString(
                    await SHA256.HashDataAsync(stream, cancellationToken));

                var after = new FileInfo(path);
                after.Refresh();
                if (!after.Exists ||
                    after.Length != before.Length ||
                    after.LastWriteTimeUtc != before.LastWriteTimeUtc ||
                    !StringComparer.Ordinal.Equals(actualSha256, item.Sha256))
                {
                    item.VisualSignature = null;
                    throw new IOException("The photo changed after its last library scan. Scan it again.");
                }

                verifiedItems.Add(item);
                if (!PerceptualHasher.TryParse(item.VisualSignature, out var hashes))
                {
                    item.VisualSignature = PerceptualHasher.Compute(path, cancellationToken);
                    if (!PerceptualHasher.TryParse(item.VisualSignature, out hashes))
                    {
                        throw new InvalidDataException("The visual signature could not be stored.");
                    }
                }

                analyzedItems.Add(new AnalyzedMediaItem(item, hashes));
                if (item.Sha256 is { } sha256 && indexedSha256.Add(sha256))
                {
                    AddVisualSuggestions(
                        job,
                        analyzedItems[^1],
                        visualIndex,
                        pendingSuggestions,
                        seenPairs);
                    AddToIndex(visualIndex, analyzedItems[^1]);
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
                item.VisualSignature = null;
                job.FailedCount++;
                if (firstErrors.Count < 5)
                {
                    firstErrors.Add($"{item.FileName}: {exception.Message}");
                }
                logger.LogWarning(
                    exception,
                    "Could not analyze an indexed photo in duplicate job {JobId}.",
                    jobId);
            }

            job.ProcessedCount++;
            if (job.ProcessedCount % ProgressSaveInterval == 0)
            {
                db.DuplicateSuggestions.AddRange(pendingSuggestions);
                pendingSuggestions.Clear();
                await db.SaveChangesAsync(cancellationToken);
            }
        }

        foreach (var group in verifiedItems
                     .Where(item => !string.IsNullOrEmpty(item.Sha256))
                     .GroupBy(item => item.Sha256, StringComparer.Ordinal)
                     .Where(group => group.Count() > 1))
        {
            var ordered = group.OrderBy(item => item.Id).ToArray();
            for (var index = 1; index < ordered.Length; index++)
            {
                AddSuggestion(
                    job,
                    ordered[0],
                    ordered[index],
                    "Exact",
                    hammingDistance: null,
                    pendingSuggestions,
                    seenPairs);
            }
        }

        db.DuplicateSuggestions.AddRange(pendingSuggestions);
        if (job.FailedCount > 0)
        {
            job.ErrorMessage =
                $"{job.FailedCount} images could not be analyzed. " +
                $"First issues: {string.Join("; ", firstErrors)}";
        }
        job.Status = "Completed";
        job.CompletedUtc = DateTime.UtcNow;
        await db.SaveChangesAsync(cancellationToken);
    }

    private static void AddVisualSuggestions(
        DuplicateAnalysisJob job,
        AnalyzedMediaItem item,
        PerceptualHashIndex index,
        List<DuplicateSuggestion> suggestions,
        HashSet<(Guid First, Guid Second)> seenPairs)
    {
        foreach (var hash in item.Hashes)
        {
            foreach (var match in index.Find(hash, MaximumVisualDistance))
            {
                var candidate = index.GetMediaItem(match.MediaItemId);
                if (candidate is null ||
                    StringComparer.Ordinal.Equals(item.Media.Sha256, candidate.Media.Sha256))
                {
                    continue;
                }

                var distance = PerceptualHasher.MinimumDistance(
                    item.Hashes,
                    candidate.Hashes);
                if (distance <= MaximumVisualDistance &&
                    !AreSameDateNumberedFiles(item.Media.FileName, candidate.Media.FileName))
                {
                    AddSuggestion(
                        job,
                        item.Media,
                        candidate.Media,
                        "Visual",
                        distance,
                        suggestions,
                        seenPairs);
                    return;
                }
            }
        }
    }

    private static void AddToIndex(PerceptualHashIndex index, AnalyzedMediaItem item)
    {
        foreach (var hash in item.Hashes)
        {
            index.Add(hash, item.Media.Id, item);
        }
    }

    private static void AddSuggestion(
        DuplicateAnalysisJob job,
        MediaItem first,
        MediaItem second,
        string matchType,
        int? hammingDistance,
        List<DuplicateSuggestion> suggestions,
        HashSet<(Guid First, Guid Second)> seenPairs)
    {
        if (AreSameDateNumberedFiles(first.FileName, second.FileName))
        {
            return;
        }

        var firstId = first.Id.CompareTo(second.Id) <= 0 ? first.Id : second.Id;
        var secondId = first.Id.CompareTo(second.Id) <= 0 ? second.Id : first.Id;
        if (!seenPairs.Add((firstId, secondId)))
        {
            return;
        }

        suggestions.Add(new DuplicateSuggestion
        {
            Id = Guid.NewGuid(),
            AnalysisJobId = job.Id,
            LibraryRoot = first.LibraryRoot,
            FirstMediaItemId = firstId,
            SecondMediaItemId = secondId,
            MatchType = matchType,
            HammingDistance = hammingDistance,
            CreatedUtc = DateTime.UtcNow
        });
    }

    private static bool AreSameDateNumberedFiles(string firstFileName, string secondFileName)
    {
        var firstStem = Path.GetFileNameWithoutExtension(firstFileName);
        var secondStem = Path.GetFileNameWithoutExtension(secondFileName);
        var firstSeparator = firstStem.IndexOf('_');
        var secondSeparator = secondStem.IndexOf('_');
        if (firstSeparator != 8 ||
            secondSeparator != 8 ||
            !firstStem.AsSpan(0, 8).SequenceEqual(secondStem.AsSpan(0, 8)))
        {
            return false;
        }

        var firstNumber = firstStem.AsSpan(firstSeparator + 1);
        var secondNumber = secondStem.AsSpan(secondSeparator + 1);
        return IsAsciiNumber(firstStem.AsSpan(0, 8)) &&
               IsAsciiNumber(firstNumber) &&
               IsAsciiNumber(secondNumber) &&
               !firstNumber.SequenceEqual(secondNumber);
    }

    private static bool IsAsciiNumber(ReadOnlySpan<char> value)
    {
        if (value.IsEmpty)
        {
            return false;
        }

        foreach (var character in value)
        {
            if (character is < '0' or > '9')
            {
                return false;
            }
        }

        return true;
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

    private async Task UpdateJobAsync(
        Guid jobId,
        string status,
        string? error = null,
        CancellationToken cancellationToken = default)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<PhotoCatalogDbContext>();
        var job = await db.DuplicateAnalysisJobs.SingleOrDefaultAsync(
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

    private sealed record AnalyzedMediaItem(MediaItem Media, IReadOnlyList<ulong> Hashes);

    private sealed class PerceptualHashIndex
    {
        private readonly Dictionary<Guid, AnalyzedMediaItem> mediaItems = [];
        private Node? root;

        public void Add(ulong hash, Guid mediaItemId, AnalyzedMediaItem? item = null)
        {
            if (item is not null)
            {
                mediaItems[mediaItemId] = item;
            }

            if (root is null)
            {
                root = new Node(hash);
                root.MediaItemIds.Add(mediaItemId);
                return;
            }

            var node = root;
            while (true)
            {
                var distance = Distance(hash, node.Hash);
                if (distance == 0)
                {
                    node.MediaItemIds.Add(mediaItemId);
                    return;
                }

                if (!node.Children.TryGetValue(distance, out var child))
                {
                    node.Children.Add(distance, new Node(hash));
                    node.Children[distance].MediaItemIds.Add(mediaItemId);
                    return;
                }

                node = child;
            }
        }

        public IEnumerable<HashMatch> Find(ulong hash, int maximumDistance)
        {
            if (root is null)
            {
                yield break;
            }

            var pending = new Stack<Node>();
            pending.Push(root);
            while (pending.TryPop(out var node))
            {
                var distance = Distance(hash, node.Hash);
                if (distance <= maximumDistance)
                {
                    foreach (var id in node.MediaItemIds)
                    {
                        yield return new HashMatch(id);
                    }
                }

                var minimum = distance - maximumDistance;
                var maximum = distance + maximumDistance;
                foreach (var (edge, child) in node.Children)
                {
                    if (edge >= minimum && edge <= maximum)
                    {
                        pending.Push(child);
                    }
                }
            }
        }

        public AnalyzedMediaItem? GetMediaItem(Guid id) =>
            mediaItems.GetValueOrDefault(id);

        private static int Distance(ulong first, ulong second) =>
            BitOperations.PopCount(first ^ second);

        private sealed class Node(ulong hash)
        {
            public ulong Hash { get; } = hash;
            public HashSet<Guid> MediaItemIds { get; } = [];
            public SortedDictionary<int, Node> Children { get; } = [];
        }
    }

    private sealed record HashMatch(Guid MediaItemId);
}
