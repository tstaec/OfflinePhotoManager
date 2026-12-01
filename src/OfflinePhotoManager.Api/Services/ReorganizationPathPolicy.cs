using System.Text;

namespace OfflinePhotoManager.Api.Services;

public static class ReorganizationPathPolicy
{
    private static readonly string[] ProtectedDirectories = ["/proc", "/sys", "/dev"];

    public static bool TryNormalizeTargetRoot(
        string? requestedPath,
        string libraryRoot,
        PhotoCatalogPaths catalogPaths,
        bool allowExisting,
        out string targetRoot,
        out string? error)
    {
        targetRoot = string.Empty;
        error = null;
        if (string.IsNullOrWhiteSpace(requestedPath) ||
            !Path.IsPathFullyQualified(requestedPath))
        {
            error = "Choose an absolute destination path.";
            return false;
        }

        try
        {
            targetRoot = Path.TrimEndingDirectorySeparator(Path.GetFullPath(requestedPath));
        }
        catch (Exception exception) when (
            exception is ArgumentException or
            NotSupportedException or
            PathTooLongException)
        {
            error = "The destination path is invalid.";
            return false;
        }

        var parent = Directory.GetParent(targetRoot)?.FullName;
        if (parent is null || !Directory.Exists(parent) || HasReparsePointInPath(parent))
        {
            error = "Choose a destination under an existing folder that is not a symbolic link.";
            return false;
        }

        if (IsProtected(targetRoot) ||
            Overlaps(targetRoot, libraryRoot) ||
            Overlaps(targetRoot, catalogPaths.Root))
        {
            error = "The destination must be separate from the library, app data, and protected system folders.";
            return false;
        }

        var targetExists = PathEntryExists(targetRoot);
        if (targetExists && !allowExisting)
        {
            error = "Choose a new destination folder that does not already exist.";
            return false;
        }

        if (targetExists &&
            (!Directory.Exists(targetRoot) || HasReparsePointInPath(targetRoot)))
        {
            error = "An existing destination must be a regular directory, not a file or symbolic link.";
            return false;
        }

        return true;
    }

    public static bool TryNormalizeFolderPath(
        string? requestedPath,
        out string folderPath,
        out string? error)
    {
        folderPath = string.Empty;
        error = null;
        if (string.IsNullOrWhiteSpace(requestedPath) ||
            requestedPath.StartsWith('/') ||
            requestedPath.Contains('\\') ||
            Path.IsPathFullyQualified(requestedPath))
        {
            error = "Choose a valid relative destination folder.";
            return false;
        }

        var segments = requestedPath.Split('/');
        if (segments.Any(segment =>
                segment.Length == 0 ||
                segment is "." or ".." ||
                segment.EndsWith(' ') ||
                segment.EndsWith('.') ||
                segment.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 ||
                segment.Any(char.IsControl)))
        {
            error = "Folder names cannot contain empty, dot, or invalid path segments.";
            return false;
        }

        if (StringComparer.OrdinalIgnoreCase.Equals(segments[0], ".offline-photo-manager-staging"))
        {
            error = "That folder name is reserved for safe copy recovery.";
            return false;
        }

        folderPath = string.Join('/', segments);
        return true;
    }

    private const int MaxNameBytes = 255;
    private const int MaxPathBytes = 4096;

    public static bool TryValidateLength(
        string targetRoot,
        string relativePath,
        int reservedBytes,
        out string? error)
    {
        error = null;
        var segments = relativePath.Split('/', Path.DirectorySeparatorChar);
        for (var index = segments.Length - 1; index >= 0; index--)
        {
            var reserved = index == segments.Length - 1 ? reservedBytes : 0;
            if (Encoding.UTF8.GetByteCount(segments[index]) + reserved > MaxNameBytes)
            {
                error = $"'{segments[index]}' is too long for a file or folder name (maximum {MaxNameBytes} bytes).";
                return false;
            }
        }

        var fullBytes = Encoding.UTF8.GetByteCount(targetRoot) +
            Encoding.UTF8.GetByteCount(relativePath) + 1 + reservedBytes;
        if (fullBytes > MaxPathBytes)
        {
            error = $"The destination path for '{relativePath}' exceeds {MaxPathBytes} bytes.";
            return false;
        }

        return true;
    }

    public static bool TryEnsureFreeSpace(
        string path,
        long requiredBytes,
        out string? error)
    {
        error = null;
        try
        {
            var existing = Path.GetFullPath(path);
            while (!Directory.Exists(existing))
            {
                existing = Directory.GetParent(existing)?.FullName
                    ?? throw new DirectoryNotFoundException();
            }

            var available = new DriveInfo(existing).AvailableFreeSpace;
            var needed = requiredBytes + requiredBytes / 100 + 1_048_576;
            if (available < needed)
            {
                error = $"Not enough free space at the destination: about {FormatBytes(needed)} needed, " +
                        $"{FormatBytes(available)} available.";
                return false;
            }

            return true;
        }
        catch (Exception exception) when (
            exception is IOException or
            UnauthorizedAccessException or
            ArgumentException)
        {
            error = "Could not determine the free space at the destination.";
            return false;
        }
    }

    private static string FormatBytes(long bytes)
    {
        string[] units = ["B", "KB", "MB", "GB", "TB"];
        double value = bytes;
        var unit = 0;
        while (value >= 1024 && unit < units.Length - 1)
        {
            value /= 1024;
            unit++;
        }

        return $"{value:0.#} {units[unit]}";
    }

    public static bool HasReparsePointInPath(string path)
    {
        for (var current = Path.GetFullPath(path);
             current is not null;
             current = Directory.GetParent(current)?.FullName)
        {
            try
            {
                if ((File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0)
                {
                    return true;
                }
            }
            catch (FileNotFoundException)
            {
            }
            catch (DirectoryNotFoundException)
            {
            }
        }

        return false;
    }

    public static bool PathEntryExists(string path)
    {
        try
        {
            _ = File.GetAttributes(path);
            return true;
        }
        catch (FileNotFoundException)
        {
            return false;
        }
        catch (DirectoryNotFoundException)
        {
            return false;
        }
    }

    public static bool IsWithin(string root, string path)
    {
        var relative = Path.GetRelativePath(root, path);
        return relative == "." ||
               (relative != ".." &&
                !relative.StartsWith($"..{Path.DirectorySeparatorChar}", StringComparison.Ordinal));
    }

    private static bool Overlaps(string first, string second) =>
        IsWithin(first, second) || IsWithin(second, first);

    private static bool IsProtected(string path) =>
        ProtectedDirectories.Any(directory => IsWithin(directory, path));
}
