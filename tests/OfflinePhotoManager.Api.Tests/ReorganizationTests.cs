using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using ImageMagick;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using OfflinePhotoManager.Api.Services;

namespace OfflinePhotoManager.Api.Tests;

[Collection(EnvironmentVariableTestCollection.Name)]
public sealed class ReorganizationTests
{
    [Fact]
    public async Task ConfirmedCopyUsesThePlanAndPreservesPhotosAndVideos()
    {
        var temporaryRoot = Directory.CreateTempSubdirectory("offline-photo-manager-reorganization-");
        var libraryRoot = Directory.CreateDirectory(Path.Combine(temporaryRoot.FullName, "library"));
        var firstPhotoDirectory = Directory.CreateDirectory(Path.Combine(libraryRoot.FullName, "first"));
        var secondPhotoDirectory = Directory.CreateDirectory(Path.Combine(libraryRoot.FullName, "second"));
        var targetRoot = Path.Combine(temporaryRoot.FullName, "organized");
        var existingTargetRoot = Directory.CreateDirectory(
            Path.Combine(temporaryRoot.FullName, "already-exists"));
        var photoPaths = new[]
        {
            Path.Combine(firstPhotoDirectory.FullName, "same.jpg"),
            Path.Combine(secondPhotoDirectory.FullName, "same.jpg")
        };
        var videoPath = Path.Combine(libraryRoot.FullName, "clip.mp4");
        var originalXdgDataHome = Environment.GetEnvironmentVariable("XDG_DATA_HOME");

        try
        {
            using (var firstImage = new MagickImage(MagickColors.Blue, 32, 24))
            {
                firstImage.Write(photoPaths[0], MagickFormat.Jpeg);
            }

            using (var secondImage = new MagickImage(MagickColors.Red, 32, 24))
            {
                secondImage.Write(photoPaths[1], MagickFormat.Jpeg);
            }

            await File.WriteAllBytesAsync(videoPath, [0x00, 0x11, 0x22, 0x33, 0x44]);
            var sidecarPath = Path.Combine(firstPhotoDirectory.FullName, "same.xmp");
            await File.WriteAllTextAsync(sidecarPath, "<x:xmpmeta xmlns:x=\"adobe:ns:meta/\" />");
            var originalWriteTime = new DateTime(2020, 5, 6, 7, 8, 9, DateTimeKind.Utc);
            File.SetLastWriteTimeUtc(photoPaths[0], originalWriteTime);
            var sourcePaths = photoPaths.Append(videoPath).Append(sidecarPath).ToArray();
            var originalHashes = await HashFilesAsync(sourcePaths);
            Environment.SetEnvironmentVariable(
                "XDG_DATA_HOME",
                Path.Combine(temporaryRoot.FullName, "data"));

            using var factory = new WebApplicationFactory<Program>()
                .WithWebHostBuilder(builder =>
                    builder.ConfigureAppConfiguration((_, configuration) =>
                        configuration.AddInMemoryCollection(new Dictionary<string, string?>
                        {
                            ["PhotoLibrary:RootPath"] = libraryRoot.FullName
                        })));
            using var client = factory.CreateClient();

            Assert.Equal("Completed", (await StartAndWaitForScanAsync(client)).Status);

            var insideLibraryPlan = await client.PutAsJsonAsync(
                "/api/library/reorganization/plan",
                new
                {
                    targetRoot = Path.Combine(libraryRoot.FullName, "organized"),
                    folderPaths = new[] { "Trips/2025", "Videos" }
                });
            Assert.Equal(HttpStatusCode.BadRequest, insideLibraryPlan.StatusCode);

            var ancestorOfLibraryPlan = await client.PutAsJsonAsync(
                "/api/library/reorganization/plan",
                new
                {
                    targetRoot = temporaryRoot.FullName,
                    folderPaths = new[] { "Trips/2025", "Videos" }
                });
            Assert.Equal(HttpStatusCode.BadRequest, ancestorOfLibraryPlan.StatusCode);

            var existingTargetPlan = await client.PutAsJsonAsync(
                "/api/library/reorganization/plan",
                new
                {
                    targetRoot = existingTargetRoot.FullName,
                    folderPaths = new[] { "Trips/2025", "Videos" }
                });
            Assert.Equal(HttpStatusCode.BadRequest, existingTargetPlan.StatusCode);

            var savePlan = await client.PutAsJsonAsync(
                "/api/library/reorganization/plan",
                new
                {
                    targetRoot,
                    folderPaths = new[] { "Trips/2025", "Videos" }
                });
            Assert.Equal(HttpStatusCode.OK, savePlan.StatusCode);
            Assert.False(Directory.Exists(targetRoot));

            using var plan = JsonDocument.Parse(await savePlan.Content.ReadAsStringAsync());
            Assert.Equal(
                new[] { "Trips", "Trips/2025", "Videos" },
                plan.RootElement.GetProperty("folderPaths")
                    .EnumerateArray()
                    .Select(folder => folder.GetString())
                    .ToArray());

            using var photoPage = await GetJsonAsync(
                client,
                "/api/library/reorganization/photos?page=1&pageSize=20");
            var mediaItems = photoPage.RootElement.GetProperty("items").EnumerateArray().ToArray();
            Assert.Equal(3, mediaItems.Length);
            Assert.Contains(
                mediaItems,
                item => item.GetProperty("mediaType").GetString() == "video");
            var mediaItemIds = mediaItems
                .Select(item => item.GetProperty("id").GetGuid())
                .ToArray();
            using var allUnassigned = await GetJsonAsync(
                client,
                "/api/library/reorganization/photos?page=1&pageSize=20&filter=unassigned");
            Assert.Equal(3, allUnassigned.RootElement.GetProperty("totalCount").GetInt32());

            var unassignedCopy = await client.PostAsJsonAsync(
                "/api/library/reorganization/copy",
                new { confirmed = true });
            Assert.Equal(HttpStatusCode.Conflict, unassignedCopy.StatusCode);
            Assert.False(Directory.Exists(targetRoot));

            var assign = await client.PutAsJsonAsync(
                "/api/library/reorganization/assignments",
                new { mediaItemIds, folderPath = "Trips/2025" });
            Assert.Equal(HttpStatusCode.NoContent, assign.StatusCode);
            using var noUnassigned = await GetJsonAsync(
                client,
                "/api/library/reorganization/photos?page=1&pageSize=20&filter=unassigned");
            Assert.Equal(0, noUnassigned.RootElement.GetProperty("totalCount").GetInt32());

            var unconfirmedCopy = await client.PostAsJsonAsync(
                "/api/library/reorganization/copy",
                new { confirmed = false });
            Assert.Equal(HttpStatusCode.BadRequest, unconfirmedCopy.StatusCode);
            Assert.False(Directory.Exists(targetRoot));

            var startCopy = await client.PostAsJsonAsync(
                "/api/library/reorganization/copy",
                new { confirmed = true });
            Assert.Equal(HttpStatusCode.Accepted, startCopy.StatusCode);
            using var startedJob = JsonDocument.Parse(await startCopy.Content.ReadAsStringAsync());
            var jobId = startedJob.RootElement.GetProperty("id").GetGuid();
            var completedJob = await WaitForCopyAsync(client, jobId);

            Assert.Equal("Completed", completedJob.Status);
            Assert.Equal(3, completedJob.TotalCount);
            Assert.Equal(3, completedJob.CopiedCount);
            Assert.Equal(0, completedJob.FailedCount);

            var destinationFiles = Directory.EnumerateFiles(
                    targetRoot,
                    "*",
                    SearchOption.AllDirectories)
                .ToArray();
            Assert.Contains(destinationFiles, path => Path.GetFileName(path) == "same.jpg");
            Assert.Contains(destinationFiles, path => Path.GetFileName(path) == "same (2).jpg");
            Assert.Contains(destinationFiles, path => Path.GetFileName(path) == "clip.mp4");
            var copiedSidecar = Path.Combine(targetRoot, "Trips", "2025", "same.xmp");
            Assert.Equal(
                await File.ReadAllTextAsync(sidecarPath),
                await File.ReadAllTextAsync(copiedSidecar));
            Assert.Equal(
                originalWriteTime,
                File.GetLastWriteTimeUtc(Path.Combine(targetRoot, "Trips", "2025", "same.jpg")));
            var copiedHashes = await HashFilesAsync(destinationFiles);
            Assert.Equal(
                originalHashes.Values.OrderBy(hash => hash, StringComparer.Ordinal),
                copiedHashes.Values.OrderBy(hash => hash, StringComparer.Ordinal));

            foreach (var sourcePath in sourcePaths)
            {
                Assert.True(File.Exists(sourcePath));
                Assert.Equal(originalHashes[sourcePath], await HashFileAsync(sourcePath));
            }
        }
        finally
        {
            Environment.SetEnvironmentVariable("XDG_DATA_HOME", originalXdgDataHome);
            temporaryRoot.Delete(recursive: true);
        }
    }

    [Fact]
    public void PathPolicyRejectsOverlongNamesAndInsufficientSpace()
    {
        Assert.True(ReorganizationPathPolicy.TryValidateLength("/target", "Trips/photo.jpg", 10, out _));
        Assert.False(ReorganizationPathPolicy.TryValidateLength(
            "/target",
            $"Trips/{new string('a', 250)}.jpg",
            10,
            out var nameError));
        Assert.Contains("too long", nameError);
        Assert.False(ReorganizationPathPolicy.TryValidateLength(
            "/target",
            string.Join('/', Enumerable.Repeat(new string('b', 200), 21)),
            0,
            out _));

        Assert.True(ReorganizationPathPolicy.TryEnsureFreeSpace(Path.GetTempPath(), 1, out _));
        Assert.False(ReorganizationPathPolicy.TryEnsureFreeSpace(
            Path.GetTempPath(),
            long.MaxValue / 2,
            out var spaceError));
        Assert.Contains("Not enough free space", spaceError);
    }

    private static async Task<(string Status, int TotalCount, int CopiedCount, int FailedCount)>
        WaitForCopyAsync(HttpClient client, Guid jobId)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        while (!timeout.IsCancellationRequested)
        {
            using var response = await client.GetAsync(
                $"/api/library/reorganization/copy/{jobId}",
                timeout.Token);
            response.EnsureSuccessStatusCode();
            using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            var job = document.RootElement;
            var status = job.GetProperty("status").GetString()!;
            var result = (
                status,
                job.GetProperty("totalCount").GetInt32(),
                job.GetProperty("copiedCount").GetInt32(),
                job.GetProperty("failedCount").GetInt32());
            if (status is not ("Queued" or "Running" or "Cancelling"))
            {
                return result;
            }

            await Task.Delay(50, timeout.Token);
        }

        throw new TimeoutException("The reorganization copy did not finish in time.");
    }

    private static async Task<ScanStatus> StartAndWaitForScanAsync(HttpClient client)
    {
        var accepted = await client.PostAsync("/api/library/scans", content: null);
        Assert.Equal(HttpStatusCode.Accepted, accepted.StatusCode);
        using var acceptedDocument = JsonDocument.Parse(
            await accepted.Content.ReadAsStringAsync());
        var id = acceptedDocument.RootElement.GetProperty("id").GetGuid();

        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        while (!timeout.IsCancellationRequested)
        {
            var status = await client.GetFromJsonAsync<ScanStatus>(
                $"/api/library/scans/{id}",
                timeout.Token);
            Assert.NotNull(status);
            if (status.Status is not ("Queued" or "Running"))
            {
                return status;
            }

            await Task.Delay(50, timeout.Token);
        }

        throw new TimeoutException("The synthetic library scan did not finish in time.");
    }

    private static async Task<JsonDocument> GetJsonAsync(HttpClient client, string path)
    {
        using var response = await client.GetAsync(path);
        response.EnsureSuccessStatusCode();
        return JsonDocument.Parse(await response.Content.ReadAsStringAsync());
    }

    private static async Task<Dictionary<string, string>> HashFilesAsync(
        IEnumerable<string> paths)
    {
        var hashes = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var path in paths)
        {
            hashes.Add(path, await HashFileAsync(path));
        }

        return hashes;
    }

    private static async Task<string> HashFileAsync(string path)
    {
        await using var stream = File.OpenRead(path);
        return Convert.ToHexString(await SHA256.HashDataAsync(stream));
    }

    private sealed record ScanStatus(string Status);
}
