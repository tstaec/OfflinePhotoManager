using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using System.Xml.Linq;
using ImageMagick;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Configuration;
using OfflinePhotoManager.Api.Data;

namespace OfflinePhotoManager.Api.Tests;

[Collection(EnvironmentVariableTestCollection.Name)]
public sealed class PeopleDetectionTests
{
    [Fact]
    public async Task FaceAnalysisRequiresExplicitConsentAndIndexedImages()
    {
        var temporaryRoot = Directory.CreateTempSubdirectory("offline-photo-manager-people-consent-");
        var libraryRoot = Directory.CreateDirectory(Path.Combine(temporaryRoot.FullName, "library"));
        var originalXdgDataHome = Environment.GetEnvironmentVariable("XDG_DATA_HOME");

        try
        {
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

            var withoutConsent = await client.PostAsJsonAsync(
                "/api/library/people-analysis",
                new { consentGiven = false });
            Assert.Equal(HttpStatusCode.BadRequest, withoutConsent.StatusCode);

            var withoutIndexedPhotos = await client.PostAsJsonAsync(
                "/api/library/people-analysis",
                new { consentGiven = true });
            Assert.Equal(HttpStatusCode.Conflict, withoutIndexedPhotos.StatusCode);
            Assert.Contains(
                "Scan the selected library",
                await withoutIndexedPhotos.Content.ReadAsStringAsync());
        }
        finally
        {
            Environment.SetEnvironmentVariable("XDG_DATA_HOME", originalXdgDataHome);
            temporaryRoot.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task PersonAssignmentsFilterPhotosAndXmpExportPreservesExistingMetadata()
    {
        var temporaryRoot = Directory.CreateTempSubdirectory("offline-photo-manager-people-tags-");
        var libraryRoot = Directory.CreateDirectory(Path.Combine(temporaryRoot.FullName, "library"));
        var dataRoot = Path.Combine(temporaryRoot.FullName, "data");
        var photoPath = Path.Combine(libraryRoot.FullName, "portrait.jpg");
        var sidecarPath = Path.ChangeExtension(photoPath, ".xmp");
        var originalXdgDataHome = Environment.GetEnvironmentVariable("XDG_DATA_HOME");

        try
        {
            using (var image = new MagickImage(MagickColors.Blue, 32, 24))
            {
                image.Write(photoPath, MagickFormat.Jpeg);
            }

            await File.WriteAllTextAsync(
                sidecarPath,
                """
                <x:xmpmeta xmlns:x="adobe:ns:meta/">
                  <rdf:RDF xmlns:rdf="http://www.w3.org/1999/02/22-rdf-syntax-ns#">
                    <rdf:Description rdf:about="" xmlns:dc="http://purl.org/dc/elements/1.1/">
                      <dc:description>Keep this unrelated metadata.</dc:description>
                    </rdf:Description>
                  </rdf:RDF>
                </x:xmpmeta>
                """);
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
            using var page = await GetJsonAsync(
                client,
                "/api/photos?page=1&pageSize=60");
            var photoId = Assert.Single(page.RootElement.GetProperty("items").EnumerateArray())
                .GetProperty("id")
                .GetString();
            Assert.NotNull(photoId);

            var createPerson = await client.PostAsJsonAsync(
                "/api/library/people",
                new { name = "Alice" });
            Assert.Equal(HttpStatusCode.Created, createPerson.StatusCode);
            using var createdPerson = JsonDocument.Parse(
                await createPerson.Content.ReadAsStringAsync());
            var personId = createdPerson.RootElement.GetProperty("id").GetGuid();

            await using (var scope = factory.Services.CreateAsyncScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<PhotoCatalogDbContext>();
                var photo = await db.MediaItems.SingleAsync(item => item.Id == Guid.Parse(photoId));
                var job = new PeopleAnalysisJob
                {
                    Id = Guid.NewGuid(),
                    LibraryRoot = libraryRoot.FullName,
                    Status = "Completed",
                    ConsentGrantedUtc = DateTime.UtcNow,
                    CreatedUtc = DateTime.UtcNow,
                    CompletedUtc = DateTime.UtcNow,
                    DiscoveredCount = 1,
                    ProcessedCount = 1,
                    FoundCount = 1
                };
                db.PeopleAnalysisJobs.Add(job);
                var embeddingValues = new[] { 1f, 0f, 0f, 0f };
                var embedding = new byte[embeddingValues.Length * sizeof(float)];
                Buffer.BlockCopy(embeddingValues, 0, embedding, 0, embedding.Length);
                db.DetectedFaces.Add(new DetectedFace
                {
                    Id = Guid.NewGuid(),
                    AnalysisJobId = job.Id,
                    LibraryRoot = libraryRoot.FullName,
                    MediaItemId = photo.Id,
                    X = 0.2f,
                    Y = 0.1f,
                    Width = 0.3f,
                    Height = 0.4f,
                    Embedding = embedding,
                    CreatedUtc = DateTime.UtcNow
                });
                await db.SaveChangesAsync();
            }

            using var detectedFaces = await GetJsonAsync(
                client,
                "/api/library/people/faces?page=1&pageSize=30");
            var faceId = Assert.Single(
                detectedFaces.RootElement.GetProperty("items").EnumerateArray())
                .GetProperty("id")
                .GetGuid();

            var assign = await client.PostAsJsonAsync(
                $"/api/library/people/faces/{faceId}/assign",
                new { personId });
            Assert.Equal(HttpStatusCode.NoContent, assign.StatusCode);

            using var people = await GetJsonAsync(client, "/api/library/people");
            Assert.Equal(1, Assert.Single(people.RootElement.EnumerateArray())
                .GetProperty("photoCount")
                .GetInt32());
            using var filteredPhotos = await GetJsonAsync(
                client,
                $"/api/photos?page=1&pageSize=60&personId={personId}");
            Assert.Equal(1, filteredPhotos.RootElement.GetProperty("totalCount").GetInt32());

            var export = await client.PostAsJsonAsync(
                $"/api/photos/{photoId}/people/export-xmp",
                new { confirmed = true });
            Assert.Equal(HttpStatusCode.OK, export.StatusCode);
            using var exportResult = JsonDocument.Parse(await export.Content.ReadAsStringAsync());
            Assert.Equal(
                "portrait.xmp",
                exportResult.RootElement.GetProperty("relativeSidecarPath").GetString());
            var updatedSidecar = await File.ReadAllTextAsync(sidecarPath);
            var xmp = XDocument.Parse(updatedSidecar);
            XNamespace rdf = "http://www.w3.org/1999/02/22-rdf-syntax-ns#";
            XNamespace dc = "http://purl.org/dc/elements/1.1/";
            XNamespace iptc = "http://iptc.org/std/Iptc4xmpExt/2008-02-29/";
            Assert.Equal(
                "Keep this unrelated metadata.",
                xmp.Descendants(dc + "description").Single().Value);
            Assert.Equal(
                "Alice",
                xmp.Descendants(iptc + "PersonInImage")
                    .Single()
                    .Element(rdf + "Bag")!
                    .Element(rdf + "li")!
                    .Value);

            var clear = new HttpRequestMessage(HttpMethod.Delete, "/api/library/people-data")
            {
                Content = JsonContent.Create(new { confirmed = true })
            };
            var clearResponse = await client.SendAsync(clear);
            Assert.Equal(HttpStatusCode.NoContent, clearResponse.StatusCode);
            using var emptyPeople = await GetJsonAsync(client, "/api/library/people");
            Assert.Empty(emptyPeople.RootElement.EnumerateArray());
            using var emptyFaces = await GetJsonAsync(
                client,
                "/api/library/people/faces?page=1&pageSize=30");
            Assert.Equal(0, emptyFaces.RootElement.GetProperty("totalCount").GetInt32());
            Assert.Equal(updatedSidecar, await File.ReadAllTextAsync(sidecarPath));
            Assert.Equal(originalHash, await HashFileAsync(photoPath));
        }
        finally
        {
            Environment.SetEnvironmentVariable("XDG_DATA_HOME", originalXdgDataHome);
            temporaryRoot.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task SimilarFaceSuggestionsExcludePhotosAlreadyAssignedToSelectedPerson()
    {
        var temporaryRoot = Directory.CreateTempSubdirectory("offline-photo-manager-similar-faces-");
        var libraryRoot = Directory.CreateDirectory(Path.Combine(temporaryRoot.FullName, "library"));
        var originalXdgDataHome = Environment.GetEnvironmentVariable("XDG_DATA_HOME");
        var photoNames = new[] { "seed.jpg", "assigned.jpg", "unassigned.jpg" };

        try
        {
            foreach (var photoName in photoNames)
            {
                using var image = new MagickImage(MagickColors.Blue, 32, 24);
                image.Write(Path.Combine(libraryRoot.FullName, photoName), MagickFormat.Jpeg);
            }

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
            using var page = await GetJsonAsync(client, "/api/photos?page=1&pageSize=60");
            var photoIds = page.RootElement.GetProperty("items")
                .EnumerateArray()
                .ToDictionary(
                    item => item.GetProperty("fileName").GetString()!,
                    item => item.GetProperty("id").GetGuid());

            var createPerson = await client.PostAsJsonAsync(
                "/api/library/people",
                new { name = "Alice" });
            Assert.Equal(HttpStatusCode.Created, createPerson.StatusCode);
            using var createdPerson = JsonDocument.Parse(
                await createPerson.Content.ReadAsStringAsync());
            var personId = createdPerson.RootElement.GetProperty("id").GetGuid();

            var analysisJobId = Guid.NewGuid();
            var faceIds = photoNames.ToDictionary(_ => _, _ => Guid.NewGuid());
            var embeddingValues = new[] { 1f, 0f, 0f, 0f };
            var embedding = new byte[embeddingValues.Length * sizeof(float)];
            Buffer.BlockCopy(embeddingValues, 0, embedding, 0, embedding.Length);
            await using (var scope = factory.Services.CreateAsyncScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<PhotoCatalogDbContext>();
                db.PeopleAnalysisJobs.Add(new PeopleAnalysisJob
                {
                    Id = analysisJobId,
                    LibraryRoot = libraryRoot.FullName,
                    Status = "Completed",
                    ConsentGrantedUtc = DateTime.UtcNow,
                    CreatedUtc = DateTime.UtcNow,
                    CompletedUtc = DateTime.UtcNow,
                    DiscoveredCount = photoNames.Length,
                    ProcessedCount = photoNames.Length,
                    FoundCount = photoNames.Length
                });
                foreach (var photoName in photoNames)
                {
                    db.DetectedFaces.Add(new DetectedFace
                    {
                        Id = faceIds[photoName],
                        AnalysisJobId = analysisJobId,
                        LibraryRoot = libraryRoot.FullName,
                        MediaItemId = photoIds[photoName],
                        X = 0.2f,
                        Y = 0.1f,
                        Width = 0.3f,
                        Height = 0.4f,
                        Embedding = embedding,
                        CreatedUtc = DateTime.UtcNow
                    });
                }

                await db.SaveChangesAsync();
            }

            var assign = await client.PostAsJsonAsync(
                $"/api/library/people/faces/{faceIds["assigned.jpg"]}/assign",
                new { personId });
            Assert.Equal(HttpStatusCode.NoContent, assign.StatusCode);

            var similarUrl =
                $"/api/library/people/faces/{faceIds["seed.jpg"]}/similar";
            var assignedFilteredResponse = await client.PostAsJsonAsync(
                similarUrl,
                new { personId });
            Assert.Equal(HttpStatusCode.OK, assignedFilteredResponse.StatusCode);
            using var assignedFiltered = JsonDocument.Parse(
                await assignedFilteredResponse.Content.ReadAsStringAsync());
            var assignedFilteredNames = assignedFiltered.RootElement
                .GetProperty("items")
                .EnumerateArray()
                .Select(item => item.GetProperty("photo").GetProperty("fileName").GetString())
                .ToArray();
            Assert.Equal(new[] { "unassigned.jpg" }, assignedFilteredNames);

            var unfilteredResponse = await client.PostAsJsonAsync(
                similarUrl,
                new { personId = (Guid?)null });
            Assert.Equal(HttpStatusCode.OK, unfilteredResponse.StatusCode);
            using var unfiltered = JsonDocument.Parse(
                await unfilteredResponse.Content.ReadAsStringAsync());
            Assert.Equal(
                2,
                unfiltered.RootElement.GetProperty("items").GetArrayLength());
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
            using var status = await GetJsonAsync(
                client,
                $"/api/library/scans/{id}",
                timeout.Token);
            var result = new JobStatus(status.RootElement.GetProperty("status").GetString()!);
            if (result.Status is not ("Queued" or "Running"))
            {
                return result;
            }

            await Task.Delay(50, timeout.Token);
        }

        throw new TimeoutException("The generated-media scan did not finish in time.");
    }

    private static async Task<JsonDocument> GetJsonAsync(
        HttpClient client,
        string path,
        CancellationToken cancellationToken = default)
    {
        var response = await client.GetAsync(path, cancellationToken);
        response.EnsureSuccessStatusCode();
        return JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken));
    }

    private static async Task<byte[]> HashFileAsync(string path)
    {
        await using var stream = File.OpenRead(path);
        return await SHA256.HashDataAsync(stream);
    }

    private sealed record JobStatus(string Status);
}
