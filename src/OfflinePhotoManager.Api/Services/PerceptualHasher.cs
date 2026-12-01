using System.Globalization;
using System.Numerics;
using System.Text;
using ImageMagick;

namespace OfflinePhotoManager.Api.Services;

public static class PerceptualHasher
{
    private const int ImageSize = 32;
    private const int LowFrequencySize = 8;
    private const int HashCount = 4;
    private static readonly double[,] Cosines = CreateCosines();
    private static readonly double[] ScaleFactors = CreateScaleFactors();

    public static string Compute(string path, CancellationToken cancellationToken = default)
    {
        using var image = new MagickImage(path);
        image.AutoOrient();
        if ((ulong)image.Width * image.Height > 100_000_000)
        {
            throw new InvalidDataException("The image exceeds the 100-megapixel processing limit.");
        }

        image.BackgroundColor = MagickColors.White;
        image.Alpha(AlphaAction.Remove);
        image.Resize(new MagickGeometry(ImageSize, ImageSize) { IgnoreAspectRatio = true });
        image.Grayscale(PixelIntensityMethod.Rec709Luminance);
        var rgb = image.ToByteArray(MagickFormat.Rgb);
        if (rgb.Length != ImageSize * ImageSize * 3)
        {
            throw new InvalidDataException("The image could not be normalized for visual matching.");
        }

        var pixels = new double[ImageSize * ImageSize];
        for (var index = 0; index < pixels.Length; index++)
        {
            pixels[index] = rgb[index * 3];
        }

        var hashes = new ulong[HashCount];
        for (var rotation = 0; rotation < HashCount; rotation++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            hashes[rotation] = ComputeHash(pixels);
            pixels = RotateClockwise(pixels);
        }

        var signature = new StringBuilder(HashCount * sizeof(ulong) * 2);
        foreach (var hash in hashes)
        {
            signature.Append(hash.ToString("X16", CultureInfo.InvariantCulture));
        }

        return signature.ToString();
    }

    public static bool TryParse(string? signature, out ulong[] hashes)
    {
        hashes = [];
        if (signature is null || signature.Length != HashCount * sizeof(ulong) * 2)
        {
            return false;
        }

        var parsed = new ulong[HashCount];
        for (var index = 0; index < HashCount; index++)
        {
            if (!ulong.TryParse(
                    signature.AsSpan(index * 16, 16),
                    NumberStyles.HexNumber,
                    CultureInfo.InvariantCulture,
                    out parsed[index]))
            {
                return false;
            }
        }

        hashes = parsed;
        return true;
    }

    public static int MinimumDistance(IReadOnlyList<ulong> first, IReadOnlyList<ulong> second)
    {
        var minimum = 64;
        foreach (var firstHash in first)
        {
            foreach (var secondHash in second)
            {
                minimum = Math.Min(minimum, BitOperations.PopCount(firstHash ^ secondHash));
            }
        }

        return minimum;
    }

    private static ulong ComputeHash(double[] pixels)
    {
        var horizontal = new double[ImageSize, LowFrequencySize];
        for (var y = 0; y < ImageSize; y++)
        {
            for (var horizontalFrequency = 0;
                 horizontalFrequency < LowFrequencySize;
                 horizontalFrequency++)
            {
                var sum = 0d;
                for (var x = 0; x < ImageSize; x++)
                {
                    sum += pixels[y * ImageSize + x] * Cosines[horizontalFrequency, x];
                }

                horizontal[y, horizontalFrequency] = sum * ScaleFactors[horizontalFrequency];
            }
        }

        var coefficients = new double[LowFrequencySize, LowFrequencySize];
        var medianValues = new double[LowFrequencySize * LowFrequencySize - 1];
        var medianIndex = 0;
        for (var verticalFrequency = 0;
             verticalFrequency < LowFrequencySize;
             verticalFrequency++)
        {
            for (var horizontalFrequency = 0;
                 horizontalFrequency < LowFrequencySize;
                 horizontalFrequency++)
            {
                var sum = 0d;
                for (var y = 0; y < ImageSize; y++)
                {
                    sum += horizontal[y, horizontalFrequency] *
                           Cosines[verticalFrequency, y];
                }

                var coefficient = sum * ScaleFactors[verticalFrequency];
                coefficients[verticalFrequency, horizontalFrequency] = coefficient;
                if (verticalFrequency != 0 || horizontalFrequency != 0)
                {
                    medianValues[medianIndex++] = coefficient;
                }
            }
        }

        Array.Sort(medianValues);
        var median = medianValues[medianValues.Length / 2];
        var hash = 0UL;
        var bit = 0;
        for (var verticalFrequency = 0;
             verticalFrequency < LowFrequencySize;
             verticalFrequency++)
        {
            for (var horizontalFrequency = 0;
                 horizontalFrequency < LowFrequencySize;
                 horizontalFrequency++)
            {
                if (verticalFrequency == 0 && horizontalFrequency == 0)
                {
                    continue;
                }

                if (coefficients[verticalFrequency, horizontalFrequency] > median)
                {
                    hash |= 1UL << bit;
                }

                bit++;
            }
        }

        return hash;
    }

    private static double[] RotateClockwise(double[] pixels)
    {
        var rotated = new double[pixels.Length];
        for (var y = 0; y < ImageSize; y++)
        {
            for (var x = 0; x < ImageSize; x++)
            {
                rotated[x * ImageSize + ImageSize - 1 - y] =
                    pixels[y * ImageSize + x];
            }
        }

        return rotated;
    }

    private static double[,] CreateCosines()
    {
        var cosines = new double[LowFrequencySize, ImageSize];
        for (var frequency = 0; frequency < LowFrequencySize; frequency++)
        {
            for (var position = 0; position < ImageSize; position++)
            {
                cosines[frequency, position] = Math.Cos(
                    ((2 * position + 1) * frequency * Math.PI) /
                    (2 * ImageSize));
            }
        }

        return cosines;
    }

    private static double[] CreateScaleFactors()
    {
        var scaleFactors = new double[LowFrequencySize];
        for (var frequency = 0; frequency < LowFrequencySize; frequency++)
        {
            scaleFactors[frequency] = frequency == 0
                ? Math.Sqrt(1d / ImageSize)
                : Math.Sqrt(2d / ImageSize);
        }

        return scaleFactors;
    }
}
