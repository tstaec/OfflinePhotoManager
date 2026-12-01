namespace OfflinePhotoManager.Api.Services;

public sealed class PhotoLibrarySelection(PhotoCatalogPaths catalogPaths)
{
    private readonly SemaphoreSlim selectionLock = new(1, 1);

    public async Task<IDisposable> AcquireLockAsync(CancellationToken cancellationToken)
    {
        await selectionLock.WaitAsync(cancellationToken);
        return new SelectionLock(selectionLock);
    }

    public string? GetRoot(IConfiguration configuration)
    {
        if (File.Exists(catalogPaths.SelectedLibrary))
        {
            var savedRoot = File.ReadAllText(catalogPaths.SelectedLibrary);
            if (string.IsNullOrWhiteSpace(savedRoot) ||
                !Path.IsPathFullyQualified(savedRoot))
            {
                throw new InvalidDataException(
                    $"The saved photo library path in {catalogPaths.SelectedLibrary} is invalid.");
            }

            return Path.GetFullPath(savedRoot);
        }

        var configuredRoot = configuration["PhotoLibrary:RootPath"];
        return string.IsNullOrWhiteSpace(configuredRoot) ||
               !Path.IsPathFullyQualified(configuredRoot)
            ? null
            : Path.GetFullPath(configuredRoot);
    }

    public async Task SaveRootAsync(string root, CancellationToken cancellationToken)
    {
        var temporaryPath = $"{catalogPaths.SelectedLibrary}.{Guid.NewGuid():N}.tmp";
        try
        {
            await File.WriteAllTextAsync(
                temporaryPath,
                root,
                cancellationToken);
            if (OperatingSystem.IsLinux())
            {
                File.SetUnixFileMode(
                    temporaryPath,
                    UnixFileMode.UserRead | UnixFileMode.UserWrite);
            }

            File.Move(temporaryPath, catalogPaths.SelectedLibrary, overwrite: true);
        }
        finally
        {
            if (File.Exists(temporaryPath))
            {
                File.Delete(temporaryPath);
            }
        }
    }

    private sealed class SelectionLock(SemaphoreSlim semaphore) : IDisposable
    {
        public void Dispose() => semaphore.Release();
    }
}
