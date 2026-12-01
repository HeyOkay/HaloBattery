using System.Runtime.InteropServices.WindowsRuntime;
using System.Text.Json;
using Microsoft.UI.Xaml.Media.Imaging;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;
using Windows.Graphics.Imaging;

namespace HaloBattery.Settings;

// Opt-in QA fixture output only. RenderTargetBitmap reads this card's own XAML
// visual tree, never the desktop or other applications. Excluded from shipping.
public sealed partial class BatteryDayWindow
{
    private bool dayCaptureQueued;

    private void QueueDayVerificationCapture()
    {
        if (dayCaptureQueued || closed) return;
        var args = Environment.GetCommandLineArgs();
        int at = Array.IndexOf(args, "--verify-dir");
        if (!args.Contains("--verify-day") || at < 0 || at + 1 >= args.Length) return;
        var directory = Path.GetFullPath(args[at + 1]);
        // QA artifacts must have an explicit D: destination; never use a profile.
        if (!Path.IsPathFullyQualified(directory) || !directory.StartsWith("D:\\", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Day verification requires an explicit D: output directory.");
        dayCaptureQueued = true;
        DispatcherQueue.TryEnqueue(async () =>
        {
            try
            {
                await Task.Delay(180);
                if (closed || closePending || !surface.IsLoaded) return;
                surface.UpdateLayout();
                var dpi = surface.XamlRoot.RasterizationScale;
                // Snapshot before RenderAsync/PNG flushing yields: deactivation
                // may destroy this visual tree while the frame is being encoded.
                double width = surface.ActualWidth, height = surface.ActualHeight;
                double summaryHeight = summary.ActualHeight;
                int bars = model.Bins.Length;
                string regularSource = regular.Source, mediumSource = medium.Source, key = model.Key;
                double ProbeWidth(FontFamily family)
                {
                    var probe = new Microsoft.UI.Xaml.Controls.TextBlock
                    {
                        Text = "WLmouse Beast X Max 65% 16:00", FontSize = 13, FontFamily = family,
                    };
                    probe.Measure(new(double.PositiveInfinity, double.PositiveInfinity));
                    return probe.DesiredSize.Width;
                }
                double latinWidth = ProbeWidth(regular);
                double googleWidth = ProbeWidth(new("ms-appx:///Assets/DayFonts/GoogleSans-400.ttf#Google Sans"));
                double systemWidth = ProbeWidth(new("Segoe UI"));
                bool googleFirst = regularSource.StartsWith("ms-appx:///Assets/DayFonts/GoogleSans-400.ttf#Google Sans", StringComparison.Ordinal)
                    && mediumSource.StartsWith("ms-appx:///Assets/DayFonts/GoogleSans-500.ttf#Google Sans Medium", StringComparison.Ordinal)
                    && Math.Abs(latinWidth - googleWidth) < .01
                    && Math.Abs(latinWidth - systemWidth) > .1;
                bool light = model.Light;
                string backdrop = SystemBackdrop is ContextMenuBackdrop nativeBackdrop && nativeBackdrop.AcrylicEnabled ? "ContextMenuAcrylic" : "SolidFallback";
                bool infoCentered = false;
                if (infoButton.Content is FrameworkElement infoGlyph)
                {
                    var bounds = infoGlyph.TransformToVisual(infoButton).TransformBounds(new Rect(0, 0, infoGlyph.ActualWidth, infoGlyph.ActualHeight));
                    infoCentered = Math.Abs(bounds.X + bounds.Width / 2 - infoButton.ActualWidth / 2) < .6
                        && Math.Abs(bounds.Y + bounds.Height / 2 - infoButton.ActualHeight / 2) < .6;
                }
                var outside = new List<string>();
                void CheckBounds(DependencyObject parent)
                {
                    for (int index = 0; index < VisualTreeHelper.GetChildrenCount(parent); index++)
                    {
                        var child = VisualTreeHelper.GetChild(parent, index);
                        if (child is FrameworkElement element && element.Visibility == Visibility.Visible && element.ActualWidth > 0 && element.ActualHeight > 0)
                        {
                            var bounds = element.TransformToVisual(surface).TransformBounds(new Rect(0, 0, element.ActualWidth, element.ActualHeight));
                            if (bounds.Left < -1 || bounds.Top < -1 || bounds.Right > width + 1 || bounds.Bottom > height + 1)
                                outside.Add(element.GetType().Name + ": " + bounds);
                        }
                        CheckBounds(child);
                    }
                }
                CheckBounds(surface);
                bool widthPassed = Math.Abs(width - 360) <= 1;
                var image = new RenderTargetBitmap();
                await image.RenderAsync(surface);
                var pixels = await image.GetPixelsAsync();
                Directory.CreateDirectory(directory);
                using (var file = new FileStream(Path.Combine(directory, "day.png"), FileMode.Create, FileAccess.ReadWrite, FileShare.None))
                using (var stream = file.AsRandomAccessStream())
                {
                    var encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, stream);
                    encoder.SetPixelData(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied,
                        (uint)image.PixelWidth, (uint)image.PixelHeight, 96 * dpi, 96 * dpi, pixels.ToArray());
                    await encoder.FlushAsync();
                }
                if (args.Contains("--verify-day-window"))
                    await FixtureWindowCapture.CaptureAsync(hwnd, Path.Combine(directory, "day-window.png"));
                using var metrics = new FileStream(Path.Combine(directory, "day-metrics.json"), FileMode.Create, FileAccess.Write, FileShare.None);
                using var writer = new Utf8JsonWriter(metrics, new() { Indented = true });
                writer.WriteStartObject();
                writer.WriteNumber("width_dip", width); writer.WriteNumber("height_dip", height);
                writer.WriteNumber("dpi_scale", dpi); writer.WriteNumber("pixel_width", image.PixelWidth); writer.WriteNumber("pixel_height", image.PixelHeight);
                writer.WriteNumber("summary_height", summaryHeight); writer.WriteNumber("bars", bars);
                writer.WriteNumber("plot_height_dip", PlotHeight);
                writer.WriteString("backdrop", backdrop); writer.WriteBoolean("info_icon_centered", infoCentered);
                writer.WriteString("regular_font", regularSource); writer.WriteString("medium_font", mediumSource);
                writer.WriteNumber("latin_width", latinWidth); writer.WriteNumber("google_only_width", googleWidth);
                writer.WriteNumber("system_font_width", systemWidth); writer.WriteBoolean("google_sans_primary_passed", googleFirst);
                writer.WriteString("key", key); writer.WriteBoolean("light", light);
                writer.WriteBoolean("closed_after_frame", closed);
                writer.WriteBoolean("debug_day_pinned", debugDayPinned);
                writer.WriteBoolean("width_360_passed", widthPassed);
                writer.WriteBoolean("clock_removed", true);
                writer.WriteNumber("axis_font_size_dip", AxisFontSize);
                writer.WriteString("outer_corner_policy", "DWM_ROUND_CONTEXT_MENU");
                writer.WriteNumber("border_thickness_dip", surface.BorderThickness.Left);
                writer.WriteBoolean("all_child_bounds_inside", outside.Count == 0);
                writer.WriteStartArray("outside_children"); foreach (var child in outside) writer.WriteStringValue(child); writer.WriteEndArray();
                writer.WriteEndObject(); writer.Flush();
                if (!widthPassed || outside.Count > 0 || !googleFirst || !infoCentered) throw new InvalidOperationException("Day card geometry or font selection failed; see day-metrics.json.");
            }
            catch (Exception error)
            {
                Directory.CreateDirectory(directory);
                await File.WriteAllTextAsync(Path.Combine(directory, "day-capture-error.txt"), error.ToString());
            }
        });
    }
}
