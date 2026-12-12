using HaloBattery.Host.Surfaces;
using SkiaSharp;

namespace HaloBattery.Tests;

[Collection("NativeRendering")]
public sealed class NativeSurfaceNoiseAssetTests
{
    [Fact]
    public void MissingSdkAssetContributesNoInventedGrain()
    {
        using var image = NativeSurfaceNoiseAsset.Load(Path.Combine(Path.GetTempPath(), "missing-halo-noise-" + Guid.NewGuid().ToString("N")), out string status);
        Assert.Null(image); Assert.Contains("NoNoise", status);
    }
    [Fact]
    public void WrongDecodedDimensionsDoNotStretchOrSubstituteNoise()
    {
        string path = Path.Combine(Path.GetTempPath(), "halo-noise-test-" + Guid.NewGuid().ToString("N") + ".png");
        try
        {
            using var bitmap = new SKBitmap(8, 8);
            using var png = bitmap.Encode(SKEncodedImageFormat.Png, 100);
            File.WriteAllBytes(path, png.ToArray());
            using var image = NativeSurfaceNoiseAsset.Load(path, out string status);
            Assert.Null(image); Assert.Equal("InvalidAppSdkNoiseAsset-NoNoise", status);
        }
        finally { File.Delete(path); }
    }
}
