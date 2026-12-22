using OpenCvSharp;

namespace OfflinePhotoManager.Api.Tests;

public sealed class OpenCvRuntimeTests
{
    [Fact]
    public void NativeRuntimeLoadsForCurrentRuntimeIdentifier()
    {
        using var image = new Mat(1, 1, MatType.CV_8UC1, Scalar.All(0));

        Assert.False(image.Empty());
    }
}
