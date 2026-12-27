using HaloBattery.Core.Abstractions;
using HaloBattery.Tray.Shell;
using SkiaSharp;

namespace HaloBattery.Host.Surfaces;

/// <summary>Runs the actual taskbar glyph and reveal pipeline on a caller-owned transparent canvas.</summary>
public sealed class WidgetPreview : IWidgetPreview
{
    private readonly WidgetGlyphs glyphs = new();
    private readonly WidgetMotion motion = new();
    private const int Size = 24;
    private static readonly DeviceStatus[] Samples =
    [
        new("mouse", "Mouse", 26, Kind: "mouse"),
        new("headset", "Headset", 65, Kind: "headset"),
        new("keyboard", "Keyboard", 88, Kind: "keyboard")
    ];

    private WidgetIcon[] icons = [];
    private (WidgetPreviewStyle Style, bool Light) current;

    public bool Draw(SKCanvas canvas, uint dpi, bool light, bool all, bool hovered, bool animate,
        double milliseconds, WidgetPreviewStyle style)
    {
        canvas.Clear(SKColors.Transparent);
        var bounds = canvas.DeviceClipBounds;
        var grid = WidgetLayout.Measure(Size, dpi, bounds.Height);
        if (icons.Length == 0 || current != (style, light))
        {
            current = (style, light);
            icons = new WidgetIcon[Samples.Length];
            for (int i = 0; i < Samples.Length; i++)
            {
                var device = Samples[i];
                icons[i] = new(new(device.Level, Size: Size, Kind: device.Kind, LightTaskbar: light,
                    LowThreshold: style.LowThreshold, ClassicRing: style.Classic, Ring: style.Ring), default, false);
            }
        }
        if (!all)
        {
            motion.Animation = WidgetMotion.ParseAnimation(style.Animation);
            motion.Update(milliseconds, hovered, false, false, animate, Samples.Length);
        }
        // Keep the example's lowest charge centered while revealing its neighbours.
        for (int i = 0; i < Samples.Length; i++)
        {
            float x = bounds.Width / 2f + (i == 0 ? 0 : i == 1 ? grid.Pitch : -grid.Pitch);
            var reveal = all ? new WidgetReveal(1) : motion.Sample(i);
            glyphs.DrawButton(canvas, Samples[i], x, grid, light, reveal, false, Size, icons[i], 0);
        }
        return !all && (motion.Moving || !hovered && motion.Expanded);
    }

    public void Dispose() => glyphs.Dispose();
}
