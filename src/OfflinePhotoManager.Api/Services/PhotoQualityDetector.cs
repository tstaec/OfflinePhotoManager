using ImageMagick;

namespace OfflinePhotoManager.Api.Services;

public static class PhotoQualityDetector
{
    public const int SampleSize = 256;
    public const double MaximumBlurVariance = 10;
    public const double ExtremeToneProportion = 0.995;
    private const byte BlackPixelMaximum = 5;
    private const byte WhitePixelMinimum = 250;

    public static PhotoQualityResult? Analyze(
        string path,
        CancellationToken cancellationToken = default)
    {
        var imageInfo = new MagickImageInfo(path);
        if ((ulong)imageInfo.Width * imageInfo.Height > 100_000_000)
        {
            throw new InvalidDataException("The image exceeds the 100-megapixel processing limit.");
        }

        using var image = new MagickImage(path);
        image.AutoOrient();
        image.BackgroundColor = MagickColors.White;
        image.Alpha(AlphaAction.Remove);
        image.Resize(new MagickGeometry(SampleSize, SampleSize));
        image.Grayscale(PixelIntensityMethod.Rec709Luminance);

        cancellationToken.ThrowIfCancellationRequested();
        var rgb = image.ToByteArray(MagickFormat.Rgb);
        var width = checked((int)image.Width);
        var height = checked((int)image.Height);
        var pixelCount = checked(width * height);
        if (rgb.Length != pixelCount * 3)
        {
            throw new InvalidDataException("The image could not be normalized for quality analysis.");
        }

        var blackPixels = 0;
        var whitePixels = 0;
        var pixels = new byte[pixelCount];
        for (var index = 0; index < pixelCount; index++)
        {
            var luminance = rgb[index * 3];
            pixels[index] = luminance;
            if (luminance <= BlackPixelMaximum)
            {
                blackPixels++;
            }
            if (luminance >= WhitePixelMinimum)
            {
                whitePixels++;
            }
        }

        var blackProportion = (double)blackPixels / pixelCount;
        if (blackProportion >= ExtremeToneProportion)
        {
            return new PhotoQualityResult("NearlyBlack", blackProportion);
        }

        var whiteProportion = (double)whitePixels / pixelCount;
        if (whiteProportion >= ExtremeToneProportion)
        {
            return new PhotoQualityResult("NearlyWhite", whiteProportion);
        }

        var sharpnessVariance = CalculateLaplacianVariance(pixels, width, height);
        return sharpnessVariance < MaximumBlurVariance
            ? new PhotoQualityResult("VeryBlurry", sharpnessVariance)
            : null;
    }

    private static double CalculateLaplacianVariance(byte[] pixels, int width, int height)
    {
        if (width < 3 || height < 3)
        {
            return 0;
        }

        var sum = 0d;
        var squaredSum = 0d;
        var sampleCount = 0;
        for (var y = 1; y < height - 1; y++)
        {
            for (var x = 1; x < width - 1; x++)
            {
                var index = y * width + x;
                var laplacian =
                    pixels[index - width] +
                    pixels[index + width] +
                    pixels[index - 1] +
                    pixels[index + 1] -
                    (4 * pixels[index]);
                sum += laplacian;
                squaredSum += laplacian * laplacian;
                sampleCount++;
            }
        }

        var mean = sum / sampleCount;
        return squaredSum / sampleCount - mean * mean;
    }
}

public sealed record PhotoQualityResult(string IssueType, double MetricValue);
