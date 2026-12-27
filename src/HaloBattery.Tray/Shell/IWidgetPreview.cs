using System.Text.Json.Nodes;
using HaloBattery.Core.Config;
using HaloBattery.Core.Rendering;
using SkiaSharp;

namespace HaloBattery.Tray.Shell;

/// <summary>Global widget preferences only. Samples have no device-specific overrides.</summary>
public readonly record struct WidgetPreviewStyle(RingColor Ring, int LowThreshold, bool Classic, string Animation)
{
    public static WidgetPreviewStyle FromConfig(JsonObject config)
    {
        var preferences = new TrayPreferences(config);
        if (RingColorSettings.Mode(config) == "accent") preferences.WindowsAccent = WindowsAccentColor.Read();
        return new(preferences.Ring, Math.Clamp(preferences.Integer("low", 20), 0, 100),
            preferences.Text("ring_style") == "classic", preferences.Text("widget_animation", ConfigStore.DefaultWidgetAnimation));
    }
}

/// <summary>Draws a widget sample in the Settings process without creating a taskbar window.</summary>
public interface IWidgetPreview : IDisposable
{
    // True while the hover transition needs another frame.
    bool Draw(SKCanvas canvas, uint dpi, bool light, bool all, bool hovered, bool animate,
        double milliseconds, WidgetPreviewStyle style);
}
