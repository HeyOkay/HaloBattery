using System.Runtime.InteropServices;
using HaloBattery.Core.Rendering;
using SkiaSharp;

namespace HaloBattery.Tests;

[CollectionDefinition("NativeRendering", DisableParallelization = true)]
public sealed class NativeRenderingCollection;

[Collection("NativeRendering")]
public sealed partial class RenderingTests
{
    private readonly IconRenderer renderer = new();

    [Theory]
    [InlineData(16)]
    [InlineData(20)]
    [InlineData(24)]
    [InlineData(32)]
    public void PhysicalBuffersArePremultipliedAndTransparentOutsideTheRing(int size)
    {
        foreach (bool light in new[] { false, true })
        foreach (int? level in new int?[] { null, 0, 12, 72, 100 })
        {
            var image = renderer.Render(new(level, Size: size, LightTaskbar: light));
            Assert.Equal(size * size * 4, image.BgraPremultiplied.Length);
            Assert.Equal(size, image.Size);
            Assert.Contains(image.BgraPremultiplied, b => b != 0);
            Assert.Equal(0, image.BgraPremultiplied[3]);
            for (int i = 0; i < image.BgraPremultiplied.Length; i += 4)
            {
                byte alpha = image.BgraPremultiplied[i + 3];
                Assert.True(image.BgraPremultiplied[i] <= alpha);
                Assert.True(image.BgraPremultiplied[i + 1] <= alpha);
                Assert.True(image.BgraPremultiplied[i + 2] <= alpha);
            }
        }
    }

    [Fact]
    public void ColorThresholdsMatchPython()
    {
        Assert.Equal(new SKColor(232, 17, 35), IconRenderer.ArcColor(10, false, 0, SKColors.White));
        Assert.Equal(new SKColor(255, 185, 0), IconRenderer.ArcColor(30, false, 20, SKColors.White));
        Assert.Equal(SKColors.White, IconRenderer.ArcColor(31, false, 20, SKColors.White));
        Assert.Equal(new SKColor(16, 196, 80), IconRenderer.ArcColor(null, true, 20, SKColors.White));
        Assert.Equal(1, IconRenderer.BreathLevel(0), 8);
        Assert.Equal(.12, IconRenderer.BreathLevel(.5), 8);
        Assert.Equal(IconRenderer.BreathLevel(.2), IconRenderer.BreathLevel(1.2), 8);
    }

    [Theory]
    [InlineData(16)]
    [InlineData(20)]
    [InlineData(24)]
    [InlineData(32)]
    public void RingGeometryPreservesPythonFractionalStrokeAndOuterRadius(int size)
    {
        foreach(bool classic in new[]{false,true})
        {
            var g=IconRenderer.RingGeometry(size,classic);
            Assert.Equal((classic?6.5f:4f)*size/64f,g.StrokeWidth);
            Assert.Equal(size*31.5f/64f,g.Radius+g.StrokeWidth/2);
        }
    }

    [Fact]
    public void GlyphCacheIsBoundedAcrossChangingKindsDpiAndStyles()
    {
        foreach (string kind in new[] { "mouse", "keyboard", "headset", "gamepad", "bluetooth", "phone" })
        foreach (int size in new[] { 16, 20, 24, 32 })
        {
            var o = new IconRenderOptions(50, Size: size, Kind: kind);
            byte[] first = renderer.Render(o).BgraPremultiplied;
            Assert.Equal(first, renderer.Render(o).BgraPremultiplied);
            Assert.InRange(renderer.CachedGlyphCount, 1, 4);
        }
    }

    [Fact]
    public void KnownChargeBreathesAndUnknownChargeRotates()
    {
        foreach (int? level in new int?[] { 70, null })
        {
            var options = new IconRenderOptions(level, Charging: true, Size: 24);
            Assert.NotEqual(renderer.Render(options).BgraPremultiplied,
                renderer.Render(options with { AnimationPhase = .5 }).BgraPremultiplied);
        }
        var off = new IconRenderOptions(null, Charging: true, Online: false);
        Assert.Equal(renderer.Render(off).BgraPremultiplied,
            renderer.Render(off with { AnimationPhase = .5 }).BgraPremultiplied);
    }

    [Theory]
    [InlineData(16)]
    [InlineData(20)]
    [InlineData(24)]
    [InlineData(32)]
    public void FilledOnlyChangesCenterAndAllReviewedKindsRender(int size)
    {
        foreach (string kind in new[] { "mouse", "keyboard", "headset", "microphone", "gamepad", "speaker", "webcam", "health", "smart_home", "watch", "display", "phone" })
        {
            var options = new IconRenderOptions(75, Size: size, Kind: kind);
            byte[] outline = renderer.Render(options).BgraPremultiplied;
            byte[] filled = renderer.Render(options with { Filled = true }).BgraPremultiplied;
            Assert.NotEqual(outline, filled);
            for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
                if (Math.Sqrt(Math.Pow(x + .5 - size / 2d, 2) + Math.Pow(y + .5 - size / 2d, 2)) >= size * 7d / 16)
                    Assert.Equal(outline.AsSpan((y * size + x) * 4, 4).ToArray(), filled.AsSpan((y * size + x) * 4, 4).ToArray());
        }
    }

    [Fact]
    public void PercentageIgnoresFilledAndFitsHundred()
    {
        var o = new IconRenderOptions(100, Percentage: true);
        Assert.Equal(renderer.Render(o).BgraPremultiplied, renderer.Render(o with { Filled = true }).BgraPremultiplied);
        Assert.NotEqual(renderer.Render(o).BgraPremultiplied, renderer.Render(o with { RingOnly = true }).BgraPremultiplied);
    }

    [Fact]
    public void LocalSvgCanRenderButCannotResolveExternalResources()
    {
        var o = new IconRenderOptions(75, CustomSvg: "<svg xmlns='http://www.w3.org/2000/svg' viewBox='0 0 24 24'><path d='M4 4L20 20M4 20L20 4' stroke='currentColor' stroke-width='2'/></svg>");
        Assert.NotEqual(renderer.Render(o).BgraPremultiplied, renderer.Render(o with { RingOnly = true }).BgraPremultiplied);
        Assert.Throws<ArgumentException>(() => renderer.Render(o with { CustomSvg = "<svg><image href='https://invalid.test/x'/></svg>" }));
        Assert.Throws<ArgumentException>(() => renderer.Render(o with { CustomSvg = "<svg><path fill='url(http://invalid.test)'/></svg>" }));
        Assert.Throws<System.Xml.XmlException>(() => renderer.Render(o with { CustomSvg = "<!DOCTYPE svg SYSTEM 'file:///secret'><svg/>" }));
    }

    [Fact]
    public void RejectsUnboundedOrInvalidInputs()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => renderer.Render(new(-1)));
        Assert.Throws<ArgumentOutOfRangeException>(() => renderer.Render(new(101)));
        Assert.Throws<ArgumentOutOfRangeException>(() => renderer.Render(new(50, Size: 8192)));
        Assert.Throws<ArgumentOutOfRangeException>(() => renderer.Render(new(50, AnimationPhase: double.NaN)));
        Assert.Throws<ArgumentException>(() => SafeHIcon.Create(new(16, [0])));
    }

    [Fact]
    public void RepeatedNativeIconCreationAndDisposeDoesNotAccumulateGdiOrUserHandles()
    {
        // Warm native loader/Skia/font caches before process-global GUI handle measurements.
        using (var warm = renderer.RenderHIcon(new(50))) Assert.False(warm.IsInvalid);
        uint gdi = GetGuiResources(GetCurrentProcess(), 0);
        uint user = GetGuiResources(GetCurrentProcess(), 1);
        for (int i = 0; i < 400; i++)
        {
            using var icon = renderer.RenderHIcon(new(50, Charging: true, Size: new[] { 16, 20, 24, 32 }[i % 4], AnimationPhase: i / 90d));
            Assert.False(icon.IsInvalid);
        }
        // Prior cases can finish asynchronous native cleanup during this loop.
        // A decrease is valid; retain exactly the same upper bound on growth.
        Assert.InRange(GetGuiResources(GetCurrentProcess(), 0), 0u, gdi + 1);
        Assert.InRange(GetGuiResources(GetCurrentProcess(), 1), 0u, user + 1);
    }

    [DllImport("user32.dll")] private static extern uint GetGuiResources(nint process, uint flags);
    [DllImport("kernel32.dll")] private static extern nint GetCurrentProcess();
}
