using Microsoft.EntityFrameworkCore;
using OfflinePhotoManager.Api.Data;
using OfflinePhotoManager.Api.Endpoints;
using OfflinePhotoManager.Api.Services;

var builder = WebApplication.CreateBuilder(args);
var catalogPaths = new PhotoCatalogPaths();

builder.Services.AddSingleton(catalogPaths);
builder.Services.AddSingleton<PhotoCatalogLock>();
builder.Services.AddSingleton<PhotoLibrarySelection>();
builder.Services.AddSingleton<IndexScanQueue>();
builder.Services.AddSingleton<DuplicateAnalysisQueue>();
builder.Services.AddSingleton<QualityAnalysisQueue>();
builder.Services.AddSingleton<PeopleAnalysisQueue>();
builder.Services.AddSingleton<ReorganizationCopyQueue>();
builder.Services.AddHttpClient("PeopleModels", client =>
    client.Timeout = TimeSpan.FromMinutes(10));
builder.Services.AddSingleton<PeopleModelStore>();
builder.Services.AddDbContext<PhotoCatalogDbContext>(options =>
    options.UseSqlite($"Data Source={catalogPaths.Database}"));
builder.Services.AddHostedService<LibraryIndexer>();
builder.Services.AddHostedService<DuplicateAnalysisWorker>();
builder.Services.AddHostedService<PhotoQualityWorker>();
builder.Services.AddHostedService<PeopleDetectionWorker>();
builder.Services.AddHostedService<ReorganizationCopyWorker>();

var app = builder.Build();

var webRootPath = app.Environment.WebRootPath;
if (!string.IsNullOrWhiteSpace(webRootPath) &&
    File.Exists(Path.Combine(webRootPath, "index.html")))
{
    app.UseDefaultFiles();
    app.UseStaticFiles();
}

_ = app.Services.GetRequiredService<PhotoCatalogLock>();

await using (var scope = app.Services.CreateAsyncScope())
{
    var db = scope.ServiceProvider.GetRequiredService<PhotoCatalogDbContext>();
    await db.Database.MigrateAsync();

    var interruptedJobs = await db.IndexJobs
        .Where(job => job.Status == "Queued" || job.Status == "Running")
        .ToListAsync();
    foreach (var job in interruptedJobs)
    {
        job.Status = "Interrupted";
        job.CompletedUtc = DateTime.UtcNow;
        job.ErrorMessage = "The application stopped before this scan completed. Start a new scan to resume indexing.";
    }

    var interruptedDuplicateJobs = await db.DuplicateAnalysisJobs
        .Where(job => job.Status == "Queued" || job.Status == "Running")
        .ToListAsync();
    foreach (var job in interruptedDuplicateJobs)
    {
        job.Status = "Interrupted";
        job.CompletedUtc = DateTime.UtcNow;
        job.ErrorMessage = "The application stopped before duplicate analysis completed. Start a new analysis to try again.";
    }

    var interruptedQualityJobs = await db.QualityAnalysisJobs
        .Where(job => job.Status == "Queued" || job.Status == "Running")
        .ToListAsync();
    foreach (var job in interruptedQualityJobs)
    {
        job.Status = "Interrupted";
        job.CompletedUtc = DateTime.UtcNow;
        job.ErrorMessage = "The application stopped before photo quality analysis completed. Start a new check to try again.";
    }

    var interruptedPeopleJobs = await db.PeopleAnalysisJobs
        .Where(job => job.Status == "Queued" || job.Status == "Running")
        .ToListAsync();
    foreach (var job in interruptedPeopleJobs)
    {
        job.Status = "Interrupted";
        job.CompletedUtc = DateTime.UtcNow;
        job.ErrorMessage = "The application stopped before face analysis completed. Start a new analysis to try again.";
    }

    var interruptedReorganizationJobs = await db.ReorganizationCopyJobs
        .Where(job =>
            job.Status == "Queued" ||
            job.Status == "Running" ||
            job.Status == "Cancelling")
        .ToListAsync();
    foreach (var job in interruptedReorganizationJobs)
    {
        job.Status = "Interrupted";
        job.CompletedUtc = DateTime.UtcNow;
        job.ErrorMessage = "The application stopped before copying completed. Resume this job to continue.";
    }

    await db.SaveChangesAsync();
    if (OperatingSystem.IsLinux() && File.Exists(catalogPaths.Database))
    {
        File.SetUnixFileMode(
            catalogPaths.Database,
            UnixFileMode.UserRead | UnixFileMode.UserWrite);
    }
}

app.MapLibraryEndpoints();
app.MapDuplicateEndpoints();
app.MapQualityAnalysisEndpoints();
app.MapPeopleEndpoints();
app.MapReorganizationEndpoints();

app.Run();

public partial class Program { }
