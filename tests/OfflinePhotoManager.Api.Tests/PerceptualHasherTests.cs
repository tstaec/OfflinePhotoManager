using System.Text;
using ImageMagick;
using OfflinePhotoManager.Api.Services;

namespace OfflinePhotoManager.Api.Tests;

public sealed class PerceptualHasherTests
{
    [Fact]
    public void HashMatchesResizedAndRotatedCopiesButRejectsDifferentContent()
    {
        var temporaryRoot = Directory.CreateTempSubdirectory("offline-photo-manager-phash-");
        var originalPath = Path.Combine(temporaryRoot.FullName, "original.jpg");
        var resizedPath = Path.Combine(temporaryRoot.FullName, "resized.jpg");
        var rotatedPath = Path.Combine(temporaryRoot.FullName, "rotated.jpg");
        var unrelatedPath = Path.Combine(temporaryRoot.FullName, "unrelated.jpg");

        try
        {
            CreatePatternImage(originalPath, 160, 120, inverted: false);
            using (var original = new MagickImage(originalPath))
            {
                using var resized = (MagickImage)original.Clone();
                resized.Resize(48, 36);
                resized.Quality = 72;
                resized.Write(resizedPath, MagickFormat.Jpeg);

                using var rotated = (MagickImage)original.Clone();
                rotated.Rotate(90);
                rotated.Write(rotatedPath, MagickFormat.Jpeg);
            }

            CreatePatternImage(unrelatedPath, 160, 120, inverted: true);

            var originalHashes = Parse(PerceptualHasher.Compute(originalPath));
            var resizedHashes = Parse(PerceptualHasher.Compute(resizedPath));
            var rotatedHashes = Parse(PerceptualHasher.Compute(rotatedPath));
            var unrelatedHashes = Parse(PerceptualHasher.Compute(unrelatedPath));
            var resizedDistance = PerceptualHasher.MinimumDistance(originalHashes, resizedHashes);
            var rotatedDistance = PerceptualHasher.MinimumDistance(originalHashes, rotatedHashes);

            Assert.True(
                resizedDistance <= 4,
                $"The resized fixture should remain within the visual-match threshold (distance {resizedDistance}).");
            Assert.True(
                rotatedDistance <= 4,
                $"The rotated fixture should remain within the visual-match threshold (distance {rotatedDistance}).");
            Assert.True(
                PerceptualHasher.MinimumDistance(originalHashes, unrelatedHashes) > 4,
                "Unrelated content should remain outside the visual-match threshold.");
        }
        finally
        {
            temporaryRoot.Delete(recursive: true);
        }
    }

    private static ulong[] Parse(string signature)
    {
        Assert.True(PerceptualHasher.TryParse(signature, out var hashes));
        return hashes;
    }

    private static void CreatePatternImage(
        string path,
        int width,
        int height,
        bool inverted)
    {
        var header = Encoding.ASCII.GetBytes($"P6\n{width} {height}\n255\n");
        var bytes = new byte[header.Length + width * height * 3];
        header.CopyTo(bytes, 0);

        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                var pixel = header.Length + (y * width + x) * 3;
                var red = x * 255 / width;
                var green = y * 255 / height;
                var blue = (x + y) * 255 / (width + height);
                if (x > width / 3 && x < width * 2 / 3 &&
                    y > height / 4 && y < height * 3 / 4)
                {
                    red = 255 - red;
                    green = 255 - green;
                }

                bytes[pixel] = (byte)(inverted ? 255 - red : red);
                bytes[pixel + 1] = (byte)(inverted ? 255 - green : green);
                bytes[pixel + 2] = (byte)(inverted ? 255 - blue : blue);
            }
        }

        using var image = new MagickImage(bytes);
        image.Quality = 90;
        image.Write(path, MagickFormat.Jpeg);
    }
}
