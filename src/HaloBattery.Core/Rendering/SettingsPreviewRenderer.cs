using System.Buffers.Binary;
using System.Globalization;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using SkiaSharp;

namespace HaloBattery.Core.Rendering;

/// <summary>Owned PNG and optional original Settings ring-transition packet.</summary>
public sealed record SettingsPreviewFrame(string Png, JsonElement? Transition);

/// <summary>
/// The Python 1.18 Settings renderer, isolated from the frozen tray/HICON path.
/// Geometry, font ink and built-in glyph pixels come from frozen source artwork;
/// Pillow's integer, premultiplied BOX pass is retained at the native 80px size.
/// </summary>
public sealed class SettingsPreviewRenderer : IDisposable
{
    private const int Size = 80, Precision = 22;
    private readonly object gate = new();
    private MemoryStream? archiveBytes;
    private ZipArchive? archive;
    private readonly Dictionary<string, byte[]> artwork = new(StringComparer.Ordinal);
    private readonly Dictionary<FrameKey, SettingsPreviewFrame> frames = new();
    private byte[]? highRing;
    private bool disposed;
    private sealed record FrameKey(IconRenderOptions Options, bool Transition, string? Master,
        string? Mode, string? Builtin, string? Revision);
    private readonly record struct Ink(byte R, byte G, byte B, byte A);
    private sealed record Master(byte[] Pixels, int Channels);

    public int CachedArtworkCount { get { lock (gate) return artwork.Count; } }
    public int CachedFrameCount { get { lock (gate) return frames.Count; } }

    public SettingsPreviewFrame Render(IconRenderOptions options, bool transition,
        byte[]? customMasterPng = null, string? customMode = null,
        string? builtinKind = null, string? rendererRevision = null)
    {
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            ArgumentNullException.ThrowIfNull(options);
            if (options.Size != Size) throw new ArgumentOutOfRangeException(nameof(options), "Settings previews are exactly 80 physical pixels.");
            if (options.Level is < 0 or > 100 || !double.IsFinite(options.AnimationPhase))
                throw new ArgumentOutOfRangeException(nameof(options));
            if (options.CustomSvg is not null && customMasterPng is null)
                throw new ArgumentException("Settings custom previews require their verified offline PNG master.", nameof(customMasterPng));
            if (customMasterPng is not null && customMasterPng.Length > 2 * 1024 * 1024)
                throw new ArgumentException("Custom glyph exceeds its source budget.", nameof(customMasterPng));
            string? digest = customMasterPng is null ? null : Convert.ToHexString(SHA256.HashData(customMasterPng));
            var key = new FrameKey(options, transition, digest, customMode, builtinKind, rendererRevision);
            if (frames.TryGetValue(key, out var cached)) return cached;
            bool active = options.Online && (options.Level.HasValue || options.Charging || options.ForceActive);
            byte[]? glyph = Glyph(options, active, customMasterPng, customMode, builtinKind, rendererRevision, digest);
            string complete = Encode(RenderPixels(options, active, true, glyph));
            JsonElement? packet = null;
            if (transition)
            {
                string background = Encode(RenderPixels(options, active, false, glyph));
                bool eligible = options.Online && options.Level.HasValue;
                double fraction = eligible ? options.Level >= 100 ? 1 : options.Level > 0 ? Math.Max(options.Level.Value, 2) / 100d : 0 : 0;
                var ink = ArcInk(options);
                float width = (options.ClassicRing ? 6.5f : 4f) * Size / 64f;
                using var buffer = new MemoryStream();
                using (var json = new Utf8JsonWriter(buffer))
                {
                    json.WriteStartObject();
                    json.WriteString("background", background); json.WriteNumber("level", fraction);
                    json.WriteStartArray("color"); json.WriteNumberValue(ink.R); json.WriteNumberValue(ink.G);
                    json.WriteNumberValue(ink.B); json.WriteNumberValue(ink.A); json.WriteEndArray();
                    json.WriteNumber("radius", (31.5f - (options.ClassicRing ? 6.5f : 4f) / 2) * Size / 64f);
                    json.WriteNumber("width", width); json.WriteBoolean("eligible", eligible); json.WriteEndObject();
                }
                using var document = JsonDocument.Parse(buffer.ToArray()); packet = document.RootElement.Clone();
            }
            var result = new SettingsPreviewFrame(complete, packet);
            if (frames.Count == 2) frames.Remove(frames.Keys.First());
            frames.Add(key, result);
            return result;
        }
    }

    // The widget composites the same straight-alpha RGBA center over its own
    // animated ring. The returned 80px artwork is immutable, including on eviction.
    public ReadOnlyMemory<byte> Symbol(IconRenderOptions options, VerifiedPreviewGlyphData? custom)
    {
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            if (options.Level is < 0 or > 100) throw new ArgumentOutOfRangeException(nameof(options));
            bool active = options.Online && (options.Level.HasValue || options.Charging || options.ForceActive);
            string? digest = custom is null ? null : Convert.ToHexString(SHA256.HashData(custom.MasterPng));
            return Glyph(options, active, custom?.MasterPng, custom?.Mode, custom?.BuiltinKind,
                custom?.RendererRevision, digest) ?? [];
        }
    }

    private static double Phase(double phase) => (phase % 1 + 1) % 1;
    private static Ink ArcInk(IconRenderOptions o)
    {
        // The shared tray rule (#590); the neutral foreground keeps its 230 alpha.
        SKColor foreground = o.LightTaskbar ? SKColors.Black : SKColors.White;
        SKColor arc = o.Ring.Arc(o.Level, o.Charging, o.LowThreshold, foreground);
        Ink color = new(arc.Red, arc.Green, arc.Blue, arc == foreground ? (byte)230 : (byte)255);
        // Metadata uses the same pulse even for an unknown-level charging frame.
        // A fully charged device keeps a steady green ring (#569).
        if (o.Charging && o.Online && !o.FullyCharged)
            color = color with { A = (byte)(color.A * IconRenderer.BreathLevel(Phase(o.AnimationPhase))) };
        return color;
    }

    private byte[] RenderPixels(IconRenderOptions o, bool active, bool includeArc, byte[]? glyph)
    {
        string state = !active || !includeArc ? "0" : o.Level?.ToString(CultureInfo.InvariantCulture)
            ?? (o.Charging ? (101 + (int)Math.Floor(Phase(o.AnimationPhase) * 90 + 1e-8)).ToString(CultureInfo.InvariantCulture) : "unknown");
        byte[] mask = Artwork($"r/{(o.ClassicRing ? 1 : 0)}/{state}");
        byte fg = o.LightTaskbar ? (byte)0 : (byte)255;
        byte trackAlpha = (byte)Math.Round((active ? 70 : 45) * 230 / 255d);
        Ink ink = ArcInk(o);
        // The unknown charging quarter arc has steady full opacity, independently
        // of the metadata's colour clock; only a known level breathes.
        if (o.Charging && o.Level is null) ink = new(16, 196, 80, 255);
        var high = highRing ??= new byte[256 * 256 * 4];
        for (int i = 0; i < mask.Length; i++)
        {
            Ink color = mask[i] == 2 ? ink : mask[i] == 1 ? new(fg, fg, fg, trackAlpha) : default;
            high[i * 4] = Mul255(color.R, color.A); high[i * 4 + 1] = Mul255(color.G, color.A);
            high[i * 4 + 2] = Mul255(color.B, color.A); high[i * 4 + 3] = color.A;
        }
        byte[] pixels = ScaleChannels(high, 256, 256, Size, Size, 4, false);
        Unpremultiply(pixels);
        if (glyph is not null) Composite(pixels, glyph);
        return pixels;
    }

    private byte[]? Glyph(IconRenderOptions o, bool active, byte[]? png, string? mode,
        string? builtin, string? revision, string? digest)
    {
        if (o.RingOnly) return null;
        if (o.Percentage && o.Level.HasValue)
        {
            string color = o.LightTaskbar ? "b" : "w";
            if (!active) color += "d";
            else
            {
                // Same rule as the tray's percentage text (#590). The frozen artwork has red, amber and
                // the neutral inks; any other ring colour recolours the red number's exact coverage.
                SKColor foreground = o.LightTaskbar ? SKColors.Black : SKColors.White;
                SKColor ink = o.Ring.Arc(o.Level, false, o.LowThreshold, foreground);
                if (ink == RingColor.LowRed) color = "r";
                else if (ink == RingColor.WarningAmber) color = "a";
                else if (ink != foreground) return TintedNumber(o.Level.Value, ink);
            }
            return Artwork($"n/{o.Level}/{color}");
        }
        if (png is not null && builtin is null)
        {
            string name = $"c/{digest}/{mode}/{revision}/{o.LightTaskbar}/{active}/{o.ClassicRing}";
            if (artwork.TryGetValue(name, out var cached)) return cached;
            Master master = ReadMaster(png, mode, revision, o.LightTaskbar);
            byte[] layer;
            byte alpha = o.ClassicRing || active ? (byte)255 : (byte)110;
            if (master.Channels == 1)
            {
                byte[] coverage = ScaleChannels(master.Pixels, 1024, 1024, Size, Size, 1, false);
                layer = new byte[Size * Size * 4];
                byte fg = o.LightTaskbar ? (byte)0 : (byte)255;
                for (int i = 0; i < coverage.Length; i++)
                {
                    layer[i * 4] = layer[i * 4 + 1] = layer[i * 4 + 2] = fg;
                    layer[i * 4 + 3] = (byte)Math.Round(coverage[i] * alpha * (230 / 255d) / 255d);
                }
            }
            else
            {
                layer = ResizeRgba(master.Pixels, 1024, 1024, Size, Size);
                for (int i = 3; i < layer.Length; i += 4) layer[i] = (byte)Math.Round(layer[i] * alpha / 255d);
            }
            ClipDisk(layer);
            if (o.ClassicRing)
            {
                layer = ClassicInset(layer);
                if (!active) for (int i = 3; i < layer.Length; i += 4) layer[i] = (byte)Math.Round(layer[i] * 110 / 255d);
            }
            Remember(name, layer); return layer;
        }
        string kind = builtin ?? o.Kind;
        kind = kind switch { "M" => "mouse", "H" => "headset", "K" => "keyboard", "B" => "bluetooth",
            "C" or "mic" => "microphone", "G" or "xbox" or "dualshock" or "dualsense" or "ps4" or "ps5" => "gamepad", _ => kind };
        if (kind is "none" or "") return null;
        bool branded = builtin is null && kind == "gamepad" && o.Brand is "xbox" or "playstation" or "nintendo";
        string nameKey = branded ? o.Brand : kind;
        bool colored = branded && o.BrandColor;
        string glyphKey = $"g/{nameKey}/{(builtin is null && o.Filled ? 1 : 0)}/{(colored ? 1 : 0)}/{(o.LightTaskbar ? 1 : 0)}/{(active ? 1 : 0)}/{(o.ClassicRing ? 1 : 0)}";
        var glyph = Artwork(glyphKey, optional: true);
        return glyph.Length == 0 ? null : glyph;
    }

    private byte[] Artwork(string key, bool optional = false)
    {
        if (artwork.TryGetValue(key, out var cached)) return cached;
        if (archive is null)
        {
            archiveBytes = new MemoryStream(SettingsPreviewArtwork.Data.ToArray(), writable: false);
            archive = new ZipArchive(archiveBytes, ZipArchiveMode.Read);
        }
        var entry = archive.GetEntry(key);
        if (entry is null)
        {
            if (optional) return [];
            throw new InvalidDataException("Missing frozen Settings preview artwork: " + key);
        }
        if (entry.Length > 256 * 256) throw new InvalidDataException("Preview artwork exceeds its bounded member size.");
        byte[] bytes = new byte[(int)entry.Length]; using (var stream = entry.Open()) stream.ReadExactly(bytes);
        Remember(key, bytes); return bytes;
    }

    private byte[] TintedNumber(int level, SKColor ink)
    {
        string key = $"n/{level}/#{ink.Red:X2}{ink.Green:X2}{ink.Blue:X2}";
        if (artwork.TryGetValue(key, out var cached)) return cached;
        // Straight RGBA: keep the full-opacity red coverage, replace only the colour.
        byte[] tinted = (byte[])Artwork($"n/{level}/r").Clone();
        for (int i = 0; i < tinted.Length; i += 4)
            if (tinted[i + 3] != 0) { tinted[i] = ink.Red; tinted[i + 1] = ink.Green; tinted[i + 2] = ink.Blue; }
        Remember(key, tinted); return tinted;
    }

    private void Remember(string key, byte[] pixels)
    {
        if (artwork.Count == 4) artwork.Remove(artwork.Keys.First());
        artwork[key] = pixels;
    }

    internal static void ValidateCustomMaster(byte[] png, string? mode, string? revision) => _ = ReadMaster(png, mode, revision, false);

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

    private static void ClipDisk(byte[] rgba)
    {
        for (int y = 0; y < Size; y++) for (int x = 0; x < Size; x++)
            if (Math.Pow(x + .5 - Size / 2d, 2) + Math.Pow(y + .5 - Size / 2d, 2) > Math.Pow(5.9 / 16 * Size, 2)) rgba[(y * Size + x) * 4 + 3] = 0;
    }

    private static byte[] ClassicInset(byte[] image)
    {
        byte peak = 0; for (int i = 3; i < image.Length; i += 4) peak = Math.Max(peak, image[i]);
        if (peak == 0) return image;
        var bounds = Bounds(image, Size, 4, 3, Math.Max(1, (int)Math.Round(peak / 8d)));
        int extent = Math.Max(bounds.Right - bounds.Left, bounds.Bottom - bounds.Top);
        double scale = 1 - Math.Min(.5 * Size / 16, extent / 2d) / extent;
        const int work = 480;
        int inner = Math.Max(2, 2 * (int)Math.Round(work * scale / 2));
        byte[] expanded = new byte[work * work * 4];
        for (int y = 0; y < work; y++) for (int x = 0; x < work; x++)
            Array.Copy(image, ((y / 6) * Size + x / 6) * 4, expanded, (y * work + x) * 4, 4);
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
    private static int Divide255(int value) => ((value >> 8) + value) >> 8;
    private static void Composite(byte[] destination, byte[] source)
    {
        for (int i = 0; i < source.Length; i += 4)
        {
            int sa = source[i + 3]; if (sa == 0) continue;
            int outAlpha = sa * 255 + destination[i + 3] * (255 - sa);
            long first = (long)sa * 255 * 255 * 128 / outAlpha, second = 255 * 128 - first;
            for (int c = 0; c < 3; c++) destination[i + c] = (byte)(Divide255((int)(source[i + c] * first + destination[i + c] * second) + (128 << 7)) >> 7);
            destination[i + 3] = (byte)Divide255(outAlpha + 128);
        }
    }

    private static string Encode(byte[] rgba)
    {
        using var output = new MemoryStream(); output.Write(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 });
        byte[] header = new byte[13]; BinaryPrimitives.WriteInt32BigEndian(header, Size); BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(4), Size); header[8] = 8; header[9] = 6;
        Chunk(output, "IHDR", header);
        using var compressed = new MemoryStream();
        using (var zip = new ZLibStream(compressed, CompressionLevel.Fastest, leaveOpen: true))
            for (int y = 0; y < Size; y++) { zip.WriteByte(0); zip.Write(rgba.AsSpan(y * Size * 4, Size * 4)); }
        Chunk(output, "IDAT", compressed.ToArray()); Chunk(output, "IEND", []);
        return Convert.ToBase64String(output.ToArray());
    }
    private static void Chunk(Stream stream, string name, byte[] bytes)
    {
        Span<byte> value = stackalloc byte[4]; BinaryPrimitives.WriteInt32BigEndian(value, bytes.Length); stream.Write(value);
        byte[] type = Encoding.ASCII.GetBytes(name); stream.Write(type); stream.Write(bytes);
        uint crc = uint.MaxValue;
        foreach (byte b in type.Concat(bytes))
        {
            crc ^= b; for (int bit = 0; bit < 8; bit++) crc = (crc >> 1) ^ ((crc & 1) != 0 ? 0xedb88320u : 0);
        }
        BinaryPrimitives.WriteUInt32BigEndian(value, ~crc); stream.Write(value);
    }

    public void Dispose()
    {
        lock (gate)
        {
            if (disposed) return; disposed = true; frames.Clear(); artwork.Clear(); highRing = null;
            archive?.Dispose(); archive = null; archiveBytes?.Dispose(); archiveBytes = null;
        }
    }
}
