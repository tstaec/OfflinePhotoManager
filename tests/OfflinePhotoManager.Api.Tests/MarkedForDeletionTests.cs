using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using ImageMagick;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;

namespace OfflinePhotoManager.Api.Tests;

[Collection(EnvironmentVariableTestCollection.Name)]
public sealed class MarkedForDeletionTests
{
    [Fact]
    public async Task MarkingHidesFileWithoutDeletingItAndCanBeReversedAfterRescan()
    {
        var temporaryRoot = Directory.CreateTempSubdirectory("offline-photo-manager-marked-");
        var libraryRoot = Directory.CreateDirectory(Path.Combine(temporaryRoot.FullName, "library"));
        var dataRoot = Path.Combine(temporaryRoot.FullName, "data");
        var photoPath = Path.Combine(libraryRoot.FullName, "keep-me.jpg");
        var originalXdgDataHome = Environment.GetEnvironmentVariable("XDG_DATA_HOME");

        try
        {
            using (var image = new MagickImage(MagickColors.Blue, 32, 24))
            {
                image.Write(photoPath, MagickFormat.Jpeg);
            }

            var originalHash = await HashFileAsync(photoPath);
            Environment.SetEnvironmentVariable("XDG_DATA_HOME", dataRoot);
            using var factory = new WebApplicationFactory<Program>()
                .WithWebHostBuilder(builder =>
                    builder.ConfigureAppConfiguration((_, configuration) =>
                        configuration.AddInMemoryCollection(new Dictionary<string, string?>
                        {
                            ["PhotoLibrary:RootPath"] = libraryRoot.FullName
                        })));
            using var client = factory.CreateClient();

            Assert.Equal("Completed", (await StartAndWaitForScanAsync(client)).Status);
            using var initialPage = await GetPhotoPageAsync(
                client,
                "/api/photos?page=1&pageSize=60");
            var initialPhoto = Assert.Single(
                initialPage.RootElement.GetProperty("items").EnumerateArray());
            var photoId = initialPhoto.GetProperty("id").GetString();
            Assert.NotNull(photoId);

            var markResponse = await client.PostAsync(
                $"/api/photos/{photoId}/mark-for-deletion",
                content: null);
            Assert.Equal(HttpStatusCode.NoContent, markResponse.StatusCode);

            using var activePage = await GetPhotoPageAsync(
                client,
                "/api/photos?page=1&pageSize=60");
            Assert.Equal(0, activePage.RootElement.GetProperty("totalCount").GetInt32());
            using var markedPage = await GetPhotoPageAsync(
                client,
                "/api/photos/marked-for-deletion?page=1&pageSize=60");
            Assert.Equal(1, markedPage.RootElement.GetProperty("totalCount").GetInt32());
            Assert.Equal(
                photoId,
                Assert.Single(markedPage.RootElement.GetProperty("items").EnumerateArray())
                    .GetProperty("id")
                    .GetString());
            Assert.True(File.Exists(photoPath));
            Assert.Equal(originalHash, await HashFileAsync(photoPath));

            Assert.Equal("Completed", (await StartAndWaitForScanAsync(client)).Status);
            using var afterRescan = await GetPhotoPageAsync(
                client,
                "/api/photos/marked-for-deletion?page=1&pageSize=60");
            Assert.Equal(1, afterRescan.RootElement.GetProperty("totalCount").GetInt32());

            var restoreResponse = await client.PostAsync(
                $"/api/photos/{photoId}/restore",
                content: null);
            Assert.Equal(HttpStatusCode.NoContent, restoreResponse.StatusCode);
            using var restoredPage = await GetPhotoPageAsync(
                client,
                "/api/photos?page=1&pageSize=60");
            Assert.Equal(1, restoredPage.RootElement.GetProperty("totalCount").GetInt32());
            using var emptyMarkedPage = await GetPhotoPageAsync(
                client,
                "/api/photos/marked-for-deletion?page=1&pageSize=60");
            Assert.Equal(0, emptyMarkedPage.RootElement.GetProperty("totalCount").GetInt32());
            Assert.Equal(originalHash, await HashFileAsync(photoPath));
        }
        finally
        {
            Environment.SetEnvironmentVariable("XDG_DATA_HOME", originalXdgDataHome);
            temporaryRoot.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task PhotoListsSupportExactAndInclusiveDateRangeFilters()
    {
        var temporaryRoot = Directory.CreateTempSubdirectory("offline-photo-manager-date-filter-");
        var libraryRoot = Directory.CreateDirectory(Path.Combine(temporaryRoot.FullName, "library"));
        var dataRoot = Path.Combine(temporaryRoot.FullName, "data");
        var firstPath = Path.Combine(libraryRoot.FullName, "first.jpg");
        var secondPath = Path.Combine(libraryRoot.FullName, "second.jpg");
        var originalXdgDataHome = Environment.GetEnvironmentVariable("XDG_DATA_HOME");
        var firstDate = new DateOnly(2025, 5, 10);
        var secondDate = new DateOnly(2025, 5, 12);
        var firstDateText = firstDate.ToString("yyyy-MM-dd");
        var secondDateText = secondDate.ToString("yyyy-MM-dd");

        try
        {
            using (var firstImage = new MagickImage(MagickColors.Blue, 32, 24))
            using (var secondImage = new MagickImage(MagickColors.Red, 32, 24))
            {
                firstImage.Write(firstPath, MagickFormat.Jpeg);
                secondImage.Write(secondPath, MagickFormat.Jpeg);
            }

            File.SetLastWriteTimeUtc(
                firstPath,
                firstDate.ToDateTime(new TimeOnly(12, 0), DateTimeKind.Local).ToUniversalTime());
            File.SetLastWriteTimeUtc(
                secondPath,
                secondDate.ToDateTime(new TimeOnly(12, 0), DateTimeKind.Local).ToUniversalTime());
            Environment.SetEnvironmentVariable("XDG_DATA_HOME", dataRoot);
            using var factory = new WebApplicationFactory<Program>()
                .WithWebHostBuilder(builder =>
                    builder.ConfigureAppConfiguration((_, configuration) =>
                        configuration.AddInMemoryCollection(new Dictionary<string, string?>
                        {
                            ["PhotoLibrary:RootPath"] = libraryRoot.FullName
                        })));
            using var client = factory.CreateClient();

            Assert.Equal("Completed", (await StartAndWaitForScanAsync(client)).Status);

            using var exactDatePage = await GetPhotoPageAsync(
                client,
                $"/api/photos?page=1&pageSize=60&date={firstDateText}");
            Assert.Equal(1, exactDatePage.RootElement.GetProperty("totalCount").GetInt32());
            Assert.Equal(
                "first.jpg",
                Assert.Single(exactDatePage.RootElement.GetProperty("items").EnumerateArray())
                    .GetProperty("fileName")
                    .GetString());

            using var rangePage = await GetPhotoPageAsync(
                client,
                $"/api/photos?page=1&pageSize=60&fromDate={firstDateText}&toDate={secondDateText}");
            Assert.Equal(2, rangePage.RootElement.GetProperty("totalCount").GetInt32());

            var invalidRange = await client.GetAsync(
                $"/api/photos?page=1&pageSize=60&fromDate={secondDateText}&toDate={firstDateText}");
            Assert.Equal(HttpStatusCode.BadRequest, invalidRange.StatusCode);
            var mixedFilter = await client.GetAsync(
                $"/api/photos?page=1&pageSize=60&date={firstDateText}&fromDate={firstDateText}");
            Assert.Equal(HttpStatusCode.BadRequest, mixedFilter.StatusCode);

            using var photoPage = await GetPhotoPageAsync(
                client,
                "/api/photos?page=1&pageSize=60");
            var firstPhoto = Assert.Single(
                photoPage.RootElement.GetProperty("items").EnumerateArray(),
                photo => photo.GetProperty("fileName").GetString() == "first.jpg");
            var firstPhotoId = firstPhoto.GetProperty("id").GetString();
            Assert.NotNull(firstPhotoId);
            var markResponse = await client.PostAsync(
                $"/api/photos/{firstPhotoId}/mark-for-deletion",
                content: null);
            Assert.Equal(HttpStatusCode.NoContent, markResponse.StatusCode);

            using var markedRangePage = await GetPhotoPageAsync(
                client,
                $"/api/photos/marked-for-deletion?page=1&pageSize=60&date={firstDateText}");
            Assert.Equal(1, markedRangePage.RootElement.GetProperty("totalCount").GetInt32());
            using var activeExactDatePage = await GetPhotoPageAsync(
                client,
                $"/api/photos?page=1&pageSize=60&date={firstDateText}");
            Assert.Equal(0, activeExactDatePage.RootElement.GetProperty("totalCount").GetInt32());
        }
        finally
        {
            Environment.SetEnvironmentVariable("XDG_DATA_HOME", originalXdgDataHome);
            temporaryRoot.Delete(recursive: true);
        }
    }

    private static async Task<JobStatus> StartAndWaitForScanAsync(HttpClient client)
    {
        var accepted = await client.PostAsync("/api/library/scans", content: null);
        Assert.Equal(HttpStatusCode.Accepted, accepted.StatusCode);
        using var acceptedDocument = JsonDocument.Parse(
            await accepted.Content.ReadAsStringAsync());
        var id = acceptedDocument.RootElement.GetProperty("id").GetString();
        Assert.NotNull(id);

        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        while (!timeout.IsCancellationRequested)
        {
            var response = await client.GetAsync(
                $"/api/library/scans/{id}",
                timeout.Token);
            response.EnsureSuccessStatusCode();
            using var status = JsonDocument.Parse(
                await response.Content.ReadAsStringAsync(timeout.Token));
            var root = status.RootElement;
            var job = new JobStatus(root.GetProperty("status").GetString()!);
            if (job.Status is not ("Queued" or "Running"))
            {
                return job;
            }

            await Task.Delay(50, timeout.Token);
        }

        throw new TimeoutException("The generated-media scan did not finish in time.");
    }

    private static async Task<JsonDocument> GetPhotoPageAsync(HttpClient client, string path)
    {
        var response = await client.GetAsync(path);
        response.EnsureSuccessStatusCode();
        return JsonDocument.Parse(await response.Content.ReadAsStringAsync());
    }

    private static async Task<byte[]> HashFileAsync(string path)
    {
        await using var stream = File.OpenRead(path);
        return await SHA256.HashDataAsync(stream);
    }

    private sealed record JobStatus(string Status);
}
