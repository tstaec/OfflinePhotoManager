namespace OfflinePhotoManager.Api.Services;

public sealed class PhotoCatalogLock : IDisposable
{
    private readonly FileStream stream;

    public PhotoCatalogLock(PhotoCatalogPaths paths)
    {
        var path = Path.Combine(paths.Root, "catalog.lock");
        try
        {
            stream = new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        }
        catch (IOException exception)
        {
            throw new InvalidOperationException(
                $"Could not lock the photo catalog at '{path}'. Another instance may be running, " +
                "or the lock file may be inaccessible.",
                exception);
        }
    }

    public void Dispose() => stream.Dispose();
}
