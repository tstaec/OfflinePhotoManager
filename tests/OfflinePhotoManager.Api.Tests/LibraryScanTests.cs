using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using ImageMagick;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;

namespace OfflinePhotoManager.Api.Tests;

[Collection(EnvironmentVariableTestCollection.Name)]
public sealed class LibraryScanTests
{
    private const string RotatedSampleJpeg = """
/9j/4AAQSkZJRgABAQAAAQABAAD/4QBCRXhpZgAATU0AKgAAAAgAAgESAAMAAAABAAYAAJADAAIAAAAUAAAAJgAAAAAyMDI1OjAx
OjAyIDAzOjA0OjA1AP/bAEMABQMEBAQDBQQEBAUFBQYHDAgHBwcHDwsLCQwRDxISEQ8RERMWHBcTFBoVEREYIRgaHR0fHx8TFyIk
Ih4kHB4fHv/bAEMBBQUFBwYHDggIDh4UERQeHh4eHh4eHh4eHh4eHh4eHh4eHh4eHh4eHh4eHh4eHh4eHh4eHh4eHh4eHh4eHh4
eHv/AABEIAFAAeAMBIgACEQEDEQH/xAAfAAABBQEBAQEBAQAAAAAAAAAAAQIDBAUGBwgJCgv/xAC1EAACAQMDAgQDBQUEBAAAAX0B
AgMABBEFEiExQQYTUWEHInEUMoGRoQgjQrHBFVLR8CQzYnKCCQoWFxgZGiUmJygpKjQ1Njc4OTpDREVGR0hISUpTVFVWV1hZWmNk
ZmdoaWpzdHV2d3h5eoOEhYaHiImKkpOUlZaXmJmaoqOkpaanqKmqsrO0tba3uLm6wsPExcbHyMnK0tPU1dbX2Nna4eLj5OXm5+jp
6vHy8/T19vf4+fr/xAAfAQADAQEBAQEBAQEBAAAAAAAAAQIDBAUGBwgJCgv/xAC1EQACAQIEBAMEBwUEBAABAncAAQIDEQQFITEG
EkFRB2FxEyIygQgUQpGhscEJIzNS8BVictEKFiQ04SXxFxgZGiYnKCkqNTY3ODk6Q0RFRkdISUpTVFVWV1hZWmNkZWZnaGlqc3R1
dnd4eXqCg4SFhoeIiYqSk5SVlpeYmZqio6Slpqeoqaqys7S1tre4ubrCw8TFxsfIycrS09TV1tfY2dri4+Tl5ufo6ery8/T19vf4
+fr/2gAMAwEAAhEDEQA/AMeiiivqz5oKKKKACiiigAooooAKKKKACiiigAooooAKKKKACiiigAooooAKKKKACiiigAooooAKKKKA
CiiigAooooAKKKKACiiigAooooAKKKKACiiigAooooAKKKKACiiigAooooAKKKKACiiigAooooAKKKKACiiigAooooAKKKKACiii
gAooooAKKKKACiiigAooooAKKKKACiiigAooooA//9k=
""";

    private const string CorruptSampleJpeg = """
/9j/4AAQSkZJRgABAQAAAQABAAD/4QBCRXhpZgAATU0AKgAAAAgAAgESAAMAAAABAAYAAJADAAIAAAAUAAAAJgAAAAAyMDI1OjAxOjAyIDAzOjA0OjA1AP/bAEMAAwICAwICAwMDAwQFCAUFBAQFCgcHBggMCgwMCwoLCw0OEhANDhEOCwsQFhARExQVFRUMDxcYFhQYEhQVFP/bAEMBAwQEBQQFCQUFCRQNCw0UFBQUFBQUFBQUFBQUFBQUFBQUFBQUFBQUFBQUFBQUFBQUFBQUFBQUFBQUFBQUFBQUFBQUFBQUFP/AABEIAFAAeAMBIgACEQEDEQH/xAAfAAABBQEBAQEBAQAAAAAAAAAAAQIDBAUGBwgJCgv/xAC1EAACAQMDAgQDBQUEBAAAAX0BAgMABBEFEiExQQYTUWEHInEUMoGRoQgjQrHBFVLR8CQzYnKCCQoWFxgZGiUmJygpKjQ1Njc4OTpDREVGR0hISUpTVFVWV1hZWmNkZWZnaWpzdHV2eHl6goOEhYaHiImKkpOUlZaXmJmaoqOkpaanqKmqsrO0tba3uLm6wsPExcbHyMnK0tPU1dbX2Nna4eLj5OXm5+jp6vHy8/T19vf4+fr/xAAfAQADAQEBAQEBAQEAAAAAAAAAAQIDBAUGBwgJCgv/xAC1EQACAQIEBAMEBwUEBAABAncAAQIDEQQFITEGEkFRB2FxEyIygQgUQpGhscEJIzNS8BVictEKFiQ04SXxFxgZGiYnKCkqNTY3ODk6Q0RFRkdISUpTVFVWV1hZWmNkZWZnaWpzdHV2eHl6goOEhYaHiImKkpOUlZaXmJmaoqOkpaanqKmqsrO0tba3uLm6wsPExcbHyMnK0tPU1dbX2Nna4eLj5OXm5+jp6vHy8/T19vf4+fr/2gAMAwEAAhEDEQA/ANiiiiv30/iIKKKKACiiigAooooAKKKKACiiigAooooAKKKKACiiigAooooAKKKKACiiigAooooAKKKKACiiigAooooAKKKKACiiigAooooAKKKKACiiigAooooAKKKKACiiigAooooAKKKKACiiigAooooAKKKKACiiigAooooAKKKKACiiigAooooAKKKKACiiigAooooA/9k=
""";

    [Fact]
    public async Task ScanIndexesLocalMediaCreatesSeparatePreviewAndIsIdempotent()
    {
        var temporaryRoot = Directory.CreateTempSubdirectory("offline-photo-manager-tests-");
        var libraryRoot = Directory.CreateDirectory(Path.Combine(temporaryRoot.FullName, "library"));
        var dataRoot = Path.Combine(temporaryRoot.FullName, "data");
        var imagePath = Path.Combine(libraryRoot.FullName, "sample.jpg");
        var videoPath = Path.Combine(libraryRoot.FullName, "sample.mp4");
        var corruptImagePath = Path.Combine(libraryRoot.FullName, "corrupt.jpg");
        var originalXdgDataHome = Environment.GetEnvironmentVariable("XDG_DATA_HOME");

        try
        {
            await File.WriteAllBytesAsync(imagePath, Convert.FromBase64String(RotatedSampleJpeg));
            await File.WriteAllBytesAsync(videoPath, [0x00, 0x01, 0x02]);
            await File.WriteAllBytesAsync(
                corruptImagePath,
                Convert.FromBase64String(CorruptSampleJpeg));
            var originalImageLastModifiedUtc = File.GetLastWriteTimeUtc(imagePath);
            var originalImageHash = await HashFileAsync(imagePath);
            Environment.SetEnvironmentVariable("XDG_DATA_HOME", dataRoot);

            using var factory = new WebApplicationFactory<Program>()
                .WithWebHostBuilder(builder =>
                    builder.ConfigureAppConfiguration((_, configuration) =>
                        configuration.AddInMemoryCollection(new Dictionary<string, string?>
                        {
                            ["PhotoLibrary:RootPath"] = libraryRoot.FullName
                        })));
            using var client = factory.CreateClient();

            var firstJob = await StartAndWaitForScanAsync(client);
            Assert.Equal("Completed", firstJob.Status);
            Assert.Equal(3, firstJob.DiscoveredCount);
            Assert.Equal(3, firstJob.ProcessedCount);
            Assert.Equal(1, firstJob.FailedCount);

            using var firstPage = await GetPhotoPageAsync(client);
            var firstItems = firstPage.RootElement.GetProperty("items").EnumerateArray().ToArray();
            Assert.Equal(3, firstPage.RootElement.GetProperty("totalCount").GetInt32());

            var photo = Assert.Single(
                firstItems,
                item => item.GetProperty("fileName").GetString() == "sample.jpg");
            Assert.Equal(80, photo.GetProperty("width").GetInt32());
            Assert.Equal(120, photo.GetProperty("height").GetInt32());
            Assert.NotEqual(
                JsonValueKind.Null,
                photo.GetProperty("dateTakenUtc").ValueKind);

            var photoId = photo.GetProperty("id").GetString();
            var originalUrl = photo.GetProperty("originalUrl").GetString();
            Assert.Equal($"/api/photos/{photoId}/original", originalUrl);
            var originalResponse = await client.GetAsync(originalUrl);
            Assert.Equal(HttpStatusCode.OK, originalResponse.StatusCode);
            Assert.Equal(
                "image/jpeg",
                originalResponse.Content.Headers.ContentType?.MediaType);
            await using (var original = await originalResponse.Content.ReadAsStreamAsync())
            {
                Assert.Equal(originalImageHash, await SHA256.HashDataAsync(original));
            }

            var thumbnailResponse = await client.GetAsync($"/api/photos/{photoId}/thumbnail");
            Assert.Equal(HttpStatusCode.OK, thumbnailResponse.StatusCode);
            Assert.Equal("image/jpeg", thumbnailResponse.Content.Headers.ContentType?.MediaType);
            await using (var thumbnail = await thumbnailResponse.Content.ReadAsStreamAsync())
            using (var decodedThumbnail = new MagickImage(thumbnail))
            {
                Assert.True(decodedThumbnail.Width <= 480);
                Assert.True(decodedThumbnail.Height <= 360);
            }

            var corrupt = Assert.Single(
                firstItems,
                item => item.GetProperty("fileName").GetString() == "corrupt.jpg");
            Assert.False(string.IsNullOrWhiteSpace(
                corrupt.GetProperty("processingError").GetString()));
            var video = Assert.Single(
                firstItems,
                item => item.GetProperty("fileName").GetString() == "sample.mp4");
            Assert.Equal(JsonValueKind.Null, video.GetProperty("originalUrl").ValueKind);

            if (OperatingSystem.IsLinux())
            {
                File.Delete(imagePath);
                File.CreateSymbolicLink(imagePath, "/etc/passwd");
                var linkedOriginal = await client.GetAsync(originalUrl);
                Assert.Equal(HttpStatusCode.NotFound, linkedOriginal.StatusCode);
                File.Delete(imagePath);
                await File.WriteAllBytesAsync(
                    imagePath,
                    Convert.FromBase64String(RotatedSampleJpeg));
                File.SetLastWriteTimeUtc(imagePath, originalImageLastModifiedUtc);
            }

            var thumbnailPath = Path.Combine(
                dataRoot,
                "offline-photo-manager",
                "thumbnails",
                $"{Guid.Parse(photoId!):N}.jpg");
            var previousThumbnailWriteTime = new DateTime(2001, 1, 1, 0, 0, 0, DateTimeKind.Utc);
            File.SetLastWriteTimeUtc(thumbnailPath, previousThumbnailWriteTime);
            var secondJob = await StartAndWaitForScanAsync(client);
            Assert.Equal("Completed", secondJob.Status);
            Assert.Equal(2, secondJob.SkippedCount);
            Assert.Equal(previousThumbnailWriteTime, File.GetLastWriteTimeUtc(thumbnailPath));
            using var secondPage = await GetPhotoPageAsync(client);
            Assert.Equal(3, secondPage.RootElement.GetProperty("totalCount").GetInt32());
            var persistedPhoto = Assert.Single(
                secondPage.RootElement.GetProperty("items").EnumerateArray(),
                item => item.GetProperty("fileName").GetString() == "sample.jpg");
            Assert.Equal(photoId, persistedPhoto.GetProperty("id").GetString());

            await Task.Delay(25);
            var verifiedJob = await StartAndWaitForScanAsync(client, fullVerification: true);
            Assert.Equal("Completed", verifiedJob.Status);
            Assert.True(verifiedJob.ForceFullVerification);
            Assert.Equal(0, verifiedJob.SkippedCount);
            Assert.True(File.GetLastWriteTimeUtc(thumbnailPath) > previousThumbnailWriteTime);

            var currentImageHash = await HashFileAsync(imagePath);
            Assert.Equal(originalImageHash, currentImageHash);
            Assert.True(Directory.Exists(Path.Combine(dataRoot, "offline-photo-manager", "thumbnails")));
            if (OperatingSystem.IsLinux())
            {
                var catalogFile = Path.Combine(dataRoot, "offline-photo-manager", "catalog.db");
                Assert.Equal(
                    UnixFileMode.UserRead | UnixFileMode.UserWrite,
                    File.GetUnixFileMode(catalogFile));
            }
        }
        finally
        {
            Environment.SetEnvironmentVariable("XDG_DATA_HOME", originalXdgDataHome);
            temporaryRoot.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task DirectoryPickerListsFoldersAndPersistsTheSelectedLibrary()
    {
        var temporaryRoot = Directory.CreateTempSubdirectory("offline-photo-manager-picker-");
        var libraryRoot = Directory.CreateDirectory(Path.Combine(temporaryRoot.FullName, "library"));
        var dataRoot = Path.Combine(temporaryRoot.FullName, "data");
        var originalXdgDataHome = Environment.GetEnvironmentVariable("XDG_DATA_HOME");
        var originalLibraryRoot = Environment.GetEnvironmentVariable("PhotoLibrary__RootPath");

        try
        {
            Environment.SetEnvironmentVariable("XDG_DATA_HOME", dataRoot);
            Environment.SetEnvironmentVariable("PhotoLibrary__RootPath", null);

            using var factory = new WebApplicationFactory<Program>();
            using var client = factory.CreateClient();

            var browseResponse = await client.GetAsync(
                $"/api/library/directories?path={Uri.EscapeDataString(temporaryRoot.FullName)}");
            browseResponse.EnsureSuccessStatusCode();
            using var listing = JsonDocument.Parse(
                await browseResponse.Content.ReadAsStringAsync());
            Assert.Contains(
                listing.RootElement.GetProperty("directories").EnumerateArray(),
                directory => directory.GetProperty("name").GetString() == "library");

            var selectionResponse = await client.PostAsJsonAsync(
                "/api/library/selection",
                new { rootPath = libraryRoot.FullName });
            selectionResponse.EnsureSuccessStatusCode();
            using var selected = JsonDocument.Parse(
                await selectionResponse.Content.ReadAsStringAsync());
            Assert.True(selected.RootElement.GetProperty("isConfigured").GetBoolean());
            Assert.Equal(
                libraryRoot.FullName,
                selected.RootElement.GetProperty("rootPath").GetString());

            var selectedPathFile = Path.Combine(
                dataRoot,
                "offline-photo-manager",
                "selected-library.txt");
            Assert.Equal(
                libraryRoot.FullName,
                await File.ReadAllTextAsync(selectedPathFile));
            if (OperatingSystem.IsLinux())
            {
                Assert.Equal(
                    UnixFileMode.UserRead | UnixFileMode.UserWrite,
                    File.GetUnixFileMode(selectedPathFile));

                var protectedBrowse = await client.GetAsync("/api/library/directories?path=%2Fproc");
                Assert.Equal(HttpStatusCode.BadRequest, protectedBrowse.StatusCode);

                var protectedSelection = await client.PostAsJsonAsync(
                    "/api/library/selection",
                    new { rootPath = "/proc" });
                Assert.Equal(HttpStatusCode.BadRequest, protectedSelection.StatusCode);

                var linkPath = Path.Combine(temporaryRoot.FullName, "library-link");
                Directory.CreateSymbolicLink(linkPath, libraryRoot.FullName);
                var linkedSelection = await client.PostAsJsonAsync(
                    "/api/library/selection",
                    new { rootPath = linkPath });
                Assert.Equal(HttpStatusCode.BadRequest, linkedSelection.StatusCode);

                var refreshedBrowse = await client.GetAsync(
                    $"/api/library/directories?path={Uri.EscapeDataString(temporaryRoot.FullName)}");
                refreshedBrowse.EnsureSuccessStatusCode();
                using var refreshedListing = JsonDocument.Parse(
                    await refreshedBrowse.Content.ReadAsStringAsync());
                Assert.DoesNotContain(
                    refreshedListing.RootElement.GetProperty("directories").EnumerateArray(),
                    directory => directory.GetProperty("name").GetString() == "library-link");
            }
        }
        finally
        {
            Environment.SetEnvironmentVariable("XDG_DATA_HOME", originalXdgDataHome);
            Environment.SetEnvironmentVariable("PhotoLibrary__RootPath", originalLibraryRoot);
            temporaryRoot.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task ScanEndpointRejectsUnconfiguredLibrary()
    {
        var temporaryRoot = Directory.CreateTempSubdirectory("offline-photo-manager-unconfigured-");
        var originalXdgDataHome = Environment.GetEnvironmentVariable("XDG_DATA_HOME");
        var originalLibraryRoot = Environment.GetEnvironmentVariable("PhotoLibrary__RootPath");

        try
        {
            Environment.SetEnvironmentVariable(
                "XDG_DATA_HOME",
                Path.Combine(temporaryRoot.FullName, "data"));
            Environment.SetEnvironmentVariable("PhotoLibrary__RootPath", null);

            using var factory = new WebApplicationFactory<Program>();
            using var client = factory.CreateClient();

            var response = await client.PostAsync("/api/library/scans", content: null);
            Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        }
        finally
        {
            Environment.SetEnvironmentVariable("XDG_DATA_HOME", originalXdgDataHome);
            Environment.SetEnvironmentVariable("PhotoLibrary__RootPath", originalLibraryRoot);
            temporaryRoot.Delete(recursive: true);
        }
    }

    private static async Task<JsonDocument> GetPhotoPageAsync(HttpClient client)
    {
        var response = await client.GetAsync("/api/photos?page=1&pageSize=60");
        response.EnsureSuccessStatusCode();
        return JsonDocument.Parse(await response.Content.ReadAsStringAsync());
    }

    private static async Task<byte[]> HashFileAsync(string path)
    {
        await using var stream = File.OpenRead(path);
        return await SHA256.HashDataAsync(stream);
    }

    private static async Task<ScanJob> StartAndWaitForScanAsync(
        HttpClient client,
        bool fullVerification = false)
    {
        var response = await client.PostAsync(
            $"/api/library/scans?fullVerification={fullVerification.ToString().ToLowerInvariant()}",
            content: null);
        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        using var acceptedJob = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var id = acceptedJob.RootElement.GetProperty("id").GetString();
        Assert.NotNull(id);

        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        while (!timeout.IsCancellationRequested)
        {
            var statusResponse = await client.GetAsync($"/api/library/scans/{id}", timeout.Token);
            statusResponse.EnsureSuccessStatusCode();
            using var status = JsonDocument.Parse(
                await statusResponse.Content.ReadAsStringAsync(timeout.Token));
            var root = status.RootElement;
            var job = new ScanJob(
                root.GetProperty("status").GetString()!,
                root.GetProperty("discoveredCount").GetInt32(),
                root.GetProperty("processedCount").GetInt32(),
                root.GetProperty("skippedCount").GetInt32(),
                root.GetProperty("failedCount").GetInt32());
            job = job with
            {
                ForceFullVerification = root.GetProperty("forceFullVerification").GetBoolean()
            };
            if (job.Status is not ("Queued" or "Running"))
            {
                return job;
            }

            await Task.Delay(50, timeout.Token);
        }

        throw new TimeoutException("The generated-media scan did not finish in time.");
    }

    private sealed record ScanJob(
        string Status,
        int DiscoveredCount,
        int ProcessedCount,
        int SkippedCount,
        int FailedCount)
    {
        public bool ForceFullVerification { get; init; }
    }
}
