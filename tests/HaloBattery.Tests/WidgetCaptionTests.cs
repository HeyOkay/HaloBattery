using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Rendering;
using HaloBattery.Host.Surfaces;
using SkiaSharp;

namespace HaloBattery.Tests;

public sealed class WidgetCaptionTests
{
    private static readonly DeviceStatus Mouse = new("mouse", "Mouse", 100, Kind: "mouse");

    [Theory]
    [InlineData(0)]
    [InlineData(5)]
    [InlineData(42)]
    [InlineData(100)]
    public void CaptionAndRingUseOneTypefaceAndIndependentMasks(int level)
    {
        int opens = 0;
        using var renderer = new IconRenderer(() => { opens++; return SKTypeface.FromFamilyName("Segoe UI", SKFontStyle.Bold); });
        var options = new IconRenderOptions(level, Percentage: true, Size: 20);
        var before = renderer.Render(options).BgraPremultiplied;
        using var white = renderer.RenderPercentageLabel(level, 38, false);
        using var black = renderer.RenderPercentageLabel(level, 38, true);
        Assert.Equal(1, opens);
        Assert.Equal(before, renderer.Render(options).BgraPremultiplied);
        Assert.Equal(1, renderer.CachedPercentageImageCount);
        Assert.Contains(white.Pixels, pixel => pixel.Alpha > 150 && pixel.Red == 255);
        Assert.Contains(black.Pixels, pixel => pixel.Alpha > 150 && pixel.Red == 0);
        Assert.Equal(white.Pixels.Select(p => p.Alpha), black.Pixels.Select(p => p.Alpha));
        // Each digit fits in an 8 px cell at this size. A suffix would extend past the band.
        int digits = level == 100 ? 3 : level >= 10 ? 2 : 1;
        int inset = 19 - 4 * digits;
        Assert.All(white.Pixels.Where((_, i) => i % 38 < inset || i % 38 >= 38 - inset), p => Assert.Equal(0, p.Alpha));
    }

    [Theory]
    [InlineData(96)]
    [InlineData(120)]
    [InlineData(144)]
    [InlineData(192)]
    public void LabelFitsBelowEachRingWithinItsHighlight(uint dpi)
    {
        using var glyphs = new WidgetGlyphs();
        foreach (int dip in new[] { 16, 20, 24 })
        foreach (int height in new[] { (int)dpi / 2, (int)dpi / 3 })
        {
            var grid = WidgetLayout.Measure(dip, dpi, height);
            using var image = new SKBitmap(grid.Pitch, height);
            using var canvas = new SKCanvas(image);
            canvas.Clear(SKColors.Transparent);
            var icon = new WidgetIcon(new(100), default, false, ShowCaption: true);
            glyphs.DrawButton(canvas, Mouse, grid.Pitch / 2f, grid, false, new(1), false, dip, icon, 0);
            canvas.Flush();
            int left = (grid.Pitch - grid.PillWidth + 1) / 2;
            var rows = new bool[height];
            for (int y = 0; y < height; y++)
            for (int x = 0; x < grid.Pitch; x++)
            {
                if (image.GetPixel(x, y).Alpha == 0) continue;
                Assert.InRange(y, grid.Inset, height - grid.Inset - 1);
                Assert.InRange(x, left, left + grid.PillWidth - 1);
                rows[y] = true;
            }
            Assert.Equal(2, Enumerable.Range(0, height).Count(y => rows[y] && (y == 0 || !rows[y - 1])));
        }
    }

    [Fact]
    public void SuppressesDuplicateUnknownOrStaleNumbersAndMovesWithTheGlyph()
    {
        var grid = WidgetLayout.Measure(20, 120, 60);
        using var glyphs = new WidgetGlyphs();
        using var image = new SKBitmap(100, 60);
        using var canvas = new SKCanvas(image);
        int Ink(DeviceStatus? device, WidgetReveal reveal, bool percent = false, int x = 6, bool caption = true)
        {
            canvas.Clear(SKColors.Transparent);
            var icon = new WidgetIcon(new(device?.Level, Online: device?.Online == true, Percentage: percent), default, false, caption);
            glyphs.DrawButton(canvas, device, 25, grid, false, reveal, false, 20, icon, 0);
            canvas.Flush();
            int sum = 0;
            for (int row = 44; row < 55; row++)
            for (int col = x; col < x + 38; col++) sum += image.GetPixel(col, row).Alpha;
            return sum;
        }
        Assert.Equal(0, Ink(null, new(1)));
        Assert.Equal(0, Ink(Mouse with { Level = null }, new(1)));
        Assert.Equal(0, Ink(Mouse with { Online = false }, new(1)));
        Assert.Equal(0, Ink(Mouse, new(1), percent: true));
        Assert.Equal(0, Ink(Mouse, new(0)));
        Assert.Equal(0, Ink(Mouse, new(1, Symbol: 0)));
        int normal = Ink(Mouse, new(1));
        Assert.True(normal > 0);
        Assert.Equal(0, Ink(Mouse, new(1), caption: false));
        Assert.True(Ink(Mouse with { Level = 0 }, new(1)) > 0);
        Assert.Equal(0, Ink(Mouse, new(1, X: 46)));
        Assert.Equal(normal, Ink(Mouse, new(1, X: 46), x: 52));
        Assert.InRange(Ink(Mouse, new(.5f)), normal * .48, normal * .52);
    }

    [Fact]
    public void APausedRowWithAHeldLevelDrawsItsCaptionAndRingLikeTheTrayDoes()
    {
        // #943: a keyboard asked only after typing (Lofree Hyzen, ATK, MCHOSE K99) is paused with Online=false and
        // its held level. The tray draws it as active; the widget dropped its number. Icon options come from the
        // tray's own TrayPreferences, as in TaskbarWidgetHost.
        var grid = WidgetLayout.Measure(20, 120, 60);
        var preferences = new HaloBattery.Tray.Shell.TrayPreferences(new System.Text.Json.Nodes.JsonObject());
        using var glyphs = new WidgetGlyphs();
        byte[] Draw(DeviceStatus device)
        {
            using var image = new SKBitmap(100, 60);
            using var canvas = new SKCanvas(image);
            canvas.Clear(SKColors.Transparent);
            var icon = new WidgetIcon(preferences.RenderOptions(device, 20, false, 0), default, false, ShowCaption: true);
            glyphs.DrawButton(canvas, device, 25, grid, false, new(1), false, 20, icon, 0);
            canvas.Flush();
            return image.Bytes;
        }
        static int Caption(byte[] bgra)
        {
            int sum = 0;
            for (int row = 44; row < 55; row++)
            for (int col = 6; col < 44; col++) sum += bgra[(row * 100 + col) * 4 + 3];
            return sum;
        }
        var keyboard = new DeviceStatus("lofree:0025", "Lofree HYZEN67", 83, Kind: "keyboard", ChargingKnown: false);
        var live = Draw(keyboard);
        Assert.True(Caption(live) > 0);
        var paused = Draw(keyboard with { Online = false, PollingPaused = true });
        Assert.True(Caption(paused) > 0);
        Assert.Equal(live, paused);   // "83" and the ring, in the normal (not greyed) style, as the tray icon shows it
        Assert.Equal(0, Caption(Draw(keyboard with { Online = false, PollingPaused = true, Level = null })));
        Assert.Equal(0, Caption(Draw(keyboard with { Online = false })));   // truly offline: as before
        Assert.Equal(0, Caption(Draw(keyboard with { Level = null })));
    }

    [Fact]
    public void RejectsInvalidCaptionValuesBeforeOpeningAFont()
    {
        using var renderer = new IconRenderer();
        Assert.Throws<ArgumentOutOfRangeException>(() => renderer.RenderPercentageLabel(-1, 38, false));
        Assert.Throws<ArgumentOutOfRangeException>(() => renderer.RenderPercentageLabel(101, 38, false));
        Assert.Throws<ArgumentOutOfRangeException>(() => renderer.RenderPercentageLabel(50, 0, false));
        Assert.False(renderer.PercentageFontLoaded);
    }
}
