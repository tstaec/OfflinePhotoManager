using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using OfflinePhotoManager.Api.Data;
using OfflinePhotoManager.Api.Services;
using System.Xml;

namespace OfflinePhotoManager.Api.Endpoints;

public static class PeopleEndpoints
{
    public static void MapPeopleEndpoints(this WebApplication app)
    {
        app.MapPost("/api/library/people-analysis", async (
            [FromBody] PeopleAnalysisRequest request,
            PhotoCatalogDbContext db,
            IConfiguration configuration,
            PhotoCatalogPaths catalogPaths,
            PhotoLibrarySelection librarySelection,
            PeopleAnalysisQueue queue,
            CancellationToken cancellationToken) =>
        {
            if (!request.ConsentGiven)
            {
                return Results.BadRequest(new ErrorResponse(
                    "Explicit consent is required before local face analysis can start."));
            }

            using var selectionLock = await librarySelection.AcquireLockAsync(cancellationToken);
            var root = librarySelection.GetRoot(configuration);
            if (root is null || !LibraryEndpoints.IsSafeRoot(root, catalogPaths))
            {
                return Results.Conflict(new ErrorResponse(
                    "Choose an existing photo library folder before finding people."));
            }

            if (await HasActiveJobAsync(db, cancellationToken))
            {
                return Results.Conflict(new ErrorResponse(
                    "A library scan, analysis, or reorganization copy is already running."));
            }

            var hasIndexedImages = await db.MediaItems.AnyAsync(
                item =>
                    item.LibraryRoot == root &&
                    item.MediaType == "image" &&
                    item.MarkedForDeletionUtc == null,
                cancellationToken);
            if (!hasIndexedImages)
            {
                return Results.Conflict(new ErrorResponse(
                    "Scan the selected library before finding people."));
            }

            var job = new PeopleAnalysisJob
            {
                Id = Guid.NewGuid(),
                LibraryRoot = root,
                Status = "Queued",
                ConsentGrantedUtc = DateTime.UtcNow,
                CreatedUtc = DateTime.UtcNow
            };
            db.PeopleAnalysisJobs.Add(job);
            await db.SaveChangesAsync(cancellationToken);
            await queue.QueueAsync(job.Id, cancellationToken);

            return Results.Accepted(
                $"/api/library/people-analysis/{job.Id}",
                ToResponse(job));
        });

        app.MapGet("/api/library/people-analysis/{id:guid}", async (
            Guid id,
            PhotoCatalogDbContext db,
            IConfiguration configuration,
            PhotoLibrarySelection librarySelection,
            CancellationToken cancellationToken) =>
        {
            var root = librarySelection.GetRoot(configuration);
            var job = await db.PeopleAnalysisJobs.AsNoTracking()
                .SingleOrDefaultAsync(
                    item => item.Id == id && root != null && item.LibraryRoot == root,
                    cancellationToken);
            return job is null
                ? Results.NotFound()
                : Results.Ok(ToResponse(job));
        });

        app.MapPost("/api/library/people-analysis/{id:guid}/cancel", async (
            Guid id,
            PhotoCatalogDbContext db,
            IConfiguration configuration,
            PhotoLibrarySelection librarySelection,
            PeopleAnalysisQueue queue,
            CancellationToken cancellationToken) =>
        {
            var root = librarySelection.GetRoot(configuration);
            var job = await db.PeopleAnalysisJobs.SingleOrDefaultAsync(
                item => item.Id == id && root != null && item.LibraryRoot == root,
                cancellationToken);
            if (job is null)
            {
                return Results.NotFound();
            }

            if (job.Status is not ("Queued" or "Running"))
            {
                return Results.Conflict(new ErrorResponse(
                    "This people analysis is no longer active."));
            }

            queue.Cancel(id);
            return Results.Accepted(
                $"/api/library/people-analysis/{id}",
                ToResponse(job));
        });

        app.MapGet("/api/library/people-analysis/{id:guid}/faces", async (
            Guid id,
            int? page,
            int? pageSize,
            PhotoCatalogDbContext db,
            IConfiguration configuration,
            PhotoLibrarySelection librarySelection,
            CancellationToken cancellationToken) =>
        {
            var paging = ValidatePaging(page, pageSize);
            if (paging.Error is not null)
            {
                return Results.BadRequest(new ErrorResponse(paging.Error));
            }

            var root = librarySelection.GetRoot(configuration);
            var job = await db.PeopleAnalysisJobs.AsNoTracking()
                .SingleOrDefaultAsync(
                    item => item.Id == id && root != null && item.LibraryRoot == root,
                    cancellationToken);
            if (job is null)
            {
                return Results.NotFound();
            }

            if (job.Status != "Completed")
            {
                return Results.Conflict(new ErrorResponse(
                    "Detected faces are available after the analysis completes."));
            }

            var query = from face in db.DetectedFaces.AsNoTracking()
                        join photo in db.MediaItems.AsNoTracking()
                            on new { face.MediaItemId, face.LibraryRoot }
                            equals new { MediaItemId = photo.Id, photo.LibraryRoot }
                        where face.AnalysisJobId == id &&
                              face.LibraryRoot == root &&
                              photo.MarkedForDeletionUtc == null
                        orderby face.MediaItemId, face.Id
                        select new
                        {
                            face.Id,
                            face.MediaItemId,
                            face.X,
                            face.Y,
                            face.Width,
                            face.Height,
                            Photo = photo
                        };

            var totalCount = await query.CountAsync(cancellationToken);
            var rows = await query
                .Skip((paging.Page - 1) * paging.PageSize)
                .Take(paging.PageSize)
                .ToListAsync(cancellationToken);
            var items = rows
                .Select(item => ToFaceResponse(
                    item.Id,
                    item.X,
                    item.Y,
                    item.Width,
                    item.Height,
                    item.Photo))
                .ToArray();

            return Results.Ok(new FacePageResponse(
                items,
                paging.Page,
                paging.PageSize,
                totalCount));
        });

        app.MapGet("/api/library/people/faces", async (
            int? page,
            int? pageSize,
            PhotoCatalogDbContext db,
            IConfiguration configuration,
            PhotoLibrarySelection librarySelection,
            CancellationToken cancellationToken) =>
        {
            var paging = ValidatePaging(page, pageSize);
            if (paging.Error is not null)
            {
                return Results.BadRequest(new ErrorResponse(paging.Error));
            }

            var root = librarySelection.GetRoot(configuration);
            var job = await GetLatestCompletedJobAsync(db, root, cancellationToken);
            if (root is null || job is null)
            {
                return Results.Ok(new FacePageResponse(
                    Array.Empty<FaceResponse>(),
                    paging.Page,
                    paging.PageSize,
                    0));
            }

            var query = from face in db.DetectedFaces.AsNoTracking()
                        join photo in db.MediaItems.AsNoTracking()
                            on new { face.MediaItemId, face.LibraryRoot }
                            equals new { MediaItemId = photo.Id, photo.LibraryRoot }
                        where face.AnalysisJobId == job.Id &&
                              face.LibraryRoot == root &&
                              photo.MarkedForDeletionUtc == null
                        orderby face.MediaItemId, face.Id
                        select new
                        {
                            face.Id,
                            face.X,
                            face.Y,
                            face.Width,
                            face.Height,
                            Photo = photo
                        };

            var totalCount = await query.CountAsync(cancellationToken);
            var rows = await query
                .Skip((paging.Page - 1) * paging.PageSize)
                .Take(paging.PageSize)
                .ToListAsync(cancellationToken);
            var items = rows
                .Select(item => ToFaceResponse(
                    item.Id,
                    item.X,
                    item.Y,
                    item.Width,
                    item.Height,
                    item.Photo))
                .ToArray();
            return Results.Ok(new FacePageResponse(
                items,
                paging.Page,
                paging.PageSize,
                totalCount));
        });

        app.MapGet("/api/library/people", async (
            PhotoCatalogDbContext db,
            IConfiguration configuration,
            PhotoLibrarySelection librarySelection,
            CancellationToken cancellationToken) =>
        {
            var root = librarySelection.GetRoot(configuration);
            if (root is null)
            {
                return Results.Ok(Array.Empty<PersonResponse>());
            }

            var people = await db.People.AsNoTracking()
                .Where(person => person.LibraryRoot == root)
                .OrderBy(person => person.Name)
                .Select(person => new PersonResponse(
                    person.Id,
                    person.Name,
                    db.PhotoPeople.Count(photoPerson =>
                        photoPerson.PersonId == person.Id &&
                        db.MediaItems.Any(photo =>
                            photo.Id == photoPerson.MediaItemId &&
                            photo.LibraryRoot == root &&
                            photo.MarkedForDeletionUtc == null))))
                .ToListAsync(cancellationToken);

            return Results.Ok(people);
        });

        app.MapPost("/api/library/people", async (
            [FromBody] CreatePersonRequest request,
            PhotoCatalogDbContext db,
            IConfiguration configuration,
            PhotoLibrarySelection librarySelection,
            CancellationToken cancellationToken) =>
        {
            var root = librarySelection.GetRoot(configuration);
            var name = request.Name?.Trim();
            if (root is null)
            {
                return Results.Conflict(new ErrorResponse(
                    "Choose a photo library before creating a person."));
            }

            if (string.IsNullOrWhiteSpace(name) ||
                name.Length > 100 ||
                name.Any(char.IsControl))
            {
                return Results.BadRequest(new ErrorResponse(
                    "Person names must be between 1 and 100 characters and contain no control characters."));
            }

            var nameKey = name.ToUpperInvariant();
            if (await db.People.AnyAsync(
                    person => person.LibraryRoot == root && person.NameKey == nameKey,
                    cancellationToken))
            {
                return Results.Conflict(new ErrorResponse(
                    "A person with this name already exists in the selected library."));
            }

            var person = new Person
            {
                Id = Guid.NewGuid(),
                LibraryRoot = root,
                Name = name,
                NameKey = nameKey,
                CreatedUtc = DateTime.UtcNow
            };
            db.People.Add(person);
            await db.SaveChangesAsync(cancellationToken);
            return Results.Created(
                $"/api/library/people/{person.Id}",
                new PersonResponse(person.Id, person.Name, 0));
        });

        app.MapPost("/api/library/people/faces/{faceId:guid}/similar", async (
            Guid faceId,
            [FromBody] SimilarFacesRequest request,
            PhotoCatalogDbContext db,
            IConfiguration configuration,
            PhotoLibrarySelection librarySelection,
            CancellationToken cancellationToken) =>
        {
            var root = librarySelection.GetRoot(configuration);
            var latestJob = await GetLatestCompletedJobAsync(db, root, cancellationToken);
            if (root is null || latestJob is null)
            {
                return Results.Conflict(new ErrorResponse(
                    "Complete people analysis before requesting face suggestions."));
            }

            if (request.PersonId is Guid personId &&
                !await db.People.AnyAsync(
                    person => person.Id == personId && person.LibraryRoot == root,
                    cancellationToken))
            {
                return Results.BadRequest(new ErrorResponse(
                    "Choose a person from the selected library before requesting face suggestions."));
            }

            var seed = await db.DetectedFaces.AsNoTracking()
                .SingleOrDefaultAsync(
                    face => face.Id == faceId &&
                            face.LibraryRoot == root &&
                            face.AnalysisJobId == latestJob.Id,
                    cancellationToken);
            if (seed is null)
            {
                return Results.NotFound();
            }

            var candidates = new PriorityQueue<SimilarFace, float>();
            var candidateFaces = db.DetectedFaces.AsNoTracking()
                .Where(face =>
                    face.AnalysisJobId == latestJob.Id &&
                    face.LibraryRoot == root &&
                    face.Id != seed.Id &&
                    face.MediaItemId != seed.MediaItemId &&
                    db.MediaItems.Any(photo =>
                        photo.Id == face.MediaItemId &&
                        photo.LibraryRoot == root &&
                        photo.MarkedForDeletionUtc == null));
            if (request.PersonId is Guid selectedPersonId)
            {
                candidateFaces = candidateFaces.Where(face =>
                    !db.PhotoPeople.Any(assignment =>
                        assignment.MediaItemId == face.MediaItemId &&
                        assignment.PersonId == selectedPersonId));
            }

            var offset = 0;
            while (true)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var batch = await candidateFaces
                    .OrderBy(face => face.Id)
                    .Skip(offset)
                    .Take(500)
                    .Select(face => new SimilarFaceData(
                        face.Id,
                        face.MediaItemId,
                        face.Embedding))
                    .ToListAsync(cancellationToken);
                if (batch.Count == 0)
                {
                    break;
                }

                foreach (var candidate in batch)
                {
                    var similarity = PhotoFaceRecognizer.CalculateCosineSimilarity(
                        seed.Embedding,
                        candidate.Embedding);
                    if (similarity >= PhotoFaceRecognizer.MinimumSuggestedSimilarity)
                    {
                        candidates.Enqueue(
                            new SimilarFace(candidate.FaceId, candidate.MediaItemId, similarity),
                            similarity);
                        if (candidates.Count > 100)
                        {
                            candidates.Dequeue();
                        }
                    }
                }

                offset += batch.Count;
            }

            var matches = candidates.UnorderedItems
                .Select(item => item.Element)
                .OrderByDescending(item => item.Similarity)
                .ToArray();
            var faceIds = matches.Select(item => item.FaceId).ToArray();
            var photoRows = await (
                from face in db.DetectedFaces.AsNoTracking()
                join photo in db.MediaItems.AsNoTracking()
                    on new { face.MediaItemId, face.LibraryRoot }
                    equals new { MediaItemId = photo.Id, photo.LibraryRoot }
                where faceIds.Contains(face.Id) &&
                      face.AnalysisJobId == latestJob.Id &&
                      photo.MarkedForDeletionUtc == null
                select new
                {
                    face.Id,
                    face.X,
                    face.Y,
                    face.Width,
                    face.Height,
                    Photo = photo
                })
                .ToListAsync(cancellationToken);
            var scoreByFaceId = matches.ToDictionary(
                item => item.FaceId,
                item => item.Similarity);
            var responses = photoRows
                .Select(item => ToFaceResponse(
                    item.Id,
                    item.X,
                    item.Y,
                    item.Width,
                    item.Height,
                    item.Photo,
                    scoreByFaceId[item.Id]))
                .OrderByDescending(item => item.Similarity)
                .ToArray();

            return Results.Ok(new SimilarFacesResponse(
                PhotoFaceRecognizer.MinimumSuggestedSimilarity,
                responses));
        });

        app.MapPost("/api/library/people/faces/{faceId:guid}/assign", async (
            Guid faceId,
            [FromBody] AssignFaceRequest request,
            PhotoCatalogDbContext db,
            IConfiguration configuration,
            PhotoLibrarySelection librarySelection,
            CancellationToken cancellationToken) =>
        {
            var root = librarySelection.GetRoot(configuration);
            var latestJob = await GetLatestCompletedJobAsync(db, root, cancellationToken);
            if (root is null || latestJob is null)
            {
                return Results.Conflict(new ErrorResponse(
                    "Complete people analysis before assigning a person."));
            }

            var face = await db.DetectedFaces.AsNoTracking()
                .SingleOrDefaultAsync(
                    item => item.Id == faceId &&
                            item.LibraryRoot == root &&
                            item.AnalysisJobId == latestJob.Id &&
                            db.MediaItems.Any(photo =>
                                photo.Id == item.MediaItemId &&
                                photo.LibraryRoot == root &&
                                photo.MarkedForDeletionUtc == null),
                    cancellationToken);
            if (face is null)
            {
                return Results.NotFound();
            }

            var personExists = await db.People.AnyAsync(
                person => person.Id == request.PersonId && person.LibraryRoot == root,
                cancellationToken);
            if (!personExists)
            {
                return Results.BadRequest(new ErrorResponse(
                    "Choose a person from the selected library."));
            }

            var assignmentExists = await db.PhotoPeople.AnyAsync(
                item => item.MediaItemId == face.MediaItemId &&
                        item.PersonId == request.PersonId,
                cancellationToken);
            if (!assignmentExists)
            {
                db.PhotoPeople.Add(new PhotoPerson
                {
                    MediaItemId = face.MediaItemId,
                    PersonId = request.PersonId,
                    CreatedUtc = DateTime.UtcNow
                });
                await db.SaveChangesAsync(cancellationToken);
            }

            return Results.NoContent();
        });

        app.MapDelete("/api/library/people/{personId:guid}", async (
            Guid personId,
            PhotoCatalogDbContext db,
            IConfiguration configuration,
            PhotoLibrarySelection librarySelection,
            CancellationToken cancellationToken) =>
        {
            var root = librarySelection.GetRoot(configuration);
            var person = await db.People.SingleOrDefaultAsync(
                item => item.Id == personId && root != null && item.LibraryRoot == root,
                cancellationToken);
            if (person is null)
            {
                return Results.NotFound();
            }

            db.People.Remove(person);
            await db.SaveChangesAsync(cancellationToken);
            return Results.NoContent();
        });

        app.MapPost("/api/photos/{id:guid}/people/export-xmp", async (
            Guid id,
            [FromBody] XmpExportRequest request,
            PhotoCatalogDbContext db,
            IConfiguration configuration,
            PhotoCatalogPaths catalogPaths,
            PhotoLibrarySelection librarySelection,
            ILogger<PeopleEndpointsMarker> logger,
            CancellationToken cancellationToken) =>
        {
            if (!request.Confirmed)
            {
                return Results.BadRequest(new ErrorResponse(
                    "Confirm before writing person names to an XMP sidecar."));
            }

            var root = librarySelection.GetRoot(configuration);
            if (root is null || !LibraryEndpoints.IsSafeRoot(root, catalogPaths))
            {
                return Results.NotFound();
            }

            var photo = await db.MediaItems.AsNoTracking()
                .SingleOrDefaultAsync(
                    item => item.Id == id &&
                            item.LibraryRoot == root &&
                            item.MediaType == "image" &&
                            item.MarkedForDeletionUtc == null,
                    cancellationToken);
            if (photo is null ||
                !MediaPathResolver.TryResolve(root, photo.RelativePath, out var path))
            {
                return Results.NotFound();
            }

            var names = await (
                from assignment in db.PhotoPeople.AsNoTracking()
                join person in db.People.AsNoTracking()
                    on assignment.PersonId equals person.Id
                where assignment.MediaItemId == photo.Id && person.LibraryRoot == root
                orderby person.Name
                select person.Name)
                .ToListAsync(cancellationToken);
            if (names.Count == 0)
            {
                return Results.Conflict(new ErrorResponse(
                    "Assign at least one person to this photo before exporting its XMP sidecar."));
            }

            try
            {
                var sidecarPath = XmpSidecarWriter.WritePersonNames(path, names);
                return Results.Ok(new XmpExportResponse(
                    Path.GetRelativePath(root, sidecarPath),
                    names));
            }
            catch (Exception exception) when (
                exception is IOException or
                UnauthorizedAccessException or
                InvalidDataException or
                XmlException)
            {
                logger.LogError(exception, "Could not write an XMP sidecar for photo {PhotoId}.", id);
                return Results.Problem(
                    exception.Message,
                    statusCode: StatusCodes.Status500InternalServerError);
            }
        });

        app.MapDelete("/api/library/people-data", async (
            [FromBody] ClearPeopleDataRequest request,
            PhotoCatalogDbContext db,
            IConfiguration configuration,
            PhotoLibrarySelection librarySelection,
            CancellationToken cancellationToken) =>
        {
            if (!request.Confirmed)
            {
                return Results.BadRequest(new ErrorResponse(
                    "Confirm before removing face data and person tags."));
            }

            var root = librarySelection.GetRoot(configuration);
            if (root is null)
            {
                return Results.NoContent();
            }

            if (await db.PeopleAnalysisJobs.AnyAsync(
                    job => job.LibraryRoot == root &&
                           (job.Status == "Queued" || job.Status == "Running"),
                    cancellationToken))
            {
                return Results.Conflict(new ErrorResponse(
                    "Cancel the active people analysis before removing face data."));
            }

            await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
            var personIds = db.People
                .Where(person => person.LibraryRoot == root)
                .Select(person => person.Id);
            await db.PhotoPeople
                .Where(photoPerson => personIds.Contains(photoPerson.PersonId))
                .ExecuteDeleteAsync(cancellationToken);
            await db.DetectedFaces
                .Where(face => face.LibraryRoot == root)
                .ExecuteDeleteAsync(cancellationToken);
            await db.People
                .Where(person => person.LibraryRoot == root)
                .ExecuteDeleteAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return Results.NoContent();
        });
    }

    private static async Task<bool> HasActiveJobAsync(
        PhotoCatalogDbContext db,
        CancellationToken cancellationToken) =>
        await db.IndexJobs.AnyAsync(
            job => job.Status == "Queued" || job.Status == "Running",
            cancellationToken) ||
        await db.DuplicateAnalysisJobs.AnyAsync(
            job => job.Status == "Queued" || job.Status == "Running",
            cancellationToken) ||
        await db.QualityAnalysisJobs.AnyAsync(
            job => job.Status == "Queued" || job.Status == "Running",
            cancellationToken) ||
        await db.PeopleAnalysisJobs.AnyAsync(
            job => job.Status == "Queued" || job.Status == "Running",
            cancellationToken) ||
        await db.ReorganizationCopyJobs.AnyAsync(
            job => job.Status == "Queued" ||
                   job.Status == "Running" ||
                   job.Status == "Cancelling",
            cancellationToken);

    private static Task<PeopleAnalysisJob?> GetLatestCompletedJobAsync(
        PhotoCatalogDbContext db,
        string? root,
        CancellationToken cancellationToken) =>
        db.PeopleAnalysisJobs.AsNoTracking()
            .Where(job =>
                root != null &&
                job.LibraryRoot == root &&
                job.Status == "Completed")
            .OrderByDescending(job => job.CreatedUtc)
            .FirstOrDefaultAsync(cancellationToken);

    private static (int Page, int PageSize, string? Error) ValidatePaging(
        int? page,
        int? pageSize)
    {
        var pageNumber = page ?? 1;
        var size = pageSize ?? 30;
        if (pageNumber < 1 || size is < 1 or > 100)
        {
            return (pageNumber, size, "Page must be positive and pageSize must be between 1 and 100.");
        }

        if (pageNumber - 1 > int.MaxValue / size)
        {
            return (pageNumber, size, "The requested page is too large.");
        }

        return (pageNumber, size, null);
    }

    private static FaceResponse ToFaceResponse(
        Guid faceId,
        float x,
        float y,
        float width,
        float height,
        MediaItem photo,
        float? similarity = null) =>
        new(
            faceId,
            x,
            y,
            width,
            height,
            similarity,
            new FacePhotoResponse(
                photo.Id,
                photo.FileName,
                photo.RelativePath,
                photo.FileSize,
                photo.Width,
                photo.Height,
                $"/api/photos/{photo.Id}/thumbnail",
                $"/api/photos/{photo.Id}/original"));

    private static PeopleAnalysisJobResponse ToResponse(PeopleAnalysisJob job) =>
        new(
            job.Id,
            job.Status,
            job.CreatedUtc,
            job.StartedUtc,
            job.CompletedUtc,
            job.DiscoveredCount,
            job.ProcessedCount,
            job.FoundCount,
            job.FailedCount,
            job.ErrorMessage);

    private sealed record ErrorResponse(string Message);
    private sealed record PeopleAnalysisRequest(bool ConsentGiven);
    private sealed record CreatePersonRequest(string? Name);
    private sealed record AssignFaceRequest(Guid PersonId);
    private sealed record SimilarFacesRequest(Guid? PersonId);
    private sealed record ClearPeopleDataRequest(bool Confirmed);
    private sealed record XmpExportRequest(bool Confirmed);
    private sealed record SimilarFaceData(Guid FaceId, Guid MediaItemId, byte[] Embedding);
    private sealed record SimilarFace(Guid FaceId, Guid MediaItemId, float Similarity);
    private sealed record PeopleAnalysisJobResponse(
        Guid Id,
        string Status,
        DateTime CreatedUtc,
        DateTime? StartedUtc,
        DateTime? CompletedUtc,
        int DiscoveredCount,
        int ProcessedCount,
        int FoundCount,
        int FailedCount,
        string? ErrorMessage);
    private sealed record FacePageResponse(
        IReadOnlyList<FaceResponse> Items,
        int Page,
        int PageSize,
        int TotalCount);
    private sealed record FaceResponse(
        Guid Id,
        float X,
        float Y,
        float Width,
        float Height,
        float? Similarity,
        FacePhotoResponse Photo);
    private sealed record FacePhotoResponse(
        Guid Id,
        string FileName,
        string RelativePath,
        long FileSize,
        int? Width,
        int? Height,
        string ThumbnailUrl,
        string OriginalUrl);
    private sealed record SimilarFacesResponse(
        float MinimumSimilarity,
        IReadOnlyList<FaceResponse> Items);
    private sealed record XmpExportResponse(
        string RelativeSidecarPath,
        IReadOnlyList<string> PersonNames);
    private sealed record PersonResponse(Guid Id, string Name, int PhotoCount);

    private sealed class PeopleEndpointsMarker { }
}
