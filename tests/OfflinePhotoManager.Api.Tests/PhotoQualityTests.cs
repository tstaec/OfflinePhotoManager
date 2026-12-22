using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ImageMagick;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using OfflinePhotoManager.Api.Data;
using OfflinePhotoManager.Api.Services;

namespace OfflinePhotoManager.Api.Tests;

[Collection(EnvironmentVariableTestCollection.Name)]
public sealed class PhotoQualityTests
{
    [Fact]
    public async Task SecondInstanceCannotInterruptAnActiveQualityJob()
    {
        var temporaryRoot = Directory.CreateTempSubdirectory("offline-photo-manager-lock-");
        var originalXdgDataHome = Environment.GetEnvironmentVariable("XDG_DATA_HOME");
        var jobId = Guid.NewGuid();

        try
        {
            Environment.SetEnvironmentVariable("XDG_DATA_HOME", temporaryRoot.FullName);
            using (var first = new WebApplicationFactory<Program>())
            {
                using var firstClient = first.CreateClient();
                await using (var scope = first.Services.CreateAsyncScope())
                {
                    var db = scope.ServiceProvider.GetRequiredService<PhotoCatalogDbContext>();
                    db.QualityAnalysisJobs.Add(new QualityAnalysisJob
                    {
                        Id = jobId,
                        LibraryRoot = temporaryRoot.FullName,
                        Status = "Running",
                        CreatedUtc = DateTime.UtcNow
                    });
                    await db.SaveChangesAsync();
                }

                using var second = new WebApplicationFactory<Program>();
                var exception = Assert.Throws<InvalidOperationException>(() => second.CreateClient());
                Assert.Contains("Could not lock the photo catalog", exception.Message);

                await using var verifyScope = first.Services.CreateAsyncScope();
                var verifyDb = verifyScope.ServiceProvider.GetRequiredService<PhotoCatalogDbContext>();
                Assert.Equal("Running", (await verifyDb.QualityAnalysisJobs.SingleAsync()).Status);
            }

            using var restarted = new WebApplicationFactory<Program>();
            using var restartedClient = restarted.CreateClient();
            await using var restartedScope = restarted.Services.CreateAsyncScope();
            var restartedDb = restartedScope.ServiceProvider.GetRequiredService<PhotoCatalogDbContext>();
            Assert.Equal("Interrupted", (await restartedDb.QualityAnalysisJobs.SingleAsync()).Status);
        }
        finally
        {
            Environment.SetEnvironmentVariable("XDG_DATA_HOME", originalXdgDataHome);
            temporaryRoot.Delete(recursive: true);
        }
    }

    [Fact]
    public void QualityCheckNormalizesSixteenBitTiff()
    {
        var temporaryRoot = Directory.CreateTempSubdirectory("offline-photo-manager-quality-tiff-");
        var path = Path.Combine(temporaryRoot.FullName, "gray.tiff");

        try
        {
            using var image = new MagickImage(MagickColors.Gray, 128, 128)
            {
                Depth = 16
            };
            image.Write(path, MagickFormat.Tiff);

            var result = PhotoQualityDetector.Analyze(path);

            Assert.NotNull(result);
        }
        finally
        {
            temporaryRoot.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task QualityCheckFindsBlurredBlackAndWhitePhotosWithoutChangingOriginals()
    {
        var temporaryRoot = Directory.CreateTempSubdirectory("offline-photo-manager-quality-");
        var libraryRoot = Directory.CreateDirectory(Path.Combine(temporaryRoot.FullName, "library"));
        var dataRoot = Path.Combine(temporaryRoot.FullName, "data");
        var blurredPath = Path.Combine(libraryRoot.FullName, "blurred.jpg");
        var blackPath = Path.Combine(libraryRoot.FullName, "black.jpg");
        var whitePath = Path.Combine(libraryRoot.FullName, "white.jpg");
        var sharpPath = Path.Combine(libraryRoot.FullName, "sharp.jpg");
        var originalXdgDataHome = Environment.GetEnvironmentVariable("XDG_DATA_HOME");

        try
        {
            CreateSolidImage(blackPath, MagickColors.Black);
            CreateSolidImage(whitePath, MagickColors.White);
            CreatePatternImages(sharpPath, blurredPath);
            var originalHashes = new Dictionary<string, byte[]>();
            foreach (var path in Directory.EnumerateFiles(libraryRoot.FullName))
            {
                originalHashes[path] = await HashFileAsync(path);
            }

            Environment.SetEnvironmentVariable("XDG_DATA_HOME", dataRoot);
            using var factory = new WebApplicationFactory<Program>()
                .WithWebHostBuilder(builder =>
                    builder.ConfigureAppConfiguration((_, configuration) =>
                        configuration.AddInMemoryCollection(new Dictionary<string, string?>
                        {
                            ["PhotoLibrary:RootPath"] = libraryRoot.FullName
                        })));
            using var client = factory.CreateClient();

            var scan = await StartAndWaitAsync(
                client,
                "/api/library/scans",
                "/api/library/scans/{0}");
            Assert.Equal("Completed", scan.Status);
            Assert.Equal(0, scan.FailedCount);

            var accepted = await client.PostAsync("/api/library/quality", content: null);
            Assert.Equal(HttpStatusCode.Accepted, accepted.StatusCode);
            using var acceptedDocument = JsonDocument.Parse(
                await accepted.Content.ReadAsStringAsync());
            var jobId = acceptedDocument.RootElement.GetProperty("id").GetString();
            Assert.NotNull(jobId);

            var job = await WaitForQualityAnalysisAsync(client, jobId!);
            Assert.Equal("Completed", job.Status);
            Assert.Equal(4, job.ProcessedCount);
            Assert.Equal(3, job.FoundCount);
            Assert.Equal(0, job.FailedCount);

            var response = await client.GetAsync(
                $"/api/library/quality/{jobId}/issues?page=1&pageSize=100");
            response.EnsureSuccessStatusCode();
            using var resultDocument = JsonDocument.Parse(
                await response.Content.ReadAsStringAsync());
            var issues = resultDocument.RootElement
                .GetProperty("items")
                .EnumerateArray()
                .ToArray();
            Assert.Contains(issues, issue =>
                issue.GetProperty("issueType").GetString() == "VeryBlurry" &&
                issue.GetProperty("photo").GetProperty("fileName").GetString() == "blurred.jpg");
            Assert.Contains(issues, issue =>
                issue.GetProperty("issueType").GetString() == "NearlyBlack" &&
                issue.GetProperty("photo").GetProperty("fileName").GetString() == "black.jpg");
            Assert.Contains(issues, issue =>
                issue.GetProperty("issueType").GetString() == "NearlyWhite" &&
                issue.GetProperty("photo").GetProperty("fileName").GetString() == "white.jpg");
            Assert.DoesNotContain(issues, issue =>
                issue.GetProperty("photo").GetProperty("fileName").GetString() == "sharp.jpg");

            var photosResponse = await client.GetAsync("/api/photos?page=1&pageSize=100");
            photosResponse.EnsureSuccessStatusCode();
            using var photosDocument = JsonDocument.Parse(
                await photosResponse.Content.ReadAsStringAsync());
            var blurredPhoto = Assert.Single(
                photosDocument.RootElement.GetProperty("items").EnumerateArray(),
                photo => photo.GetProperty("fileName").GetString() == "blurred.jpg");
            var blurredPhotoId = blurredPhoto.GetProperty("id").GetString();
            Assert.NotNull(blurredPhotoId);
            var markResponse = await client.PostAsync(
                $"/api/photos/{blurredPhotoId}/mark-for-deletion",
                content: null);
            Assert.Equal(HttpStatusCode.NoContent, markResponse.StatusCode);

            var filteredResponse = await client.GetAsync(
                $"/api/library/quality/{jobId}/issues?page=1&pageSize=100");
            filteredResponse.EnsureSuccessStatusCode();
            using var filteredDocument = JsonDocument.Parse(
                await filteredResponse.Content.ReadAsStringAsync());
            Assert.Equal(
                2,
                filteredDocument.RootElement.GetProperty("totalCount").GetInt32());
            Assert.DoesNotContain(
                filteredDocument.RootElement.GetProperty("items").EnumerateArray(),
                issue => issue.GetProperty("photo").GetProperty("fileName").GetString() ==
                         "blurred.jpg");

            foreach (var (path, expectedHash) in originalHashes)
            {
                Assert.Equal(expectedHash, await HashFileAsync(path));
            }
        }
        finally
        {
            Environment.SetEnvironmentVariable("XDG_DATA_HOME", originalXdgDataHome);
            temporaryRoot.Delete(recursive: true);
        }
    }

    private static void CreateSolidImage(string path, IMagickColor<byte> color)
    {
        using var image = new MagickImage(color, 128, 128);
        image.Write(path, MagickFormat.Jpeg);
    }

    private static void CreatePatternImages(string sharpPath, string blurredPath)
    {
        const int size = 128;
        var header = Encoding.ASCII.GetBytes($"P6\n{size} {size}\n255\n");
        var bytes = new byte[header.Length + size * size * 3];
        header.CopyTo(bytes, 0);
        for (var y = 0; y < size; y++)
        {
            for (var x = 0; x < size; x++)
            {
                var value = ((x / 8 + y / 8) % 2 == 0) ? (byte)255 : (byte)0;
                var pixel = header.Length + (y * size + x) * 3;
                bytes[pixel] = value;
                bytes[pixel + 1] = value;
                bytes[pixel + 2] = value;
            }
        }

        using var sharp = new MagickImage(bytes);
        sharp.Quality = 100;
        sharp.Write(sharpPath, MagickFormat.Jpeg);
        sharp.Blur(0, 12);
        sharp.Write(blurredPath, MagickFormat.Jpeg);
    }

    private static async Task<JobStatus> StartAndWaitAsync(
        HttpClient client,
        string startEndpoint,
        string statusEndpoint)
    {
        var response = await client.PostAsync(startEndpoint, content: null);
        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        using var accepted = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var id = accepted.RootElement.GetProperty("id").GetString();
        Assert.NotNull(id);

        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        while (!timeout.IsCancellationRequested)
        {
            var statusResponse = await client.GetAsync(
                string.Format(statusEndpoint, id),
                timeout.Token);
            statusResponse.EnsureSuccessStatusCode();
            using var status = JsonDocument.Parse(
                await statusResponse.Content.ReadAsStringAsync(timeout.Token));
            var root = status.RootElement;
            var job = new JobStatus(
                root.GetProperty("status").GetString()!,
                root.GetProperty("failedCount").GetInt32());
            if (job.Status is not ("Queued" or "Running"))
            {
                return job;
            }

            await Task.Delay(50, timeout.Token);
        }

        throw new TimeoutException("The generated-media scan did not finish in time.");
    }

    private static async Task<QualityJobStatus> WaitForQualityAnalysisAsync(
        HttpClient client,
        string id)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        while (!timeout.IsCancellationRequested)
        {
            var response = await client.GetAsync(
                $"/api/library/quality/{id}",
                timeout.Token);
            response.EnsureSuccessStatusCode();
            using var status = JsonDocument.Parse(
                await response.Content.ReadAsStringAsync(timeout.Token));
            var root = status.RootElement;
            var job = new QualityJobStatus(
                root.GetProperty("status").GetString()!,
                root.GetProperty("processedCount").GetInt32(),
                root.GetProperty("foundCount").GetInt32(),
                root.GetProperty("failedCount").GetInt32());
            if (job.Status is not ("Queued" or "Running"))
            {
                return job;
            }

            await Task.Delay(50, timeout.Token);
        }

        throw new TimeoutException("The generated-media quality check did not finish in time.");
    }

    private static async Task<byte[]> HashFileAsync(string path)
    {
        await using var stream = File.OpenRead(path);
        return await SHA256.HashDataAsync(stream);
    }

    private sealed record JobStatus(string Status, int FailedCount);
    private sealed record QualityJobStatus(
        string Status,
        int ProcessedCount,
        int FoundCount,
        int FailedCount);
}
