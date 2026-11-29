using Microsoft.EntityFrameworkCore;
using PhotoManager.Api.Data;
using PhotoManager.Api.Endpoints;
using PhotoManager.Api.Services;

var builder = WebApplication.CreateBuilder(args);
var catalogPaths = new PhotoCatalogPaths();

builder.Services.AddSingleton(catalogPaths);
builder.Services.AddSingleton<PhotoLibrarySelection>();
builder.Services.AddSingleton<IndexScanQueue>();
builder.Services.AddDbContext<PhotoCatalogDbContext>(options =>
    options.UseSqlite($"Data Source={catalogPaths.Database}"));
builder.Services.AddHostedService<LibraryIndexer>();

var app = builder.Build();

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

    await db.SaveChangesAsync();
    if (OperatingSystem.IsLinux() && File.Exists(catalogPaths.Database))
    {
        File.SetUnixFileMode(
            catalogPaths.Database,
            UnixFileMode.UserRead | UnixFileMode.UserWrite);
    }
}

app.MapLibraryEndpoints();

app.Run();

public partial class Program { }
