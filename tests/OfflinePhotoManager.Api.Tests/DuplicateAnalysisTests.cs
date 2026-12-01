using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ImageMagick;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;

namespace OfflinePhotoManager.Api.Tests;

[Collection(EnvironmentVariableTestCollection.Name)]
public sealed class DuplicateAnalysisTests
{
    [Fact]
    public async Task AnalysisFindsExactResizedAndRotatedCopiesForManualReview()
    {
        var temporaryRoot = Directory.CreateTempSubdirectory("offline-photo-manager-duplicates-");
        var libraryRoot = Directory.CreateDirectory(Path.Combine(temporaryRoot.FullName, "library"));
        var dataRoot = Path.Combine(temporaryRoot.FullName, "data");
        var originalPath = Path.Combine(libraryRoot.FullName, "original.jpg");
        var exactCopyPath = Path.Combine(libraryRoot.FullName, "original-copy.jpg");
        var resizedPath = Path.Combine(libraryRoot.FullName, "resized.jpg");
        var rotatedPath = Path.Combine(libraryRoot.FullName, "rotated.jpg");
        var unrelatedPath = Path.Combine(libraryRoot.FullName, "unrelated.jpg");
        var unreadablePath = Path.Combine(libraryRoot.FullName, "unreadable.jpg");
        var unreadableCopyPath = Path.Combine(libraryRoot.FullName, "unreadable-copy.jpg");
        var originalXdgDataHome = Environment.GetEnvironmentVariable("XDG_DATA_HOME");

        try
        {
            CreatePatternImage(originalPath, 160, 120, inverted: false);
            File.Copy(originalPath, exactCopyPath);
            using (var original = new MagickImage(originalPath))
            {
                using var resized = (MagickImage)original.Clone();
                resized.Resize(48, 36);
                resized.Quality = 72;
                resized.Write(resizedPath, MagickFormat.Jpeg);

                using var rotated = (MagickImage)original.Clone();
                rotated.Rotate(90);
                rotated.Write(rotatedPath, MagickFormat.Jpeg);
            }

            CreatePatternImage(unrelatedPath, 160, 120, inverted: true);
            await File.WriteAllBytesAsync(unreadablePath, [0x00, 0x01, 0x02]);
            File.Copy(unreadablePath, unreadableCopyPath);

            var sourceHashes = new Dictionary<string, byte[]>();
            foreach (var path in Directory.EnumerateFiles(libraryRoot.FullName))
            {
                sourceHashes[path] = await HashFileAsync(path);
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
            Assert.Equal(2, scan.FailedCount);

            var accepted = await client.PostAsync("/api/library/duplicates", content: null);
            Assert.Equal(HttpStatusCode.Accepted, accepted.StatusCode);
            using var acceptedDocument = JsonDocument.Parse(
                await accepted.Content.ReadAsStringAsync());
            var jobId = acceptedDocument.RootElement.GetProperty("id").GetString();
            Assert.NotNull(jobId);

            var analysis = await WaitForAnalysisAsync(client, jobId!);
            Assert.Equal("Completed", analysis.Status);
            Assert.Equal(2, analysis.FailedCount);
            Assert.Equal(4, analysis.MaximumVisualDistance);
            Assert.Contains("could not be analyzed", analysis.ErrorMessage);

            var results = await client.GetAsync(
                $"/api/library/duplicates/{jobId}/suggestions?page=1&pageSize=100");
            results.EnsureSuccessStatusCode();
            using var resultDocument = JsonDocument.Parse(
                await results.Content.ReadAsStringAsync());
            var suggestions = resultDocument.RootElement
                .GetProperty("items")
                .EnumerateArray()
                .ToArray();

            Assert.Contains(suggestions, suggestion =>
                suggestion.GetProperty("matchType").GetString() == "Exact" &&
                HasPair(suggestion, "original.jpg", "original-copy.jpg"));
            Assert.Contains(suggestions, suggestion =>
                suggestion.GetProperty("matchType").GetString() == "Exact" &&
                HasPair(suggestion, "unreadable.jpg", "unreadable-copy.jpg"));
            var visualMatches = suggestions
                .Where(suggestion => suggestion.GetProperty("matchType").GetString() == "Visual")
                .ToArray();
            var visuallyMatchedNames = visualMatches
                .SelectMany(suggestion => new[]
                {
                    suggestion.GetProperty("first").GetProperty("fileName").GetString()!,
                    suggestion.GetProperty("second").GetProperty("fileName").GetString()!
                })
                .ToHashSet(StringComparer.Ordinal);
            Assert.True(
                visuallyMatchedNames.Contains("original.jpg") ||
                visuallyMatchedNames.Contains("original-copy.jpg"));
            Assert.Contains("resized.jpg", visuallyMatchedNames);
            Assert.Contains("rotated.jpg", visuallyMatchedNames);
            Assert.DoesNotContain(suggestions, suggestion =>
                suggestion.GetProperty("matchType").GetString() == "Visual" &&
                (suggestion.GetProperty("first").GetProperty("fileName").GetString() ==
                     "unrelated.jpg" ||
                 suggestion.GetProperty("second").GetProperty("fileName").GetString() ==
                     "unrelated.jpg"));

            var visualSuggestion = visualMatches.First();
            var suggestionId = visualSuggestion.GetProperty("id").GetString();
            var review = await client.PostAsJsonAsync(
                $"/api/library/duplicates/suggestions/{suggestionId}/review",
                new { decision = "Duplicate" });
            Assert.Equal(HttpStatusCode.OK, review.StatusCode);

            var reviewedResults = await client.GetAsync(
                $"/api/library/duplicates/{jobId}/suggestions?page=1&pageSize=100");
            using var reviewedDocument = JsonDocument.Parse(
                await reviewedResults.Content.ReadAsStringAsync());
            var reviewed = Assert.Single(
                reviewedDocument.RootElement.GetProperty("items").EnumerateArray(),
                suggestion => suggestion.GetProperty("id").GetString() == suggestionId);
            Assert.Equal(
                "Duplicate",
                reviewed.GetProperty("reviewDecision").GetString());

            var markedPhotoId = visualSuggestion.GetProperty("first")
                .GetProperty("id")
                .GetString();
            Assert.NotNull(markedPhotoId);
            var markResponse = await client.PostAsync(
                $"/api/photos/{markedPhotoId}/mark-for-deletion",
                content: null);
            Assert.Equal(HttpStatusCode.NoContent, markResponse.StatusCode);

            var filteredResults = await client.GetAsync(
                $"/api/library/duplicates/{jobId}/suggestions?page=1&pageSize=100");
            filteredResults.EnsureSuccessStatusCode();
            using var filteredDocument = JsonDocument.Parse(
                await filteredResults.Content.ReadAsStringAsync());
            Assert.DoesNotContain(
                filteredDocument.RootElement.GetProperty("items").EnumerateArray(),
                suggestion =>
                    suggestion.GetProperty("first").GetProperty("id").GetString() == markedPhotoId ||
                    suggestion.GetProperty("second").GetProperty("id").GetString() == markedPhotoId);

            foreach (var (path, expectedHash) in sourceHashes)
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

    [Fact]
    public async Task SameDateNumberedFilesAreNotSuggestedAsDuplicates()
    {
        var temporaryRoot = Directory.CreateTempSubdirectory("offline-photo-manager-date-names-");
        var libraryRoot = Directory.CreateDirectory(Path.Combine(temporaryRoot.FullName, "library"));
        var dataRoot = Path.Combine(temporaryRoot.FullName, "data");
        var firstPath = Path.Combine(libraryRoot.FullName, "20250102_123.jpg");
        var secondPath = Path.Combine(libraryRoot.FullName, "20250102_456.jpg");
        var exactSameDatePath = Path.Combine(libraryRoot.FullName, "20250102_789.jpg");
        var otherDatePath = Path.Combine(libraryRoot.FullName, "20250103_123.jpg");
        var originalXdgDataHome = Environment.GetEnvironmentVariable("XDG_DATA_HOME");

        try
        {
            CreatePatternImage(firstPath, 160, 120, inverted: false);
            using (var original = new MagickImage(firstPath))
            using (var resized = (MagickImage)original.Clone())
            {
                resized.Resize(48, 36);
                resized.Quality = 72;
                resized.Write(secondPath, MagickFormat.Jpeg);
            }
            File.Copy(firstPath, exactSameDatePath);
            File.Copy(firstPath, otherDatePath);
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

            var accepted = await client.PostAsync("/api/library/duplicates", content: null);
            Assert.Equal(HttpStatusCode.Accepted, accepted.StatusCode);
            using var acceptedDocument = JsonDocument.Parse(
                await accepted.Content.ReadAsStringAsync());
            var jobId = acceptedDocument.RootElement.GetProperty("id").GetString();
            Assert.NotNull(jobId);
            Assert.Equal("Completed", (await WaitForAnalysisAsync(client, jobId!)).Status);

            var results = await client.GetAsync(
                $"/api/library/duplicates/{jobId}/suggestions?page=1&pageSize=100");
            results.EnsureSuccessStatusCode();
            using var resultDocument = JsonDocument.Parse(
                await results.Content.ReadAsStringAsync());
            var suggestions = resultDocument.RootElement
                .GetProperty("items")
                .EnumerateArray()
                .ToArray();

            Assert.DoesNotContain(suggestions, suggestion =>
                HasPair(suggestion, "20250102_123.jpg", "20250102_456.jpg"));
            Assert.DoesNotContain(suggestions, suggestion =>
                HasPair(suggestion, "20250102_123.jpg", "20250102_789.jpg"));
            Assert.Contains(suggestions, suggestion =>
                suggestion.GetProperty("matchType").GetString() == "Exact" &&
                (HasPair(suggestion, "20250102_123.jpg", "20250103_123.jpg") ||
                 HasPair(suggestion, "20250102_789.jpg", "20250103_123.jpg")));
        }
        finally
        {
            Environment.SetEnvironmentVariable("XDG_DATA_HOME", originalXdgDataHome);
            temporaryRoot.Delete(recursive: true);
        }
    }

    private static bool HasPair(JsonElement suggestion, string first, string second)
    {
        var firstName = suggestion.GetProperty("first").GetProperty("fileName").GetString();
        var secondName = suggestion.GetProperty("second").GetProperty("fileName").GetString();
        return (firstName == first && secondName == second) ||
               (firstName == second && secondName == first);
    }

    private static void CreatePatternImage(string path, int width, int height, bool inverted)
    {
        var header = Encoding.ASCII.GetBytes($"P6\n{width} {height}\n255\n");
        var bytes = new byte[header.Length + width * height * 3];
        header.CopyTo(bytes, 0);

        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                var pixel = header.Length + (y * width + x) * 3;
                var red = x * 255 / width;
                var green = y * 255 / height;
                var blue = (x + y) * 255 / (width + height);
                if (x > width / 3 && x < width * 2 / 3 &&
                    y > height / 4 && y < height * 3 / 4)
                {
                    red = 255 - red;
                    green = 255 - green;
                }

                bytes[pixel] = (byte)(inverted ? 255 - red : red);
                bytes[pixel + 1] = (byte)(inverted ? 255 - green : green);
                bytes[pixel + 2] = (byte)(inverted ? 255 - blue : blue);
            }
        }

        using var image = new MagickImage(bytes);
        image.Quality = 90;
        image.Write(path, MagickFormat.Jpeg);
    }

    private static async Task<byte[]> HashFileAsync(string path)
    {
        await using var stream = File.OpenRead(path);
        return await SHA256.HashDataAsync(stream);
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
            var result = new JobStatus(
                root.GetProperty("status").GetString()!,
                root.GetProperty("failedCount").GetInt32());
            if (result.Status is not ("Queued" or "Running"))
            {
                return result;
            }

            await Task.Delay(50, timeout.Token);
        }

        throw new TimeoutException("The generated-media job did not finish in time.");
    }

    private static async Task<AnalysisStatus> WaitForAnalysisAsync(HttpClient client, string id)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        while (!timeout.IsCancellationRequested)
        {
            var response = await client.GetAsync(
                $"/api/library/duplicates/{id}",
                timeout.Token);
            response.EnsureSuccessStatusCode();
            using var status = JsonDocument.Parse(
                await response.Content.ReadAsStringAsync(timeout.Token));
            var root = status.RootElement;
            var result = new AnalysisStatus(
                root.GetProperty("status").GetString()!,
                root.GetProperty("failedCount").GetInt32(),
                root.GetProperty("maximumVisualDistance").GetInt32(),
                root.GetProperty("errorMessage").ValueKind == JsonValueKind.Null
                    ? null
                    : root.GetProperty("errorMessage").GetString());
            if (result.Status is not ("Queued" or "Running"))
            {
                return result;
            }

            await Task.Delay(50, timeout.Token);
        }

        throw new TimeoutException("The generated-media duplicate analysis did not finish in time.");
    }

    private sealed record JobStatus(string Status, int FailedCount);
    private sealed record AnalysisStatus(
        string Status,
        int FailedCount,
        int MaximumVisualDistance,
        string? ErrorMessage);
}
