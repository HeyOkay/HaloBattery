using SkiaSharp;

namespace HaloBattery.Host.Surfaces;

internal static class NativeSurfaceNoiseAsset
{
    // ShellSurfaceGrain draws no texture when the pinned SDK asset cannot be
    // decoded. Generating replacement random pixels would change the material.
    internal static SKImage? Load(string path, out string status)
    {
        SKImage? image = null;
        try
        {
            if (!File.Exists(path)) { status = "MissingAppSdkNoiseAsset-NoNoise"; return null; }
            image = SKImage.FromEncodedData(path);
            if (image is { Width: 256, Height: 256 }) { status = "ExistingAppSdkNoiseAsset"; return image; }
            image?.Dispose(); status = "InvalidAppSdkNoiseAsset-NoNoise"; return null;
        }
        catch (Exception error)
        {
            image?.Dispose(); status = "AppSdkNoiseLoadFailed-NoNoise: " + error.GetType().Name; return null;
        }
    }
}
