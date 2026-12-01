namespace OfflinePhotoManager.Api.Services;

public sealed class PhotoCatalogPaths
{
    public PhotoCatalogPaths()
    {
        var configuredDataHome = Environment.GetEnvironmentVariable("XDG_DATA_HOME");
        var dataHome = !string.IsNullOrWhiteSpace(configuredDataHome) &&
                       Path.IsPathFullyQualified(configuredDataHome)
            ? configuredDataHome
            : Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                ".local",
                "share");

        Root = Path.Combine(dataHome, "offline-photo-manager");
        var legacyRoot = Path.Combine(dataHome, "photo-manager");
        // Keep using an existing catalog created before the application was renamed.
        if (!Directory.Exists(Root) && Directory.Exists(legacyRoot))
        {
            Root = legacyRoot;
        }

        Thumbnails = Path.Combine(Root, "thumbnails");
        PeopleModels = Path.Combine(Root, "people-models");
        Database = Path.Combine(Root, "catalog.db");
        SelectedLibrary = Path.Combine(Root, "selected-library.txt");

        CreatePrivateDirectory(Root);
        CreatePrivateDirectory(Thumbnails);
        CreatePrivateDirectory(PeopleModels);
    }

    public string Root { get; }
    public string Thumbnails { get; }
    public string PeopleModels { get; }
    public string Database { get; }
    public string SelectedLibrary { get; }

    private static void CreatePrivateDirectory(string path)
    {
        Directory.CreateDirectory(path);
        if (OperatingSystem.IsLinux())
        {
            File.SetUnixFileMode(
                path,
                UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
    }
}
