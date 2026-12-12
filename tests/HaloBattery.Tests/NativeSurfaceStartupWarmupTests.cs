using System.Runtime.CompilerServices;
using HaloBattery.Host.Surfaces;
using SkiaSharp;

namespace HaloBattery.Tests;

[Collection("NativeRendering")]
public sealed class NativeSurfaceStartupWarmupTests
{
    [Fact]
    public void OriginalFixtureFontsInitializeCpuTextThenReleaseAllTransientResources()
    {
        NativeSurfaceText.ClearCache();
        long creations = NativeSurfaceText.FontContextCreationCount;
        var result = NativeSurfaceStartupWarmup.Run(FontDirectory());
        Assert.True(result["Succeeded"]!.GetValue<bool>(), result["Failure"]?.GetValue<string>());
        Assert.True(result["Attempted"]!.GetValue<bool>());
        Assert.Equal(3, result["FontsLoaded"]!.GetValue<int>());
        Assert.Equal(4, result["Draws"]!.GetValue<int>());
        Assert.InRange(result["SampleCharacters"]!.GetValue<int>(), 1, 32);
        Assert.Equal(3, NativeSurfaceText.FontContextCreationCount - creations);
        AssertReleased();
    }

    [Fact]
    public void MissingCanonicalAssetsReportFailureWithoutKeepingPartialResources()
    {
        NativeSurfaceText.ClearCache();
        string missing = Path.Combine(Path.GetTempPath(), "halobattery-no-fonts-" + Guid.NewGuid().ToString("N"));
        var result = NativeSurfaceStartupWarmup.Run(missing);
        Assert.True(result["Attempted"]!.GetValue<bool>());
        Assert.False(result["Succeeded"]!.GetValue<bool>());
        Assert.Equal(typeof(FileNotFoundException).FullName, result["FailureType"]!.GetValue<string>());
        Assert.Contains("original Google Sans", result["Failure"]!.GetValue<string>());
        AssertReleased();
    }

    [Fact]
    public void AccidentalCallAfterTextUsePreservesTheExistingSurfaceResources()
    {
        NativeSurfaceText.ClearCache();
        using var face = SKTypeface.FromFamilyName("Segoe UI");
        try
        {
            Assert.True(NativeSurfaceText.Measure("Existing surface", face, 13) > 0);
            int count = NativeSurfaceText.CachedFontCount;
            long bytes = NativeSurfaceText.CachedFontBytes;
            var result = NativeSurfaceStartupWarmup.Run(FontDirectory());
            Assert.False(result["Attempted"]!.GetValue<bool>());
            Assert.False(result["Succeeded"]!.GetValue<bool>());
            Assert.Equal("ExistingTextResources", result["FailureType"]!.GetValue<string>());
            Assert.Equal(count, NativeSurfaceText.CachedFontCount);
            Assert.Equal(bytes, NativeSurfaceText.CachedFontBytes);
            Assert.True(NativeSurfaceText.Measure("Existing surface", face, 13) > 0);
        }
        finally { NativeSurfaceText.ClearCache(); }
    }

    private static void AssertReleased()
    {
        Assert.Equal(0, NativeSurfaceText.CachedFontCount);
        Assert.Equal(0, NativeSurfaceText.CachedShapeCount);
        Assert.Equal(0, NativeSurfaceText.CachedFontBytes);
        Assert.Equal(0, NativeSurfaceText.PhysicalScratchBytes);
        Assert.Equal(0, NativeDirectWriteTextRasterizer.LiveFaceCount);
    }

    private static string FontDirectory([CallerFilePath] string file = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(file)!, "..", "..", "ui", "HaloBattery.Settings", "Assets", "OriginalDayFonts"));
}
