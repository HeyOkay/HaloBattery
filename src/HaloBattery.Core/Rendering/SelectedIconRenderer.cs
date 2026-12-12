using System.Runtime.InteropServices;
using System.Security.Cryptography;
using SkiaSharp;

namespace HaloBattery.Core.Rendering;

/// <summary>Selected offline artwork layered over the unchanged physical tray ring.
/// The caller owns the supplied base renderer. No HICONs or decoded masters are retained.
/// </summary>
public sealed class SelectedIconRenderer(IconRenderer baseRenderer) : IDisposable
{
    private const int Precision = 22;
    private sealed record Master(byte[] Pixels, int Channels);
    private readonly object gate = new();
    private readonly Dictionary<string, byte[]> layers = new(StringComparer.Ordinal);
    private readonly HashSet<string> validatedBuiltins = new(StringComparer.Ordinal);
    private bool disposed;
    public int CachedGlyphCount { get { lock (gate) return layers.Count; } }

    public int CachedBuiltinValidationCount { get { lock (gate) return validatedBuiltins.Count; } }

    public RenderedIcon Render(IconRenderOptions options, VerifiedPreviewGlyphData? glyph)
    {
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            if (glyph is null || options.RingOnly || options.Percentage && options.Level.HasValue)
                return baseRenderer.Render(options);
            if (glyph.BuiltinKind is not null)
            {
                string digest = $"{Convert.ToHexString(SHA256.HashData(glyph.MasterPng))}/{glyph.Mode}/{glyph.RendererRevision}";
                if (!validatedBuiltins.Contains(digest))
                {
                    SettingsPreviewRenderer.ValidateCustomMaster(glyph.MasterPng, glyph.Mode, glyph.RendererRevision);
                    if (validatedBuiltins.Count == 4) validatedBuiltins.Remove(validatedBuiltins.First());
                    validatedBuiltins.Add(digest);
                }
                return baseRenderer.Render(options with { Kind = glyph.BuiltinKind, CustomSvg = null, Filled = false, Brand = "default", BrandColor = false });
            }
            // Validate physical size and state through the existing renderer before any allocation.
            var ring = baseRenderer.Render(options with { RingOnly = true, Percentage = false, CustomSvg = null });
            bool active = options.Online && (options.Level.HasValue || options.Charging || options.ForceActive);
            byte[] layer = Layer(glyph, options.Size, options.LightTaskbar, active, options.ClassicRing);
            var output = ring.BgraPremultiplied;
            for (int i = 0; i < output.Length; i += 4)
            {
                int alpha = layer[i + 3];
                if (alpha == 0) continue;
                for (int c = 0; c < 4; c++)
                    output[i + c] = (byte)Math.Min(255, layer[i + c] + (output[i + c] * (255 - alpha) + 127) / 255);
            }
            return ring;
        }
    }

    /// <summary>Glyph-only gallery image, bounded to 8..192 physical pixels.</summary>
    public byte[] RenderGlyphPng(VerifiedPreviewGlyphData glyph, int size, bool lightTaskbar)
    {
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            if (size is < 8 or > 192) throw new ArgumentOutOfRangeException(nameof(size));
            var bytes = Layer(glyph, size, lightTaskbar, true, false);
            using var bitmap = new SKBitmap(new SKImageInfo(size, size, SKColorType.Bgra8888, SKAlphaType.Premul));
            Marshal.Copy(bytes, 0, bitmap.GetPixels(), bytes.Length);
            using var image = SKImage.FromBitmap(bitmap);
            using var png = image.Encode(SKEncodedImageFormat.Png, 100);
            return png.ToArray();
        }
    }

    private byte[] Layer(VerifiedPreviewGlyphData glyph, int size, bool light, bool active, bool classic)
    {
        string key = $"{Convert.ToHexString(SHA256.HashData(glyph.MasterPng))}/{glyph.Mode}/{glyph.RendererRevision}/{size}/{light}/{active}/{classic}";
        if (layers.TryGetValue(key, out var cached)) return cached;
        // Source: halo/iconify_catalog.py selected master rendering, halo/icons.py
        // render/_classic_glyph; normalization and integer BOX helpers match the
        // frozen SettingsPreviewRenderer without modifying its 80px contract.
        Master master = ReadMaster(glyph.MasterPng, glyph.Mode, glyph.RendererRevision, light);
        byte alpha = classic || active ? (byte)255 : (byte)110;
        byte[] rgba;
        if (master.Channels == 1)
        {
            byte[] coverage = ScaleChannels(master.Pixels, 1024, 1024, size, size, 1, false);
            rgba = new byte[size * size * 4];
            byte foreground = light ? (byte)0 : (byte)255;
            for (int i = 0; i < coverage.Length; i++)
            {
                rgba[i * 4] = rgba[i * 4 + 1] = rgba[i * 4 + 2] = foreground;
                rgba[i * 4 + 3] = (byte)Math.Round(coverage[i] * alpha * (230 / 255d) / 255d);
            }
        }
        else
        {
            rgba = ResizeRgba(master.Pixels, 1024, 1024, size, size);
            for (int i = 3; i < rgba.Length; i += 4) rgba[i] = (byte)Math.Round(rgba[i] * alpha / 255d);
        }
        ClipDisk(rgba, size);
        if (classic)
        {
            rgba = ClassicInset(rgba, size);
            if (!active) for (int i = 3; i < rgba.Length; i += 4) rgba[i] = (byte)Math.Round(rgba[i] * 110 / 255d);
        }
        byte[] bgra = new byte[rgba.Length];
        for (int i = 0; i < rgba.Length; i += 4)
        {
            int a = rgba[i + 3];
            bgra[i] = (byte)((rgba[i + 2] * a + 127) / 255);
            bgra[i + 1] = (byte)((rgba[i + 1] * a + 127) / 255);
            bgra[i + 2] = (byte)((rgba[i] * a + 127) / 255);
            bgra[i + 3] = (byte)a;
        }
        if (layers.Count == 4) layers.Remove(layers.Keys.First());
        layers.Add(key, bgra);
        return bgra;
    }

    public void Dispose() { lock (gate) { disposed = true; layers.Clear(); validatedBuiltins.Clear(); } }
    private static Master ReadMaster(byte[] png, string? mode, string? revision, bool light)
    {
        revision ??= "direct2d-static-centre-v3";
        if (revision is not ("direct2d-static-centre-v1" or "direct2d-static-centre-v2" or "direct2d-static-centre-v3"))
            throw new InvalidDataException("Unsupported cached glyph renderer revision.");
        if (png.Length is < 33 or > 2 * 1024 * 1024 || !png.AsSpan(0, 8).SequenceEqual(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }))
            throw new InvalidDataException("Invalid custom PNG.");
        bool current = revision == "direct2d-static-centre-v3";
        byte pngMode = png[25];
        if (png[24] != 8 || pngMode is not (0 or 6)) throw new InvalidDataException("Custom master must be an 8-bit L or RGBA PNG.");
        using var data = SKData.CreateCopy(png);
        using var codec = SKCodec.Create(data) ?? throw new InvalidDataException("Invalid custom PNG.");
        bool mixed = current && codec.Info.Width == 2048 && codec.Info.Height == 1024 && pngMode == 6;
        if (codec.EncodedFormat != SKEncodedImageFormat.Png || codec.FrameCount > 1 ||
            codec.Info.Height != 1024 || codec.Info.Width != 1024 && !mixed)
            throw new InvalidDataException("Custom master must be a static normalized 1024px PNG or paired RGBA master.");
        bool colored = current && pngMode == 6;
        string actualMode = mixed ? "mixed" : colored ? "color" : "monochrome";
        if (mode is not null && mode != actualMode) throw new InvalidDataException("Custom glyph mode does not match its pixels.");
        int width = codec.Info.Width;
        byte[] decoded = new byte[width * 1024 * 4];
        var handle = GCHandle.Alloc(decoded, GCHandleType.Pinned);
        try
        {
            if (codec.GetPixels(new SKImageInfo(width, 1024, SKColorType.Rgba8888, SKAlphaType.Unpremul), handle.AddrOfPinnedObject()) != SKCodecResult.Success)
                throw new InvalidDataException("Could not decode custom glyph PNG.");
        }
        finally { handle.Free(); }
        int channels = colored ? 4 : 1;
        byte[] master = new byte[1024 * 1024 * channels];
        byte[] alpha = new byte[1024 * 1024];
        for (int y = 0; y < 1024; y++) for (int x = 0; x < 1024; x++)
        {
            int src = (y * width + x) * 4, dst = y * 1024 + x;
            byte a = pngMode == 0 ? decoded[src] : decoded[src + 3];
            if (!current && pngMode == 6 && (decoded[src] != 255 || decoded[src + 1] != 255 || decoded[src + 2] != 255))
                throw new InvalidDataException("Legacy glyph must contain white monochrome artwork.");
            if (mixed && decoded[src + 1024 * 4 + 3] != a) throw new InvalidDataException("Mixed theme masters need identical alpha.");
            alpha[dst] = a;
            if (colored)
            {
                int chosen = src + (mixed && !light ? 1024 * 4 : 0);
                for (int c = 0; c < 4; c++) master[dst * 4 + c] = a == 0 ? (byte)0 : decoded[chosen + c];
            }
            else master[dst] = a;
        }
        var bounds = Bounds(alpha, 1024, 1, 0);
        bool legacy = revision == "direct2d-static-centre-v1";
        if (bounds.Right == 0 || Math.Abs((bounds.Left + bounds.Right) / 2d - 512) > 2 || Math.Abs((bounds.Top + bounds.Bottom) / 2d - 512) > 2)
            throw new InvalidDataException("Cached glyph is empty or not ink-centred.");
        double radius = MaxRadius(alpha, 1024, 1024);
        if (radius > (legacy ? 6.6 : 5.9) / 16 * 1024 + 1 || !legacy && Math.Max(bounds.Right - bounds.Left, bounds.Bottom - bounds.Top) > 11 / 16d * 1024 + 1)
            throw new InvalidDataException("Cached glyph exceeds its source artwork boundary.");
        if (legacy)
        {
            int w = bounds.Right - bounds.Left, h = bounds.Bottom - bounds.Top;
            byte[] cropped = new byte[w * h];
            for (int y = 0; y < h; y++) Array.Copy(master, (bounds.Top + y) * 1024 + bounds.Left, cropped, y * w, w);
            double fit = Math.Min((5.9 / 16 * 1024 - 4) / Math.Max(MaxRadius(cropped, w, h), 1), (11 / 16d * 1024 - 4) / Math.Max(w, h));
            int nw = Math.Max(1, (int)Math.Round(w * fit)), nh = Math.Max(1, (int)Math.Round(h * fit));
            byte[] scaled = ScaleChannels(cropped, w, h, nw, nh, 1, true);
            master = new byte[1024 * 1024];
            for (int y = 0; y < nh; y++) Array.Copy(scaled, y * nw, master, ((1024 - nh) / 2 + y) * 1024 + (1024 - nw) / 2, nw);
            alpha = master;
        }
        var offset = OpticalOffset(alpha);
        if (offset.X != 0 || offset.Y != 0)
        {
            byte[] shifted = new byte[master.Length];
            for (int y = 0; y < 1024; y++)
            {
                int dy = y + offset.Y; if (dy < 0 || dy >= 1024) continue;
                int sx = Math.Max(0, -offset.X), dx = Math.Max(0, offset.X), count = 1024 - Math.Abs(offset.X);
                Array.Copy(master, (y * 1024 + sx) * channels, shifted, (dy * 1024 + dx) * channels, count * channels);
            }
            master = shifted;
        }
        return new(master, channels);
    }

    private static (int Left, int Top, int Right, int Bottom) Bounds(byte[] pixels, int width, int channels, int alphaIndex, int threshold = 1)
    {
        int height = pixels.Length / width / channels, left = width, top = height, right = 0, bottom = 0;
        for (int y = 0; y < height; y++) for (int x = 0; x < width; x++)
            if (pixels[(y * width + x) * channels + alphaIndex] >= threshold)
            { left = Math.Min(left, x); top = Math.Min(top, y); right = Math.Max(right, x + 1); bottom = y + 1; }
        return (left, top, right, bottom);
    }

    private static double MaxRadius(byte[] alpha, int width, int height)
    {
        double squared = 0;
        for (int y = 0; y < height; y++) for (int x = 0; x < width; x++) if (alpha[y * width + x] != 0)
            squared = Math.Max(squared, Math.Pow(x + .5 - width / 2d, 2) + Math.Pow(y + .5 - height / 2d, 2));
        return Math.Sqrt(squared);
    }

    private static (int X, int Y) OpticalOffset(byte[] alpha)
    {
        const int size = 1024;
        long mass = 0, xm = 0, ym = 0;
        var endpoints = new List<(double X, double Y)>();
        for (int y = 0; y < size; y++)
        {
            int first = size, last = -1; long row = 0;
            for (int x = 0; x < size; x++)
            {
                byte a = alpha[y * size + x]; if (a == 0) continue;
                row += a; xm += (long)x * a; first = Math.Min(first, x); last = x;
            }
            mass += row; ym += y * row;
            if (last >= 0) { endpoints.Add((first + .5 - 512, y + .5 - 512)); endpoints.Add((last + .5 - 512, y + .5 - 512)); }
        }
        if (mass == 0) return default;
        double Desired(double value) => Math.Abs(value) <= .1 / 16 * size ? 0 : Math.Clamp(value, -.75 / 16 * size, .75 / 16 * size);
        double dx = Desired(512 - (xm / (double)mass + .5)), dy = Desired(512 - (ym / (double)mass + .5));
        double q = dx * dx + dy * dy, low = 0, high = 1, radius = 5.9 / 16 * size;
        if (q == 0) return default;
        foreach (var p in endpoints)
        {
            double linear = 2 * (p.X * dx + p.Y * dy), constant = p.X * p.X + p.Y * p.Y - radius * radius;
            double discriminant = linear * linear - 4 * q * constant;
            if (discriminant < 0) return default;
            double root = Math.Sqrt(discriminant);
            low = Math.Max(low, (-linear - root) / (2 * q)); high = Math.Min(high, (-linear + root) / (2 * q));
            if (low > high) return default;
        }
        double tx = dx * high, ty = dy * high;
        var candidates = new HashSet<(int X, int Y)>();
        foreach (int x in new[] { (int)Math.Floor(tx), (int)Math.Ceiling(tx) })
            foreach (int y in new[] { (int)Math.Floor(ty), (int)Math.Ceiling(ty) }) candidates.Add((x, y));
        foreach (var p in candidates.Where(p => p != (0, 0)).OrderBy(p => Math.Pow(p.X - tx, 2) + Math.Pow(p.Y - ty, 2)).ThenBy(p => p.X).ThenBy(p => p.Y))
        {
            if (Math.Abs(p.X) > .75 / 16 * size || Math.Abs(p.Y) > .75 / 16 * size) continue;
            if (endpoints.All(e => Math.Pow(e.X + p.X, 2) + Math.Pow(e.Y + p.Y, 2) <= radius * radius &&
                e.X + 512 + p.X is >= 0 and < size && e.Y + 512 + p.Y is >= 0 and < size)) return p;
        }
        return default;
    }

    private static void ClipDisk(byte[] rgba, int Size)
    {
        for (int y = 0; y < Size; y++) for (int x = 0; x < Size; x++)
            if (Math.Pow(x + .5 - Size / 2d, 2) + Math.Pow(y + .5 - Size / 2d, 2) > Math.Pow(5.9 / 16 * Size, 2)) rgba[(y * Size + x) * 4 + 3] = 0;
    }

    private static byte[] ClassicInset(byte[] image, int Size)
    {
        byte peak = 0; for (int i = 3; i < image.Length; i += 4) peak = Math.Max(peak, image[i]);
        if (peak == 0) return image;
        var bounds = Bounds(image, Size, 4, 3, Math.Max(1, (int)Math.Round(peak / 8d)));
        int extent = Math.Max(bounds.Right - bounds.Left, bounds.Bottom - bounds.Top);
        double scale = 1 - Math.Min(.5 * Size / 16, extent / 2d) / extent;
        int samples = Math.Max(1, Math.Min(16, 512 / Size)); int work = Size * samples;
        int inner = Math.Max(2, 2 * (int)Math.Round(work * scale / 2));
        byte[] expanded = new byte[work * work * 4];
        for (int y = 0; y < work; y++) for (int x = 0; x < work; x++)
            Array.Copy(image, ((y / samples) * Size + x / samples) * 4, expanded, (y * work + x) * 4, 4);
        byte[] scaled = ResizeRgba(expanded, work, work, inner, inner), canvas = new byte[work * work * 4];
        for (int y = 0; y < inner; y++) Array.Copy(scaled, y * inner * 4, canvas, (((work - inner) / 2 + y) * work + (work - inner) / 2) * 4, inner * 4);
        return ResizeRgba(canvas, work, work, Size, Size);
    }

    private sealed record Filter(int Start, int[] Weights);
    private static Filter[] Filters(int input, int output, bool lanczos)
    {
        double scale = input / (double)output, filterScale = Math.Max(scale, 1), support = (lanczos ? 3 : .5) * filterScale;
        var filters = new Filter[output];
        for (int i = 0; i < output; i++)
        {
            double center = (i + .5) * scale;
            int start = Math.Max(0, (int)(center - support + .5)), end = Math.Min(input, (int)(center + support + .5));
            var weights = new double[end - start]; double sum = 0;
            for (int j = 0; j < weights.Length; j++)
            {
                double x = (j + start - center + .5) / filterScale;
                double v = !lanczos ? x > -.5 && x <= .5 ? 1 : 0 : Math.Abs(x) >= 3 ? 0 : x == 0 ? 1 : Math.Sin(Math.PI * x) / (Math.PI * x) * Math.Sin(Math.PI * x / 3) / (Math.PI * x / 3);
                weights[j] = v; sum += v;
            }
            filters[i] = new(start, weights.Select(v => (int)(v / sum * (1 << Precision) + (v < 0 ? -.5 : .5))).ToArray());
        }
        return filters;
    }

    private static byte[] ScaleChannels(byte[] input, int width, int height, int targetWidth, int targetHeight, int channels, bool lanczos)
    {
        byte[] horizontal;
        if (targetWidth == width) horizontal = input;
        else
        {
            horizontal = new byte[targetWidth * height * channels]; var filters = Filters(width, targetWidth, lanczos);
            for (int y = 0; y < height; y++) for (int x = 0; x < targetWidth; x++) for (int c = 0; c < channels; c++)
            {
                var f = filters[x]; long sum = 1 << (Precision - 1);
                for (int j = 0; j < f.Weights.Length; j++) sum += (long)input[(y * width + f.Start + j) * channels + c] * f.Weights[j];
                horizontal[(y * targetWidth + x) * channels + c] = (byte)Math.Clamp(sum >> Precision, 0, 255);
            }
        }
        if (targetHeight == height) return horizontal == input ? (byte[])input.Clone() : horizontal;
        var vertical = new byte[targetWidth * targetHeight * channels]; var verticalFilters = Filters(height, targetHeight, lanczos);
        for (int y = 0; y < targetHeight; y++) for (int x = 0; x < targetWidth; x++) for (int c = 0; c < channels; c++)
        {
            var f = verticalFilters[y]; long sum = 1 << (Precision - 1);
            for (int j = 0; j < f.Weights.Length; j++) sum += (long)horizontal[((f.Start + j) * targetWidth + x) * channels + c] * f.Weights[j];
            vertical[(y * targetWidth + x) * channels + c] = (byte)Math.Clamp(sum >> Precision, 0, 255);
        }
        return vertical;
    }

    private static byte Mul255(int value, int alpha) { int product = value * alpha + 128; return (byte)((product + (product >> 8)) >> 8); }
    private static void Unpremultiply(byte[] pixels)
    {
        for (int i = 0; i < pixels.Length; i += 4)
        {
            int alpha = pixels[i + 3]; if (alpha is 0 or 255) continue;
            for (int c = 0; c < 3; c++) pixels[i + c] = (byte)Math.Min(255, pixels[i + c] * 255 / alpha);
        }
    }
    private static byte[] ResizeRgba(byte[] pixels, int width, int height, int targetWidth, int targetHeight)
    {
        if (width == targetWidth && height == targetHeight) return (byte[])pixels.Clone();
        var premultiplied = new byte[pixels.Length];
        for (int i = 0; i < pixels.Length; i += 4)
        {
            for (int c = 0; c < 3; c++) premultiplied[i + c] = Mul255(pixels[i + c], pixels[i + 3]);
            premultiplied[i + 3] = pixels[i + 3];
        }
        var result = ScaleChannels(premultiplied, width, height, targetWidth, targetHeight, 4, false); Unpremultiply(result); return result;
    }
}
