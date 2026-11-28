using Microsoft.EntityFrameworkCore;

namespace PhotoManager.Api.Data;

public sealed class PhotoCatalogDbContext : DbContext
{
    public PhotoCatalogDbContext(DbContextOptions<PhotoCatalogDbContext> options)
        : base(options)
    {
    }
}
