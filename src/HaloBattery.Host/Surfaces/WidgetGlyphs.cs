using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Presentation;
using HaloBattery.Core.Rendering;
using SkiaSharp;

namespace HaloBattery.Host.Surfaces;

internal sealed record WidgetIcon(IconRenderOptions Options, ReadOnlyMemory<byte> Symbol, bool Animate,
    bool ShowCaption = false)
{
    internal bool Pulses => Animate && Options is { Charging: true, Online: true, FullyCharged: false };
}

internal sealed class WidgetGlyphs : IDisposable
{
    private readonly Dictionary<(IconRenderOptions Options, int Pixels, bool Standard, ReadOnlyMemory<byte> Symbol), SKBitmap> icons = [];
    private SKSurface? high, reduced;
    private SKBitmap? scratch, symbol;

    private SKBitmap Cache((IconRenderOptions Options, int Pixels, bool Standard, ReadOnlyMemory<byte> Symbol) key, SKBitmap bitmap)
    {
        if (icons.Count == 16)
        {
            var oldest = icons.First();
            icons.Remove(oldest.Key);
            oldest.Value.Dispose();
        }
        icons.Add(key, bitmap);
        return bitmap;
    }

    // Only the finite set of reviewed Day pictograms is retained, independent of DPI and device count.
    private readonly Dictionary<string, SKPath[]> paths = new(StringComparer.Ordinal);
    private readonly SKPaint paint = new()
    {
        IsAntialias = true, StrokeCap = SKStrokeCap.Round, StrokeJoin = SKStrokeJoin.Round
    };

    // Bolt from assets/app-icon-header-dark.svg, centered in the original 1024-unit view.
    private readonly SKPath bolt = SKPath.ParseSvgPathData(
        "M578 300 C588 286 610 291 606 310 L566 455 L637 453 C650 453 655 465 647 476 " +
        "L439 745 C428 760 414 752 419 737 L462 567 L383 570 C370 571 365 558 375 547 Z")!;

    // Scale the canonical Thin geometry to arbitrary physical pixels, including fractional DPI.
    internal static (float StrokeWidth, float Radius) Thin(int pixels) => Ring(pixels, false);

    private static (float StrokeWidth, float Radius) Ring(int pixels, bool classic)
    {
        var ring = IconRenderer.RingGeometry(32, classic);
        return (ring.StrokeWidth * pixels / 32, ring.Radius * pixels / 32);
    }

    private IconRenderer? numbers;
    private readonly Dictionary<(int Level, int Size, bool Light), SKBitmap> captions = [];

    private SKBitmap Caption(int level, int size, bool light)
    {
        var key = (level, size, light);
        if (captions.TryGetValue(key, out var cached)) return cached;
        if (captions.Count >= 32)
        {
            var oldest = captions.First();
            captions.Remove(oldest.Key);
            oldest.Value.Dispose();
        }
        var image = (numbers ??= new()).RenderPercentageLabel(level, size, light);
        captions.Add(key, image);
        return image;
    }

    private static float Opacity(WidgetReveal reveal, bool pressed, bool light) =>
        Math.Min(1, reveal.Opacity) * (pressed ? (light ? 158f / 228 : 197f / 255) : 1);

    internal void DrawButton(SKCanvas canvas, DeviceStatus? device, float cx, WidgetLayout grid,
        bool light, WidgetReveal reveal, bool pressed, int sizeDip, WidgetIcon? icon, double phase)
    {
        if (reveal.Opacity <= 0) return;
        float scale = grid.Height / 60f;
        int pixels = grid.Glyph;
        float cy = grid.Height / 2f;
        int size = grid.CaptionSize;
        // #943: a row whose polling is paused (a keyboard asked only after typing, e.g. the Lofree Hyzen, ATK or
        // MCHOSE K99) keeps its held level with Online=false. The caption uses the widget's one live-row rule
        // (DeviceLiveRow, also One Ring's selection); a truly offline row keeps no caption.
        if (size > 0 && icon is { ShowCaption: true } && device is { Level: >= 0 and <= 100 } && DeviceLiveRow.ShownAsLive(device) &&
            icon.Options is not { Percentage: true, RingOnly: false })
        {
            // Reserve the ink band only. The transparent square shares the ring's
            // translation, sampling, press and focus effects, including during drag.
            int ink = (size * 68 + 255) / 256;
            int gap = Math.Max(1, grid.Radius / 2);
            pixels = Math.Min(pixels, grid.Height - 2 * grid.Inset - ink - gap - 2);
            int top = (grid.Height - pixels - gap - ink) / 2;
            cy = top + pixels / 2f;
            float left = MathF.Round(cx - size / 2f) + reveal.X * scale;
            float y = top + pixels + gap + (ink - size) / 2 + reveal.Y * scale;
            var caption = Caption(device.Level.Value, size, light);
            DrawBitmap(canvas, caption, SKRect.Create(left, y, size, size),
                Opacity(reveal, pressed, light) * reveal.Symbol, reveal.Blur * scale, reveal.X != 0 || reveal.Y != 0);
        }
        Draw(canvas, device, cx, cy, pixels, light, reveal, icon?.Options.LowThreshold ?? 20, scale,
            pressed, sizeDip, icon, phase);
    }

    internal void Draw(SKCanvas canvas, DeviceStatus? device, float cx, float cy, int pixels, bool light, float opacity, int low = 20) =>
        Draw(canvas, device, cx, cy, pixels, light, new WidgetReveal(opacity), low, 1, false);

    internal void Draw(SKCanvas canvas, DeviceStatus? device, float cx, float cy, int pixels, bool light,
        WidgetReveal reveal, int low, float motionScale, bool pressed, int sizeDip = 16,
        WidgetIcon? icon = null, double phase = 0)
    {
        if (pixels <= 0 || reveal.Opacity <= 0) return;
        float opacity = Opacity(reveal, pressed, light);
        var options = icon?.Options ?? new IconRenderOptions(
            device is { Level: >= 0 and <= 100 } ? device.Level : null,
            device is { Online: true, ChargingKnown: true, Charging: true }, device is null || DeviceLiveRow.ShownAsLive(device),
            pixels, device is null ? "" : DevicePresentationKind.Automatic(device), light, low);
        // Standard keeps its original weight even when DPI makes it as
        // large in pixels as a Medium or Large glyph on another display.
        var art = new Artwork(options, device is null, sizeDip == 16, icon?.Symbol ?? default,
            icon?.Pulses == true ? phase : 0);

        // Align the outside edges to whole pixels for even and odd physical sizes.
        float half = pixels / 2f;
        cx = MathF.Round(cx - half) + half;
        cy = MathF.Round(cy - half) + half;
        cx += reveal.X * motionScale;
        cy += reveal.Y * motionScale;
        float sigma = reveal.Blur * motionScale;
        var bounds = new SKRect(cx - half, cy - half, cx + half, cy + half);
        var bitmap = BalancedPixels(art, pixels, reveal);
        DrawBitmap(canvas, bitmap, bounds, opacity, sigma, reveal.X != 0 || reveal.Y != 0);
    }

    private readonly record struct Artwork(IconRenderOptions Options, bool Placeholder, bool Standard,
        ReadOnlyMemory<byte> Symbol, double Phase);

    // Render every widget size at 4x, then average the 16
    // premultiplied samples per pixel. Only complete icons enter the cache.
    private SKBitmap BalancedPixels(Artwork art, int pixels, WidgetReveal reveal)
    {
        bool complete = !art.Placeholder && art.Phase == 0 && reveal.Sweep == 1 && reveal.Symbol == 1;
        var key = (art.Options, pixels, art.Standard, art.Symbol);
        if (complete && icons.TryGetValue(key, out var cached)) return cached;

        const int factor = 4;
        if (scratch?.Width != pixels)
        {
            DisposeRasters();
            var info = new SKImageInfo(pixels, pixels, SKColorType.Bgra8888, SKAlphaType.Premul);
            high = SKSurface.Create(info.WithSize(pixels * factor, pixels * factor));
            scratch = new SKBitmap(info);
            reduced = SKSurface.Create(info, scratch.GetPixels(), scratch.RowBytes);
        }
        var canvas = high!.Canvas;
        canvas.Clear(SKColors.Transparent);
        canvas.Save();
        canvas.Scale(factor);
        DrawVector(canvas, art, pixels, pixels / 2f, pixels / 2f, reveal);
        canvas.Restore();
        NativeSurfaceRaster.DownsampleBox(high, reduced!, factor);
        scratch.NotifyPixelsChanged();
        return complete ? Cache(key, scratch.Copy(SKColorType.Bgra8888)) : scratch;
    }

    private void DrawVector(SKCanvas canvas, Artwork art, int pixels, float cx, float cy, WidgetReveal reveal)
    {
        var (options, placeholder, standard, layer, phase) = art;
        bool light = options.LightTaskbar;
        int? level = options.Online ? options.Level : null;
        bool charging = options.Online && options.Charging;
        bool active = placeholder || level.HasValue || charging || options.Online && options.ForceActive;
        SKColor track = light ? SKColors.Black : SKColors.White;
        // Match tray white in the dark theme. On a light taskbar only Standard
        // needs full black, since its antialiased strokes are the narrowest.
        SKColor foreground = active && (!light || standard) ? track
            : light ? new SKColor(31, 29, 30) : new SKColor(224, 226, 225);
        SKColor arc = placeholder ? foreground : options.Ring.Arc(level, charging, options.LowThreshold, foreground);
        paint.Style = SKPaintStyle.Stroke;
        var (stroke, radius) = Ring(pixels, options.ClassicRing);
        paint.StrokeWidth = standard ? stroke : stroke * .91f;
        paint.Color = track.WithAlpha((byte)(active ? 64 : 40));
        canvas.DrawCircle(cx, cy, radius, paint);

        bool spinner = charging && level is null;
        float sweep = (placeholder ? 270 : spinner ? 90 : level.GetValueOrDefault() * 3.6f) * reveal.Sweep;
        byte alpha = charging && !spinner ? (byte)(255 * IconRenderer.BreathLevel(phase))
            : (byte)(arc == foreground ? 230 : 255);
        paint.Color = arc.WithAlpha(alpha);
        if (sweep >= 360)
            canvas.DrawCircle(cx, cy, radius, paint);
        else if (sweep > 0)
            canvas.DrawArc(new SKRect(cx - radius, cy - radius, cx + radius, cy + radius),
                spinner ? -90 + (float)phase * 360 : -90, sweep, false, paint);

        if (options.RingOnly || reveal.Symbol <= 0) return;
        if (!layer.IsEmpty)
        {
            // Composite the same center for every reveal frame, including Ring Trace.
            symbol ??= new SKBitmap(80, 80, SKColorType.Rgba8888, SKAlphaType.Unpremul);
            layer.Span.CopyTo(symbol.GetPixelSpan());
            symbol.NotifyPixelsChanged();
            float half = pixels / 2f;
            DrawBitmap(canvas, symbol, new(cx - half, cy - half, cx + half, cy + half),
                reveal.Symbol, 0, true);
            return;
        }
        canvas.Save();
        canvas.Translate(cx, cy);
        if (placeholder || (charging && level is null or 0))
        {
            // Show charging even when there is no measurable arc.
            paint.Style = SKPaintStyle.Fill;
            canvas.Scale(pixels / 810f);
            canvas.Translate(-512, -512);
            paint.Color = paint.Color.WithAlpha((byte)MathF.Round(paint.Color.Alpha * reveal.Symbol));
            canvas.DrawPath(bolt, paint);
        }
        else
        {
            string glyph = NativeDayRenderer.DeviceKind(options.Kind);
            if (!paths.TryGetValue(glyph, out var vectors))
                paths.Add(glyph, vectors = NativeDayLucide.Paths(glyph));
            float scale = pixels * (options.ClassicRing ? .62f : .7f) / 24;
            canvas.Scale(scale);
            canvas.Translate(-12, -12);
            paint.StrokeWidth = standard ? Math.Max(2, 1 / scale) : 1.72f;
            paint.Color = foreground.WithAlpha((byte)MathF.Round((active ? 230 : 100) * reveal.Symbol));
            foreach (var path in vectors) canvas.DrawPath(path, paint);
        }
        canvas.Restore();
    }

    private void DrawBitmap(SKCanvas canvas, SKBitmap bitmap, SKRect bounds, float opacity, float sigma, bool moving)
    {
        using var blur = sigma > 0 ? SKImageFilter.CreateBlur(sigma, sigma) : null;
        paint.ImageFilter = blur;
        paint.Style = SKPaintStyle.Fill;
        paint.Color = SKColors.White.WithAlpha((byte)MathF.Round(255 * opacity));
        canvas.DrawBitmap(bitmap, bounds,
            new SKSamplingOptions(moving ? SKFilterMode.Linear : SKFilterMode.Nearest), paint);
        paint.ImageFilter = null;
    }

    private void DisposeRasters()
    {
        high?.Dispose();
        reduced?.Dispose();
        scratch?.Dispose();
    }

    public void Dispose()
    {
        DisposeRasters();
        foreach (var vectors in paths.Values)
            foreach (var path in vectors) path.Dispose();
        paths.Clear();
        foreach (var icon in icons.Values) icon.Dispose();
        icons.Clear();
        foreach (var caption in captions.Values) caption.Dispose();
        captions.Clear();
        numbers?.Dispose();
        symbol?.Dispose();
        bolt.Dispose();
        paint.Dispose();
    }
}
