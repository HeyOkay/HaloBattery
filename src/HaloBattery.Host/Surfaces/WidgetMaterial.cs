using System.Numerics;
using SkiaSharp;

namespace HaloBattery.Host.Surfaces;

// Estimate the tint independently of the fine, screen-anchored acrylic texture.
// No taskbar image is retained. The only learned detail is bounded grey noise.
internal sealed class WidgetMaterial(int width, int height)
{
    private const int Period = 256;
    private const sbyte Missing = sbyte.MinValue;
    private readonly Vector3[] top = new Vector3[width], bottom = new Vector3[width];
    private readonly sbyte[] grain = new sbyte[width * height];
    internal readonly SKColor[] Colors = new SKColor[width * height];
    internal bool Calibrated { get; private set; }

    internal void Update(ReadOnlySpan<SKColor> pixels, int margin, bool transparent, bool learn)
    {
        // Keep subpixel precision: rounding each column before interpolation
        // turns random variation in one scanline into visible vertical bands.
        int rows = margin - 2;
        var upper = pixels.Slice(2 * width, rows * width);
        var lower = pixels.Slice((height - margin) * width, rows * width);
        int radius = 2 * margin;
        for (int x = 0; x < width; x++)
        {
            top[x] = Average(upper, x, radius);
            bottom[x] = transparent ? Average(lower, x, radius) : top[x];
        }

        if (!transparent) Calibrated = false;
        if (transparent && !Calibrated)
        {
            Array.Fill(grain, Missing);
            if (learn)
            {
                // A clean repeat can supply the grain behind an icon. Reject
                // coloured or high contrast pixels, including button highlights.
                for (int y = margin; y < height - margin; y++)
                for (int x = 0; x < width; x++)
                {
                    int index = y * width + x;
                    var delta = Rgb(pixels[y * width + x]) - Tint(x, y, margin);
                    float min = Math.Min(delta.X, Math.Min(delta.Y, delta.Z));
                    float max = Math.Max(delta.X, Math.Max(delta.Y, delta.Z));
                    if (min >= -3.5f && max <= 3.5f && max - min <= 1.5f)
                        grain[index] = (sbyte)MathF.Round((delta.X + delta.Y + delta.Z) * (16f / 3));
                }
                Calibrated = true;
            }

            // Where every repeat is occluded, redistribute measured texture
            // from the clear band with a stable phase, never from an icon.
            for (int y = margin; y < height - margin; y++)
            for (int x = 0; x < width; x++)
            {
                int i = y * width + x;
                if (grain[i] != Missing) continue;
                for (int source = x % Period; source < width; source += Period)
                {
                    if (grain[y * width + source] == Missing) continue;
                    grain[i] = grain[y * width + source];
                    break;
                }
                if (grain[i] != Missing) continue;
                uint hash = unchecked((uint)i * 2654435761u);
                int p = (int)((hash ^ (hash >> 16)) % (uint)upper.Length);
                float noise = upper[p].Green - top[p % width].Y;
                grain[i] = (sbyte)Math.Clamp(MathF.Round(16 * noise), -56, 56);
            }
        }

        for (int y = margin; y < height - margin; y++)
        for (int x = 0; x < width; x++)
        {
            var color = Tint(x, y, margin);
            if (transparent) color += new Vector3(grain[y * width + x] / 16f);
            Colors[y * width + x] = new(Channel(color.X), Channel(color.Y), Channel(color.Z));
        }
    }

    private Vector3 Tint(int x, int y, int margin) =>
        Vector3.Lerp(top[x], bottom[x], (y - (margin + 1) * .5f) / (height - margin - 2));

    private static byte Channel(float value) => (byte)Math.Clamp((int)(value + .5f), 0, 255);
    private static Vector3 Rgb(SKColor c) => new(c.Red, c.Green, c.Blue);

    private Vector3 Average(ReadOnlySpan<SKColor> band, int x, int radius)
    {
        Vector3 sum = default;
        int weight = 0;
        for (int i = Math.Max(0, x - radius); i <= Math.Min(width - 1, x + radius); i++)
        {
            int w = radius + 1 - Math.Abs(i - x);
            for (int p = i; p < band.Length; p += width)
            {
                sum += Rgb(band[p]) * w;
                weight += w;
            }
        }
        return sum / weight;
    }
}
