using System.Runtime.InteropServices;
using ImageMagick;
using OpenCvSharp;
using OpenCvSharp.Dnn;

namespace OfflinePhotoManager.Api.Services;

public sealed class PhotoFaceRecognizer : IDisposable
{
    public const float MinimumSuggestedSimilarity = 0.363f;
    private const int InputSize = 1280;
    private const int AlignedFaceSize = 112;
    private const ulong MaximumImagePixels = 100_000_000;

    private readonly FaceDetectorYN detector;
    private readonly Net recognizer;

    public PhotoFaceRecognizer(PeopleModelFiles models)
    {
        detector = FaceDetectorYN.Create(
            models.DetectorPath,
            string.Empty,
            new Size(InputSize, InputSize),
            scoreThreshold: 0.9f,
            nmsThreshold: 0.3f,
            topK: 5000);
#if OPENCVSHARP5
        recognizer = Cv2.Dnn.ReadNetFromONNX(models.RecognizerPath) ??
#else
        recognizer = CvDnn.ReadNetFromOnnx(models.RecognizerPath) ??
#endif
                     throw new InvalidDataException(
                         "The local face recognition model could not be loaded.");
    }

    public IReadOnlyList<DetectedFaceCandidate> Detect(
        string path,
        CancellationToken cancellationToken)
    {
        var imageInfo = new MagickImageInfo(path);
        if ((ulong)imageInfo.Width * imageInfo.Height > MaximumImagePixels)
        {
            throw new InvalidDataException("The image exceeds the 100-megapixel processing limit.");
        }

        using var image = new MagickImage(path);
        image.AutoOrient();
        image.Resize(new MagickGeometry(InputSize, InputSize));

        var resizedWidth = checked((int)image.Width);
        var resizedHeight = checked((int)image.Height);
        if (resizedWidth <= 0 || resizedHeight <= 0 ||
            resizedWidth > InputSize || resizedHeight > InputSize)
        {
            throw new InvalidDataException("The image could not be resized for face analysis.");
        }

        cancellationToken.ThrowIfCancellationRequested();
        var bytes = image.ToByteArray(MagickFormat.Bmp);
        using var resized = Cv2.ImDecode(bytes, ImreadModes.Color);
        if (resized.Empty())
        {
            throw new InvalidDataException("The image could not be decoded for face analysis.");
        }

        using var input = new Mat(
            InputSize,
            InputSize,
            MatType.CV_8UC3,
            Scalar.All(0));
        using (var activeArea = new Mat(
                   input,
                   new Rect(0, 0, resizedWidth, resizedHeight)))
        {
            resized.CopyTo(activeArea);
        }

        using var faces = new Mat();
        detector.Detect(input, faces);
        var found = new List<DetectedFaceCandidate>(faces.Rows);
        for (var index = 0; index < faces.Rows; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var x = Math.Clamp(faces.At<float>(index, 0), 0, resizedWidth);
            var y = Math.Clamp(faces.At<float>(index, 1), 0, resizedHeight);
            var width = Math.Clamp(faces.At<float>(index, 2), 0, resizedWidth - x);
            var height = Math.Clamp(faces.At<float>(index, 3), 0, resizedHeight - y);
            if (width <= 0 || height <= 0)
            {
                continue;
            }

            using var face = faces.Row(index);
            using var transform = CreateAlignmentTransform(face);
            using var aligned = new Mat();
            Cv2.WarpAffine(
                input,
                aligned,
                transform,
                new Size(AlignedFaceSize, AlignedFaceSize));
#if OPENCVSHARP5
            using var blob = Cv2.Dnn.BlobFromImage(
#else
            using var blob = CvDnn.BlobFromImage(
#endif
                aligned,
                1,
                new Size(AlignedFaceSize, AlignedFaceSize),
                new Scalar(),
                swapRB: true,
                crop: false);
            recognizer.SetInput(blob);
            using var feature = recognizer.Forward();
            var embedding = new float[checked((int)feature.Total())];
            Marshal.Copy(feature.Data, embedding, 0, embedding.Length);
            Normalize(embedding);

            var embeddingBytes = new byte[embedding.Length * sizeof(float)];
            Buffer.BlockCopy(embedding, 0, embeddingBytes, 0, embeddingBytes.Length);
            found.Add(new DetectedFaceCandidate(
                x / resizedWidth,
                y / resizedHeight,
                width / resizedWidth,
                height / resizedHeight,
                embeddingBytes));
        }

        return found;
    }

    public static float CalculateCosineSimilarity(byte[] left, byte[] right)
    {
        if (left.Length == 0 || left.Length != right.Length ||
            left.Length % sizeof(float) != 0)
        {
            throw new InvalidDataException("The stored face embeddings are invalid.");
        }

        var leftValues = MemoryMarshal.Cast<byte, float>(left);
        var rightValues = MemoryMarshal.Cast<byte, float>(right);
        var dot = 0d;
        var leftMagnitude = 0d;
        var rightMagnitude = 0d;
        for (var index = 0; index < leftValues.Length; index++)
        {
            dot += leftValues[index] * rightValues[index];
            leftMagnitude += leftValues[index] * leftValues[index];
            rightMagnitude += rightValues[index] * rightValues[index];
        }

        if (leftMagnitude <= 0 || rightMagnitude <= 0)
        {
            throw new InvalidDataException("The stored face embedding has zero magnitude.");
        }

        return (float)(dot / Math.Sqrt(leftMagnitude * rightMagnitude));
    }

    public void Dispose()
    {
        recognizer.Dispose();
        detector.Dispose();
    }

    private static Mat CreateAlignmentTransform(Mat face)
    {
        ReadOnlySpan<(double X, double Y)> destination =
        [
            (38.2946, 51.6963),
            (73.5318, 51.5014),
            (56.0252, 71.7366),
            (41.5493, 92.3655),
            (70.7299, 92.2041)
        ];
        Span<(double X, double Y)> source = stackalloc (double X, double Y)[5];
        for (var index = 0; index < source.Length; index++)
        {
            source[index] = (
                face.At<float>(0, index * 2 + 4),
                face.At<float>(0, index * 2 + 5));
        }

        var sourceMeanX = source.ToArray().Average(point => point.X);
        var sourceMeanY = source.ToArray().Average(point => point.Y);
        var destinationMeanX = destination.ToArray().Average(point => point.X);
        var destinationMeanY = destination.ToArray().Average(point => point.Y);
        var denominator = 0d;
        var real = 0d;
        var imaginary = 0d;
        for (var index = 0; index < source.Length; index++)
        {
            var sourceX = source[index].X - sourceMeanX;
            var sourceY = source[index].Y - sourceMeanY;
            var destinationX = destination[index].X - destinationMeanX;
            var destinationY = destination[index].Y - destinationMeanY;
            denominator += sourceX * sourceX + sourceY * sourceY;
            real += destinationX * sourceX + destinationY * sourceY;
            imaginary += destinationY * sourceX - destinationX * sourceY;
        }

        if (denominator <= 0)
        {
            throw new InvalidDataException("Face landmarks could not be aligned.");
        }

        var scaleCosine = real / denominator;
        var scaleSine = imaginary / denominator;
        var transform = new Mat(2, 3, MatType.CV_64FC1);
        transform.Set(0, 0, scaleCosine);
        transform.Set(0, 1, -scaleSine);
        transform.Set(0, 2, destinationMeanX -
            scaleCosine * sourceMeanX + scaleSine * sourceMeanY);
        transform.Set(1, 0, scaleSine);
        transform.Set(1, 1, scaleCosine);
        transform.Set(1, 2, destinationMeanY -
            scaleSine * sourceMeanX - scaleCosine * sourceMeanY);
        return transform;
    }

    private static void Normalize(float[] embedding)
    {
        var magnitude = Math.Sqrt(embedding.Sum(value => (double)value * value));
        if (magnitude <= 0)
        {
            throw new InvalidDataException("Face recognition returned an empty embedding.");
        }

        for (var index = 0; index < embedding.Length; index++)
        {
            embedding[index] = (float)(embedding[index] / magnitude);
        }
    }
}

public sealed record DetectedFaceCandidate(
    float X,
    float Y,
    float Width,
    float Height,
    byte[] Embedding);
