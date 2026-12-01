using System.Security.Cryptography;

namespace OfflinePhotoManager.Api.Services;

public sealed class PeopleModelStore(
    PhotoCatalogPaths catalogPaths,
    IHttpClientFactory httpClientFactory)
{
    private static readonly ModelAsset[] Assets =
    [
        new(
            "face_detection_yunet_2023mar.onnx",
            "https://github.com/opencv/opencv_zoo/raw/refs/heads/main/models/face_detection_yunet/face_detection_yunet_2023mar.onnx",
            232_589,
            "8f2383e4dd3cfbb4553ea8718107fc0423210dc964f9f4280604804ed2552fa4"),
        new(
            "face_recognition_sface_2021dec.onnx",
            "https://github.com/opencv/opencv_zoo/raw/refs/heads/main/models/face_recognition_sface/face_recognition_sface_2021dec.onnx",
            38_696_353,
            "0ba9fbfa01b5270c96627c4ef784da859931e02f04419c829e83484087c34e79")
    ];

    public async Task<PeopleModelFiles> EnsureAvailableAsync(
        CancellationToken cancellationToken)
    {
        var files = new List<string>(Assets.Length);
        foreach (var asset in Assets)
        {
            var path = Path.Combine(catalogPaths.PeopleModels, asset.FileName);
            if (!await IsVerifiedAsync(path, asset, cancellationToken))
            {
                await DownloadAsync(path, asset, cancellationToken);
            }

            files.Add(path);
        }

        return new PeopleModelFiles(files[0], files[1]);
    }

    private async Task DownloadAsync(
        string destination,
        ModelAsset asset,
        CancellationToken cancellationToken)
    {
        var temporaryPath = $"{destination}.{Guid.NewGuid():N}.partial";
        try
        {
            using var response = await httpClientFactory.CreateClient("PeopleModels")
                .GetAsync(asset.Url, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
            response.EnsureSuccessStatusCode();
            if (response.Content.Headers.ContentLength is { } contentLength &&
                contentLength != asset.Length)
            {
                throw new InvalidDataException(
                    $"The {asset.FileName} download has an unexpected size.");
            }

            await using (var source = await response.Content.ReadAsStreamAsync(cancellationToken))
            await using (var destinationStream = new FileStream(
                             temporaryPath,
                             FileMode.CreateNew,
                             FileAccess.Write,
                             FileShare.None,
                             64 * 1024,
                             FileOptions.Asynchronous | FileOptions.SequentialScan))
            {
                var buffer = new byte[64 * 1024];
                var totalBytes = 0L;
                while (true)
                {
                    var read = await source.ReadAsync(buffer, cancellationToken);
                    if (read == 0)
                    {
                        break;
                    }

                    totalBytes += read;
                    if (totalBytes > asset.Length)
                    {
                        throw new InvalidDataException(
                            $"The {asset.FileName} download exceeds its expected size.");
                    }

                    await destinationStream.WriteAsync(
                        buffer.AsMemory(0, read),
                        cancellationToken);
                }

                await destinationStream.FlushAsync(cancellationToken);
            }

            if (!await IsVerifiedAsync(temporaryPath, asset, cancellationToken))
            {
                throw new InvalidDataException(
                    $"The {asset.FileName} download failed its SHA-256 verification.");
            }

            File.Move(temporaryPath, destination, overwrite: true);
            if (OperatingSystem.IsLinux())
            {
                File.SetUnixFileMode(
                    destination,
                    UnixFileMode.UserRead | UnixFileMode.UserWrite);
            }
        }
        finally
        {
            if (File.Exists(temporaryPath))
            {
                File.Delete(temporaryPath);
            }
        }
    }

    private static async Task<bool> IsVerifiedAsync(
        string path,
        ModelAsset asset,
        CancellationToken cancellationToken)
    {
        if (!File.Exists(path))
        {
            return false;
        }

        var fileInfo = new FileInfo(path);
        if (fileInfo.Length != asset.Length)
        {
            return false;
        }

        await using var stream = new FileStream(
            path,
            FileMode.Open,
            FileAccess.Read,
            FileShare.Read,
            64 * 1024,
            FileOptions.Asynchronous | FileOptions.SequentialScan);
        var hash = await SHA256.HashDataAsync(stream, cancellationToken);
        return Convert.ToHexStringLower(hash) == asset.Sha256;
    }

    private sealed record ModelAsset(
        string FileName,
        string Url,
        long Length,
        string Sha256);
}

public sealed record PeopleModelFiles(string DetectorPath, string RecognizerPath);
