using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Rendering;
using HaloBattery.Host.Surfaces;
using SkiaSharp;

namespace HaloBattery.Tests;

public sealed class WidgetGlyphTests
{
    private static readonly DeviceStatus Mouse = new("mouse", "Mouse", 100, Kind: "mouse");

    [Theory]
    [InlineData(false, 197, 255)]
    [InlineData(true, 158, 228)]
    public void PressChangesContrastWithoutChangingTheLargeMask(bool light, int secondary, int primary)
    {
        using var glyphs = new WidgetGlyphs();
        using var bitmap = new SKBitmap(30, 30);
        using var canvas = new SKCanvas(bitmap);
        byte[] Render(bool pressed)
        {
            canvas.Clear(SKColors.Transparent);
            glyphs.Draw(canvas, Mouse, 15, 15, 30, light, new WidgetReveal(1), 20, 1, pressed, 24);
            canvas.Flush();
            return bitmap.Bytes;
        }

        var normal = Render(false);
        var held = Render(true);
        Assert.NotEqual(normal, held);
        for (int i = 3; i < normal.Length; i += 4)
            Assert.InRange(Math.Abs(held[i] - normal[i] * secondary / (float)primary), 0, 2);
        Assert.Equal(normal, Render(false));
    }

    [Fact]
    public void UsesThinTrayRingAtEveryWidgetScale()
    {
        foreach (int dip in new[] { 16, 20, 24 })
        foreach (int dpi in new[] { 96, 120, 144, 168, 192 })
        {
            int pixels = dip * dpi / 96;
            var (stroke, radius) = WidgetGlyphs.Thin(pixels);
            Assert.Equal(pixels * 4f / 64, stroke);
            Assert.Equal(pixels * 59f / 128, radius);
        }
    }

    [Theory]
    [InlineData(96)]
    [InlineData(120)]
    [InlineData(144)]
    [InlineData(168)]
    [InlineData(192)]
    public void StandardKeepsTheSmoothedVectorAtTheEndOfRingTrace(uint dpi)
    {
        int pixels = WidgetLayout.Measure(16, dpi, (int)dpi / 2).Glyph;
        using var glyphs = new WidgetGlyphs();
        using var bitmap = new SKBitmap(pixels, pixels, SKColorType.Bgra8888, SKAlphaType.Premul);
        using var canvas = new SKCanvas(bitmap);
        foreach (bool light in new[] { false, true })
        foreach (string kind in new[] { "gamepad", "headset", "keyboard", "mouse" })
        {
            var device = Mouse with { Kind = kind, Level = 57 };
            byte[] Render(float sweep)
            {
                canvas.Clear(SKColors.Transparent);
                glyphs.Draw(canvas, device, pixels / 2f, pixels / 2f, pixels, light,
                    new WidgetReveal(1, Sweep: sweep), 20, 1, false);
                canvas.Flush();
                return bitmap.Bytes;
            }

            var partial = Render(.9f);
            var complete = Render(1);
            Assert.NotEqual(partial, complete);
            // The arc moves, but the center must not switch masks on the last frame.
            for (int y = pixels / 4; y < pixels * 3 / 4; y++)
            {
                int start = (y * pixels + pixels / 4) * 4;
                Assert.Equal(partial[start..(start + 2 * pixels)], complete[start..(start + 2 * pixels)]);
            }
            Assert.Equal(complete, Render(1));
        }
    }

    [Theory]
    [InlineData(16)]
    [InlineData(20)]
    [InlineData(24)]
    [InlineData(28)]
    [InlineData(32)]
    public void StandardRetainsFullThinStrokeAndSymbolWeightAtTheSamePixelSize(int pixels)
    {
        using var glyphs = new WidgetGlyphs();
        using var bitmap = new SKBitmap(pixels, pixels);
        using var canvas = new SKCanvas(bitmap);
        SKColor[] Render(int dip)
        {
            canvas.Clear(SKColors.Transparent);
            glyphs.Draw(canvas, Mouse, pixels / 2f, pixels / 2f, pixels, false,
                new WidgetReveal(1), 20, 1, false, dip);
            canvas.Flush();
            return bitmap.Pixels;
        }

        var standard = Render(16);
        var medium = Render(20);
        int rim = pixels / 8;
        int Ring(SKColor[] icon) => icon.Take(rim * pixels).Sum(p => p.Alpha);
        int Symbol(SKColor[] icon) => icon.Where((_, i) =>
            i % pixels >= pixels / 4 && i % pixels < 3 * pixels / 4 &&
            i / pixels >= pixels / 4 && i / pixels < 3 * pixels / 4).Sum(p => p.Alpha);
        Assert.True(Ring(standard) > Ring(medium));
        Assert.True(Symbol(standard) > Symbol(medium));
        Assert.Equal(medium, Render(24));
        Assert.Equal(standard, Render(16));
    }

    [Theory]
    [InlineData(12)]
    [InlineData(16)]
    [InlineData(20)]
    [InlineData(24)]
    [InlineData(28)]
    [InlineData(35)]
    [InlineData(48)]
    public void FullRingFitsPhysicalPixelBounds(int size)
    {
        using var glyphs = new WidgetGlyphs();
        using var bitmap = new SKBitmap(size + 2, size + 2);
        using var canvas = new SKCanvas(bitmap);
        canvas.Clear(SKColors.Transparent);
        float center = 1 + size / 2f;
        glyphs.Draw(canvas, Mouse, center, center, size, false, 1);
        for (int i = 0; i < size + 2; i++)
        {
            Assert.Equal(0, bitmap.GetPixel(i, 0).Alpha);
            Assert.Equal(0, bitmap.GetPixel(i, size + 1).Alpha);
            Assert.Equal(0, bitmap.GetPixel(0, i).Alpha);
            Assert.Equal(0, bitmap.GetPixel(size + 1, i).Alpha);
        }
        Assert.True(bitmap.GetPixel((int)center, 1).Alpha > 100);
        Assert.True(bitmap.GetPixel((int)center, size).Alpha > 100);
    }

    [Theory]
    [InlineData(20)]
    [InlineData(25)]
    [InlineData(30)]
    public void AnimationsHaveDistinctFramesAndReturnToTheExactThinIcon(int pixels)
    {
        using var glyphs = new WidgetGlyphs();
        using var bitmap = new SKBitmap(80, 80);
        using var canvas = new SKCanvas(bitmap);
        byte[] Render(WidgetReveal reveal)
        {
            canvas.Clear(SKColors.Transparent);
            glyphs.Draw(canvas, Mouse, 40, 40, pixels, false, reveal, 20, 1, false);
            canvas.Flush();
            return bitmap.Bytes;
        }

        var expected = Render(new(1));
        var frames = new List<byte[]>();
        foreach (var effect in Enum.GetValues<WidgetAnimation>())
        {
            var motion = new WidgetMotion { Animation = effect };
            motion.Update(0, true, true, false, true, 4);
            motion.Update(95, true, true, false, true, 4);
            var frame = Render(motion.Sample(1));
            Assert.Contains(frame, b => b > 0);
            Assert.DoesNotContain(frames, other => other.SequenceEqual(frame));
            frames.Add(frame);
            motion.Update(210, true, true, false, true, 4);
            Render(motion.Sample(1));
            motion.Update(340, true, true, false, true, 4);
            Assert.Equal(expected, Render(motion.Sample(1)));
        }
    }

    [Theory]
    [InlineData(16)]
    [InlineData(20)]
    [InlineData(24)]
    [InlineData(25)]
    [InlineData(28)]
    [InlineData(30)]
    [InlineData(32)]
    [InlineData(48)]
    public void SmoothedArtworkUsesTheSameMaskInBothThemes(int pixels)
    {
        using var glyphs = new WidgetGlyphs();
        using var bitmap = new SKBitmap(pixels, pixels, SKColorType.Bgra8888, SKAlphaType.Premul);
        using var canvas = new SKCanvas(bitmap);
        byte[] Render(bool light, WidgetReveal reveal, int dip = 20)
        {
            canvas.Clear(SKColors.Transparent);
            glyphs.Draw(canvas, Mouse, pixels / 2f, pixels / 2f, pixels, light, reveal, 20, 1, false, dip);
            canvas.Flush();
            return bitmap.Bytes;
        }

        var standardLight = Render(true, new(1), 16);
        Assert.All(bitmap.Pixels, pixel => Assert.Equal(0, pixel.Red));
        var standardDark = Render(false, new(1), 16);
        Assert.Contains(bitmap.Pixels, p => p.Alpha > 135);
        Assert.All(bitmap.Pixels.Where(p => p.Alpha > 0),
            p => Assert.Equal(SKColors.White.WithAlpha(p.Alpha), p));
        Assert.Equal(standardLight.Where((_, i) => i % 4 == 3), standardDark.Where((_, i) => i % 4 == 3));
        Assert.Contains(bitmap.Pixels, pixel => pixel.Alpha is > 0 and < 135);
        Assert.NotEqual(standardLight, Render(true, new(1, Sweep: .55f, Symbol: .4f), 16));
        Assert.Equal(standardLight, Render(true, new(1), 16));

        var bright = Render(true, new(1));
        Assert.Contains(bitmap.Pixels, p => p.Alpha > 135 && p.Red is >= 26 and <= 34);
        var dark = Render(false, new(1));
        Assert.Contains(bitmap.Pixels, p => p.Alpha > 135);
        Assert.All(bitmap.Pixels.Where(p => p.Alpha > 0),
            p => Assert.Equal(SKColors.White.WithAlpha(p.Alpha), p));
        Assert.Equal(bright.Where((_, i) => i % 4 == 3), dark.Where((_, i) => i % 4 == 3));
        Assert.NotEqual(bright, Render(true, new(1, Sweep: .55f, Symbol: .4f)));
        Assert.Equal(bright, Render(true, new(1)));
        Assert.Equal(bright, Render(true, new(1), 24));
        Assert.Equal(dark, Render(false, new(1), 24));
        Assert.Equal(standardDark, Render(false, new(1), 16));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void OpticsKeepStatusColorsAndRefreshPartialFrames(bool light)
    {
        using var glyphs = new WidgetGlyphs();
        using var bitmap = new SKBitmap(30, 30);
        using var canvas = new SKCanvas(bitmap);
        SKColor[] Render(DeviceStatus device, WidgetReveal reveal, int low = 20)
        {
            canvas.Clear(SKColors.Transparent);
            glyphs.Draw(canvas, device, 15, 15, 30, light, reveal, low, 1, false, 24);
            canvas.Flush();
            return bitmap.Pixels;
        }

        var device = Mouse with { Level = 42 };
        var normal = Render(device, new(1));
        Assert.Contains(Render(device, new(1), 45), p => p.Alpha > 200 && p.Red > 200 && p.Green < 50);
        Assert.Contains(Render(device with { Charging = true }, new(1)), p => p.Alpha > 200 && p.Green > 170 && p.Red < 50);
        Assert.NotEqual(Render(device, new(1, Sweep: .25f)), Render(device, new(1, Sweep: .75f)));
        Assert.InRange(Render(device, new(.5f)).Max(p => p.Alpha), 90, 128);
        Assert.Equal(normal, Render(device, new(1)));
    }

    [Theory]
    [InlineData(16, 20)]
    [InlineData(20, 25)]
    [InlineData(24, 30)]
    public void SharedIconSettingsChangeTheWidgetPixelsWithoutChangingTheOutline(int dip, int pixels)
    {
        using var glyphs = new WidgetGlyphs();
        using var symbols = new SettingsPreviewRenderer();
        using var bitmap = new SKBitmap(pixels, pixels);
        using var canvas = new SKCanvas(bitmap);
        var original = new IconRenderOptions(100, Size: dip);
        SKColor[] Paint(IconRenderOptions o, double phase = 0, bool animate = false)
        {
            canvas.Clear(SKColors.Transparent);
            var layer = o.Filled || o.Percentage || o.Brand != "default" ? symbols.Symbol(o, null) : default;
            glyphs.Draw(canvas, Mouse, pixels / 2f, pixels / 2f, pixels, false,
                new(1), 20, 1, false, dip, new(o, layer, animate), phase);
            canvas.Flush();
            return bitmap.Pixels;
        }
        int Center(SKColor[] colors) => colors.Where((_, i) =>
            i % pixels >= pixels / 4 && i % pixels < 3 * pixels / 4 &&
            i / pixels >= pixels / 4 && i / pixels < 3 * pixels / 4).Sum(c => c.Alpha);

        var vector = Paint(original);
        var ring = Paint(original with { RingOnly = true });
        Assert.Equal(0, Center(ring));
        Assert.True(Center(Paint(original with { Filled = true })) > Center(vector));
        var percent = Paint(original with { Percentage = true });
        Assert.True(Center(percent) > 0);
        Assert.NotEqual(vector, percent);
        Assert.NotEqual(percent, Paint(original with { Percentage = true, Level = 42 }));
        Assert.NotEqual(vector, Paint(original with { Kind = "keyboard" }));
        Assert.NotEqual(vector, Paint(original with { LightTaskbar = true }));
        Assert.True(Paint(original with { RingOnly = true, ClassicRing = true }).Sum(c => c.Alpha) > ring.Sum(c => c.Alpha));
        Assert.NotEqual(Paint(original with { Kind = "gamepad" }), Paint(original with { Kind = "gamepad", Brand = "xbox" }));
        var charging = original with { Charging = true, Level = 42 };
        Assert.NotEqual(Paint(charging), Paint(charging, .5, true));
        Assert.Equal(Paint(charging), Paint(charging, .5, false));
        Assert.Equal(Paint(charging), Paint(charging with { FullyCharged = true }, .5, true));
        Assert.Equal(vector, Paint(original));
    }

    [Fact]
    public void PowerStateAndPictogramUpdateWithoutStaleFrames()
    {
        using var glyphs = new WidgetGlyphs();
        using var bitmap = new SKBitmap(32, 32);
        using var canvas = new SKCanvas(bitmap);
        SKColor[] Render(DeviceStatus? device, float opacity = 1)
        {
            canvas.Clear(SKColors.Transparent);
            glyphs.Draw(canvas, device, 16, 16, 32, false, opacity);
            return bitmap.Pixels;
        }

        var normal = Render(Mouse);
        Assert.NotEqual(normal, Render(Mouse with { Kind = "keyboard" }));
        Assert.NotEqual(normal, Render(null));
        Assert.Contains(Render(Mouse with { Level = 10 }), p => p.Alpha > 150 && p.Red > p.Green);
        foreach (int? level in new int?[] { null, 0, 40 })
        {
            var charging = Mouse with { Level = level, Charging = true };
            Assert.Contains(Render(charging), p => p.Alpha > 150 && p.Green > p.Red);
            Assert.Equal(Render(charging with { Charging = false }), Render(charging with { ChargingKnown = false }));
        }
        foreach (int invalid in new[] { -1, 101 })
            Assert.Equal(Render(Mouse with { Level = null }), Render(Mouse with { Level = invalid }));
        Assert.InRange(Render(Mouse, .5f).Max(p => p.Alpha), 100, 128);
        Assert.Equal(normal, Render(Mouse));
    }
}
