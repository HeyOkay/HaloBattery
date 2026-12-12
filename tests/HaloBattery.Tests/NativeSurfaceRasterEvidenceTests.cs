using HaloBattery.Host.Surfaces;
using SkiaSharp;

namespace HaloBattery.Tests;

public sealed class NativeSurfaceRasterEvidenceTests
{
    [Fact]
    public void LowAlphaTextureCannotBeMistakenForOpaqueForegroundContent()
    {
        using var surface=SKSurface.Create(new SKImageInfo(32,16,SKColorType.Bgra8888,SKAlphaType.Premul));
        surface.Canvas.Clear(new SKColor(255,255,255,5));
        var grain=NativeSurfaceRasterEvidence.Capture(surface);Assert.Equal(512,grain.NonzeroAlphaPixels);Assert.Equal(0,grain.HighCoveragePixels);Assert.Equal(5,grain.MaximumAlpha);
        using var paint=new SKPaint{Color=SKColors.White,IsAntialias=false};surface.Canvas.DrawRect(4,2,10,8,paint);
        var content=NativeSurfaceRasterEvidence.Capture(surface);Assert.Equal(32,content.Width);Assert.Equal(16,content.Height);Assert.Equal(80,content.HighCoveragePixels);Assert.Equal(255,content.MaximumAlpha);
        Assert.Contains("never window visibility",content.ToJson()["Scope"]!.GetValue<string>());
    }
}
