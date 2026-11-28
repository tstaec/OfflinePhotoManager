using Microsoft.EntityFrameworkCore;
using PhotoManager.Api.Data;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddDbContext<PhotoCatalogDbContext>(options =>
    options.UseSqlite(
        builder.Configuration.GetConnectionString("PhotoCatalog") ??
        "Data Source=photo-manager.db"));

var app = builder.Build();

app.MapGet("/api/hello", () => new HelloResponse("Hello, world!"));

app.Run();

record HelloResponse(string Message);
