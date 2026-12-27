using HaloBattery.Core.Abstractions;
using HaloBattery.Tray.Shell;
using HaloBattery.Core.Localization;
using HaloBattery.Core.Rendering;
using HaloBattery.Host.Surfaces;
using SkiaSharp;

namespace HaloBattery.Tests;

public sealed class WhatsNewWidgetTests
{
    [Fact]
    public void EveryRegisteredCatalogProvidesTheWidgetOfferWithoutFallback()
    {
        foreach (var language in new Localizer().Languages.Values)
            foreach (var key in new[] { "whatsnew.widget_title", "whatsnew.widget_hint", "whatsnew.widget_error",
                "settings.widget_one_ring", "settings.widget_all", "settings.widget_one_ring_hint", "settings.widget_all_hint" })
                Assert.False(string.IsNullOrWhiteSpace(language.Messages[key]?.GetValue<string>()), $"{language.Code}: {key}");
    }

    [Theory]
    [InlineData(96, true)]
    [InlineData(120, false)]
    [InlineData(144, true)]
    [InlineData(192, false)]
    public void SingleRingMatchesTaskbarPixelsAndAllDevicesKeepsTheSameAnchor(int dpi, bool light)
    {
        using var sample = new WidgetPreview();
        using var reference = new WidgetGlyphs();
        using var bitmap = new SKBitmap(132 * dpi / 96, 44 * dpi / 96);
        using var canvas = new SKCanvas(bitmap);
        var layout = WidgetLayout.Measure(24, (uint)dpi, bitmap.Height);
        var device = new DeviceStatus("mouse", "Mouse", 26, Kind: "mouse");
        var icon = new WidgetIcon(new(26, Size: 24, Kind: "mouse", LightTaskbar: light,
            Ring: RingColor.ByLevel), default, false);
        canvas.Clear(SKColors.Transparent);
        reference.DrawButton(canvas, device, bitmap.Width / 2f, layout, light, new(1), false, 24, icon, 0);
        var expected = bitmap.Bytes;
        Assert.Contains(expected, value => value != 0);
        Assert.False(sample.Draw(canvas, (uint)dpi, light, false, false, true, 0, new(RingColor.ByLevel, 20, false, "focus")));
        Assert.Equal(expected, bitmap.Bytes);
        Assert.False(sample.Draw(canvas, (uint)dpi, light, true, false, true, 0, new(RingColor.ByLevel, 20, false, "focus")));
        var all = bitmap.Bytes;
        Assert.NotEqual(expected, all);
        for (int y = 0; y < bitmap.Height; y++)
        {
            int offset = y * bitmap.RowBytes + (bitmap.Width - layout.Glyph) / 2 * 4;
            Assert.True(all.AsSpan(offset, layout.Glyph * 4).SequenceEqual(expected.AsSpan(offset, layout.Glyph * 4)));
        }
    }

    [Theory]
    [InlineData("default", 0xFFFFFF)]
    [InlineData("custom", 0x3366DD)]
    [InlineData("level", 0x10C450)]
    public void PreviewHonoursProfileColoursAndChangesCachedGlyphs(string mode, int rgb)
    {
        using var sample = new WidgetPreview();
        using var bitmap = new SKBitmap(264, 88);
        using var canvas = new SKCanvas(bitmap);
        var config = new System.Text.Json.Nodes.JsonObject
        {
            ["ring_color"] = mode, ["ring_color_custom"] = "#3366DD",
            ["ring_style"] = "classic", ["low"] = 12, ["widget_animation"] = "rise"
        };
        var style = WidgetPreviewStyle.FromConfig(config);
        Assert.True(style.Classic);
        Assert.Equal(12, style.LowThreshold);
        Assert.Equal("rise", style.Animation);
        sample.Draw(canvas, 192, false, true, false, false, 0, style);
        Assert.Contains(bitmap.Pixels, pixel => pixel.Alpha >= 230 && ((uint)pixel & 0xFFFFFF) == rgb);
        config["low"] = 30;
        sample.Draw(canvas, 192, false, true, false, false, 0, WidgetPreviewStyle.FromConfig(config));
        Assert.Contains(RingColor.LowRed, bitmap.Pixels);
    }

    [Theory]
    [InlineData("focus")]
    [InlineData("rise")]
    [InlineData("slide")]
    [InlineData("trace")]
    public void HoverRevealsAllDevicesThenReturnsToRestAndStopsRendering(string animation)
    {
        using var sample = new WidgetPreview();
        using var bitmap = new SKBitmap(165, 55);
        using var canvas = new SKCanvas(bitmap);
        bool Draw(int time, bool over, bool animate = true, bool all = false) =>
            sample.Draw(canvas, 120, false, all, over, animate, time, new(RingColor.Default, 20, false, animation));

        Assert.False(Draw(0, false));
        var one = bitmap.Bytes;
        Assert.True(Draw(10, true));
        Assert.True(Draw(120, true));
        var middle = bitmap.Bytes;
        Assert.NotEqual(one, middle);
        Assert.False(Draw(400, true));
        var expanded = bitmap.Bytes;
        Assert.NotEqual(middle, expanded);
        Assert.False(Draw(400, false, all: true));
        Assert.Equal(expanded, bitmap.Bytes);
        Assert.True(Draw(410, false));
        Assert.Equal(expanded, bitmap.Bytes);
        Assert.True(Draw(410 + WidgetMotion.CloseDelay, false));
        Assert.False(Draw(1100, false));
        Assert.Equal(one, bitmap.Bytes);
        Assert.False(Draw(1110, true, false));
        Assert.Equal(expanded, bitmap.Bytes);
    }
}
