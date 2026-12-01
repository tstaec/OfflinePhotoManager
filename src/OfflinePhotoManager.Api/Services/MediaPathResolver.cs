namespace OfflinePhotoManager.Api.Services;

public static class MediaPathResolver
{
    public static bool TryResolve(string root, string relativePath, out string path)
    {
        path = string.Empty;
        if (Path.IsPathFullyQualified(relativePath))
        {
            return false;
        }

        try
        {
            path = Path.GetFullPath(Path.Combine(root, relativePath));
        }
        catch (Exception exception) when (
            exception is ArgumentException or
            NotSupportedException or
            PathTooLongException)
        {
            return false;
        }

        var relativeToRoot = Path.GetRelativePath(root, path);
        if (relativeToRoot is "." or ".." ||
            relativeToRoot.StartsWith(
                $"..{Path.DirectorySeparatorChar}",
                StringComparison.Ordinal))
        {
            return false;
        }

        try
        {
            if (!File.Exists(path) ||
                (File.GetAttributes(path) &
                 (FileAttributes.ReparsePoint | FileAttributes.Device)) != 0)
            {
                return false;
            }

            var reachedRoot = false;
            for (var directory = Directory.GetParent(path);
                 directory is not null;
                 directory = directory.Parent)
            {
                if ((directory.Attributes & FileAttributes.ReparsePoint) != 0)
                {
                    return false;
                }

                if (Path.GetFullPath(directory.FullName) == root)
                {
                    reachedRoot = true;
                    break;
                }
            }

            return reachedRoot;
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }
        catch (IOException)
        {
            return false;
        }
    }
}
