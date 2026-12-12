using HaloBattery.Host.Surfaces;
using SkiaSharp;

namespace HaloBattery.Tests;

[Collection("NativeRendering")]
public sealed class NativeMenuTextLayoutTests
{
    [Theory]
    [InlineData(1.25f,40)]
    [InlineData(1.5f,48)]
    public void UnattachedMeasurementProducesTheAcceptedMenuRowPitch(float displayScale,float pitchPixels)
    {
        NativeSurfaceText.ClearCache();
        try
        {
            using var face=SKTypeface.FromFamilyName("Segoe UI Variable Text",SKFontStyle.Normal);
            float line=NativeMenuTextLayout.LineHeight(face,13);
            Assert.Equal(18,line);Assert.Equal(pitchPixels,(14+line)*displayScale);
            Assert.Equal(NativeSurfaceText.DesiredWidth("Default (20%)",face,13,1),NativeMenuTextLayout.Measure("Default (20%)",face,13));
            if(displayScale==1.25f)Assert.Equal(330,(8+8*(14+line))*displayScale);
        }
        finally{NativeSurfaceText.ClearCache();}
    }
    [Theory]
    [InlineData(1.25f,22.5f)]
    [InlineData(1.5f,27)]
    public void AttachedDrawPreservesFractionalCanvasXAndSnapsOnlyTheBaselineY(float scale,float physicalX)
    {
        NativeSurfaceText.ClearCache();
        try
        {
            using var face=SKTypeface.FromFamilyName("Segoe UI Variable Text",SKFontStyle.Normal);
            var origin=NativeMenuTextLayout.Origin(face,13,18,11,scale);
            Assert.Equal(18,origin.X);Assert.Equal(physicalX,origin.X*scale);
            Assert.Equal(MathF.Round(origin.Y*scale),origin.Y*scale,3);
        }
        finally{NativeSurfaceText.ClearCache();}
    }
}
