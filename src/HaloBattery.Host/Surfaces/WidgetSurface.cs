using System.ComponentModel;
using System.Runtime.InteropServices;
using SkiaSharp;
using static HaloBattery.Host.Surfaces.NativeSurfaceInterop;

namespace HaloBattery.Host.Surfaces;

/// <summary>One reusable, premultiplied software surface.</summary>
internal sealed class WidgetSurface : IDisposable
{
    private readonly nint dc, dib, previous, pixels;
    private readonly SKSurface raster;
    private WidgetMaterial? material;
    private int margin = 3;
    internal int Width { get; }
    internal int Height { get; }
    internal bool Sampled { get; private set; }
    internal SKCanvas Canvas => raster.Canvas;
    internal SKPixmap PeekPixels() => raster.PeekPixels() ?? throw new InvalidOperationException("Widget raster unavailable.");

    internal WidgetSurface(int width, int height)
    {
        Width = width;
        Height = height;
        // Material storage is allocated only if Explorer buttons overlap.
        var info = new BITMAPINFO { Size = 40, Width = width, Height = -height, Planes = 1, BitCount = 32 };
        try
        {
            dc = CreateCompatibleDC(0);
            if (dc == 0) throw new Win32Exception();
            dib = CreateDIBSection(dc, ref info, 0, out pixels, 0, 0);
            if (dib == 0) throw new Win32Exception();
            previous = SelectObject(dc, dib);
            if (previous == 0 || previous == -1) throw new Win32Exception();
            raster = SKSurface.Create(new(width, height, SKColorType.Bgra8888, SKAlphaType.Premul), pixels, width * 4)
                ?? throw new InvalidOperationException("Widget raster unavailable.");
        }
        catch { Dispose(); throw; }
    }

    [DllImport("gdi32")] private static extern bool BitBlt(nint dst, int x, int y, int w, int h,
        nint src, int sx, int sy, uint operation);
    [DllImport("gdi32")] private static extern bool GdiFlush();

    internal unsafe void Sample(int x, int y, bool light, bool transparent, bool preview,
        int inset, bool collapsed)
    {
        margin = Math.Max(3, Math.Min(inset, Height / 12));
        material ??= new(Width, Height);
        bool learn = collapsed && transparent && !material.Calibrated;
        Sampled = false;
        nint screen = preview ? 0 : GetDC(0);
        if (screen != 0)
        {
            try
            {
                // Only sample the footprint once while closed. During animation
                // and while open, never read our own rings back into the tint.
                bool Read(int row, int rows) =>
                    BitBlt(dc, 0, row, Width, rows, screen, x, y + row, 0x00CC0020);
                Sampled = (learn ? Read(2, Height - 4)
                    : Read(2, margin - 2) && Read(Height - margin, margin - 2)) && GdiFlush();
            }
            finally { ReleaseDC(0, screen); }
        }
        var buffer = new Span<SKColor>((void*)pixels, Width * Height);
        if (Sampled) material.Update(buffer, margin, transparent, learn);
        else Array.Fill(material.Colors, light ? new SKColor(249, 249, 249) : new SKColor(44, 44, 44));
        buffer.Clear();
    }

    internal static float Fade(float distance, int length)
    {
        float t = Math.Clamp(distance / Math.Max(1, length), 0, 1);
        return t * t * (3 - 2 * t);
    }

    // Only the intersection with Explorer buttons needs to obscure pixels.
    // Fall back to the full mask if a shell build has no task-list provider.
    internal static float Coverage(int fromRight, int strip, int fade, int free)
    {
        if (free >= strip + fade || fromRight >= strip + fade) return 0;
        float left = fromRight < strip ? 1 : Fade(strip + fade - fromRight, fade);
        if (free <= 0) return left;
        int blend = Math.Max(1, fade / 2);
        return left * Fade(fromRight - free + blend, blend);
    }

    internal static float MaskOpacity(int fromRight, int pitch, int count, int fade, int free, WidgetMotion motion)
    {
        float collapsed = Coverage(fromRight, pitch, 0, free);
        if (count <= 1 || motion.Progress == 0) return collapsed;
        if (motion.PairOnly) count = Math.Min(count, 2);
        float expanded = Coverage(fromRight, pitch * count, fade, free);
        double slot = Math.Clamp((fromRight + .5) / pitch - .5, 1, count - 1);
        return collapsed + (expanded - collapsed) * motion.Reveal(slot);
    }

    internal unsafe void Background(int strip, int pitch, int count, int free, bool light, WidgetMotion motion)
    {
        // Keep the sample lines clear, even between redraws. Alpha 1 extends
        // the clickable band through the vertical padding of the buttons.
        var buffer = new Span<uint>((void*)pixels, Width * Height);
        buffer.Clear();
        int left = Width - strip;
        // Layered windows pass zero-alpha pixels through to Explorer. One
        // coverage step keeps the complete slot interactive and preserves
        // the actual taskbar grain, blur and changing tint in empty space.
        uint hit = light ? 0x01010101u : 0x01000000u;
        for (int y = 0; y < Height; y++) buffer.Slice(y * Width + left, strip).Fill(hit);
        if (free >= Width || material is null) return;
        int fade = Width - pitch * count;
        for (int x = 0; x < Width; x++)
        {
            int alpha = (int)Math.Round(MaskOpacity(Width - x - 1, pitch, count, fade, free, motion) * 255);
            if (alpha == 0) continue;
            for (int y = margin; y < Height - margin; y++)
            {
                int index = y * Width + x;
                var color = material.Colors[index];
                int Channel(byte v) => (v * alpha + 127) / 255;
                buffer[index] = (uint)(alpha << 24 | Channel(color.Red) << 16 |
                    Channel(color.Green) << 8 | Channel(color.Blue));
            }
        }
    }

    // Integrate the circular edge across one pixel. Both arcs share a center,
    // so the rim and fill partition the same coverage even on the diagonal.
    private static float CornerCoverage(int x, int y, float radius, float inset)
    {
        float r = radius - inset;
        if (r <= 0) return 0;
        float dx = radius - Math.Max(x, y), dy = radius - Math.Min(x, y);
        const int strips = 8;
        float area = 0;
        for (int i = 0; i < strips; i++)
        {
            float u = Math.Max(0, dx - (i + .5f) / strips);
            float v = MathF.Sqrt(Math.Max(0, r * r - u * u));
            area += Math.Clamp(v - dy + 1, 0, 1);
        }
        return area / strips;
    }

    internal unsafe void Pill(float center, WidgetLayout grid, bool light, float fill, bool over, float opacity)
    {
        if (!over && fill <= 0) return;
        int w = grid.PillWidth, h = Height - 2 * grid.Inset;
        int left = (int)MathF.Floor(center - w / 2f + .5f);
        // Use the same outer arc at every glyph size. Only DPI and the
        // physical bounds of a compact taskbar can change the radius.
        float radius = Math.Min(grid.Radius * 1.2f, Math.Min(w, h) / 2f);
        float gradient = Math.Max(1, grid.Radius * .75f);
        int upper = light ? 15 : 26, lower = light ? 5 : 15;
        for (int y = 0; y < h; y++)
        {
            float t = Math.Clamp(((y + .5f) / gradient - .33f) / .67f, 0, 1);
            float rim = over ? upper + (lower - upper) * t : 0;
            var row = new Span<uint>((void*)pixels, Width * Height).Slice((y + grid.Inset) * Width + left, w);
            for (int x = 0; x < w; x++)
            {
                int dx = Math.Min(x, w - 1 - x), dy = Math.Min(y, h - 1 - y);
                float outer = 1, inside = dx == 0 || dy == 0 ? 0 : 1;
                if (dx < radius && dy < radius)
                {
                    outer = CornerCoverage(dx, dy, radius, 0);
                    inside = CornerCoverage(dx, dy, radius, 1);
                }
                float border = outer - inside;
                float white = fill * inside;
                int alpha = (int)MathF.Round((white + rim * border) * opacity);
                if (alpha == 0) continue;
                // The light theme uses a black rim, the dark theme a white one.
                int ink = light ? (int)MathF.Round(white * opacity) : alpha;
                uint background = row[x];
                int Blend(int channel, int source) =>
                    source + (((int)(background >> channel) & 255) * (255 - alpha) + 127) / 255;
                row[x] = (uint)(Blend(24, alpha) << 24 | Blend(16, ink) << 16 | Blend(8, ink) << 8 | Blend(0, ink));
            }
        }
    }

    internal void Present(nint hwnd, int left, int y, int width)
    {
        Canvas.Flush();
        var dest = new POINT(left, y);
        var size = new SIZE(width, Height);
        var source = new POINT(Width - width, 0);
        var blend = new BLEND { Alpha = 255, Format = 1 };
        if (!UpdateLayeredWindow(hwnd, 0, ref dest, ref size, dc, ref source, 0, ref blend, 2))
            throw new Win32Exception();
    }

    public void Dispose()
    {
        raster?.Dispose();
        if (previous != 0 && previous != -1) SelectObject(dc, previous);
        if (dib != 0) DeleteObject(dib);
        if (dc != 0) DeleteDC(dc);
    }
}
