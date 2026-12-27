using System.Globalization;
using System.Runtime.InteropServices;
using System.Xml;
using System.Xml.Linq;
using SkiaSharp;
using Svg.Skia;

namespace HaloBattery.Core.Rendering;

public sealed record IconRenderOptions(int? Level, bool Charging = false, bool Online = true,
    int Size = 16, string Kind = "mouse", bool LightTaskbar = false, int LowThreshold = 20,
    bool Filled = false, bool Percentage = false, bool RingOnly = false, bool ClassicRing = false,
    bool ForceActive = false, double AnimationPhase = 0, string Brand = "default",
    bool BrandColor = false, string? CustomSvg = null, bool FullyCharged = false,
    RingColor Ring = default);

/// <summary>Owned tightly packed, top-down premultiplied BGRA, suitable for a 32-bit DIB.</summary>
public sealed record RenderedIcon(int Size, byte[] BgraPremultiplied);

/// <summary>Same state/colour and breathing rules as halo/icons.py. No retained frame cache.</summary>
public sealed partial class IconRenderer : IDisposable
{
    private readonly object glyphGate = new();
    private readonly Dictionary<string, (SKColor[] Pixels, long Use)> glyphs = new(StringComparer.Ordinal);
    private long glyphUse;
    private readonly object renderGate = new();
    private SKBitmap? high, output;
    private SKCanvas? highCanvas, outputCanvas;
    private bool disposed;
    public void Dispose() { lock(renderGate) { disposed=true; DisposePercentageTypeface(); highCanvas?.Dispose(); outputCanvas?.Dispose(); high?.Dispose(); output?.Dispose(); high=null; output=null; } }

    // At most four physical-size glyphs (~16 KiB at 32 px), no frame/HICON/native-object cache.
    public int CachedGlyphCount { get { lock (glyphGate) return glyphs.Count; } }
    public const int ChargingFrames = 90;
    public const double ChargingPeriodSeconds = 3;
    public static double BreathLevel(double phase) => .12 + .88 * Math.Pow(.5 + .5 * Math.Cos(2 * Math.PI * phase), .7);
    public static int SizeForDpi(uint dpi) => dpi <= 96 ? 16 : dpi <= 120 ? 20 : dpi <= 144 ? 24 : 32;
    /// <summary>The default "Ring colour" rule; every renderer goes through <see cref="RingColor.Arc"/>.</summary>
    public static SKColor ArcColor(int? level, bool charging, int low, SKColor foreground) =>
        RingColor.Default.Arc(level, charging, low, foreground);

    public SafeHIcon RenderHIcon(IconRenderOptions options) => SafeHIcon.Create(Render(options));

    public RenderedIcon Render(IconRenderOptions o)
    {
        lock(renderGate) { ObjectDisposedException.ThrowIf(disposed,this); return RenderCore(o); }
    }
    private RenderedIcon RenderCore(IconRenderOptions o)
    {
        if (o.Size is not (16 or 20 or 24 or 32)) throw new ArgumentOutOfRangeException(nameof(o.Size));
        if (o.Level is < 0 or > 100) throw new ArgumentOutOfRangeException(nameof(o.Level));
        if (!double.IsFinite(o.AnimationPhase)) throw new ArgumentOutOfRangeException(nameof(o.AnimationPhase));
        bool active = o.Online && (o.Level.HasValue || o.Charging || o.ForceActive);
        byte alpha = active ? (byte)255 : (byte)110;
        SKColor fg = o.LightTaskbar ? SKColors.Black : SKColors.White;
        if (output?.Width != o.Size)
        {
            highCanvas?.Dispose(); outputCanvas?.Dispose(); high?.Dispose(); output?.Dispose();
            high = new(new SKImageInfo(o.Size*4,o.Size*4,SKColorType.Bgra8888,SKAlphaType.Premul));
            output = new(new SKImageInfo(o.Size,o.Size,SKColorType.Bgra8888,SKAlphaType.Premul));
            highCanvas = new(high); outputCanvas = new(output);
        }
        var canvas = highCanvas!;
        canvas.Clear(SKColors.Transparent); canvas.Save(); canvas.Scale(4);
        bool number = !o.RingOnly && o.Percentage && o.Level.HasValue;
        if (!number && !o.RingOnly && o.CustomSvg is not null) DrawSvg(canvas,o,fg.WithAlpha(NeutralAlpha(alpha)));
        canvas.Restore(); canvas.Flush();
        var target=outputCanvas!; target.Clear(SKColors.Transparent);
        byte[] ring = RenderPillowRing(o, active, fg);
        Marshal.Copy(ring, 0, output!.GetPixels(), ring.Length);
        target.DrawBitmap(high!,new SKRect(0,0,o.Size,o.Size),new SKSamplingOptions(SKCubicResampler.Mitchell));
        if (number) DrawNumber(target,o,fg,active,alpha);
        // Python composites its reviewed physical glyph masks AFTER reducing the ring.
        if (!o.RingOnly && !(o.Percentage && o.Level.HasValue) && o.CustomSvg is null) DrawGlyph(target,o,fg,alpha);
        target.Flush();
        byte[] bytes=new byte[o.Size*o.Size*4];
        Marshal.Copy(output!.GetPixels(),bytes,0,bytes.Length);
        return new(o.Size, bytes);
    }

    /// <summary>Render the repository's vector pictogram at the control's physical size, without a tray ring.</summary>
    public byte[] RenderPictogramPng(string kind, int pixels, bool light, bool filled = false, string? customSvg = null)
    {
        if (pixels is < 1 or > 512) throw new ArgumentOutOfRangeException(nameof(pixels));
        ObjectDisposedException.ThrowIf(disposed, this);
        string name = kind switch {
            "M" => "mouse", "K" => "keyboard", "H" or "headset" => "headphones", "microphone" or "C" => "mic",
            "health" => "heart-pulse", "smart_home" => "house", "phone" => "smartphone", "display" => "tv-minimal", "tracker" => "radar",
            "G" or "gamepad" or "xbox" or "playstation" or "nintendo" or "dualshock" or "dualsense" or "ps4" or "ps5" => "gamepad-2", _ => kind };
        if (customSvg is null)
        {
            var assembly = typeof(IconRenderer).Assembly;
            using var source = (filled ? assembly.GetManifestResourceStream($"HaloBattery.GlyphVectors.Filled.lucide-{name}.svg") : null)
                ?? assembly.GetManifestResourceStream($"HaloBattery.GlyphVectors.lucide-{name}.svg")
                ?? assembly.GetManifestResourceStream("HaloBattery.GlyphVectors.lucide-bluetooth.svg")
                ?? throw new InvalidOperationException("Missing repository device vector.");
            using var reader = new StreamReader(source); customSvg = reader.ReadToEnd();
        }
        using var highBitmap = new SKBitmap(new SKImageInfo(pixels * 4, pixels * 4, SKColorType.Bgra8888, SKAlphaType.Premul));
        using (var canvas = new SKCanvas(highBitmap)) {
            canvas.Clear(SKColors.Transparent); canvas.Scale(4);
            DrawSvg(canvas, new(null, Size:pixels, CustomSvg:customSvg), light ? SKColors.Black : SKColors.White, fullSize:true);
        }
        using var bitmap = new SKBitmap(new SKImageInfo(pixels,pixels,SKColorType.Bgra8888,SKAlphaType.Premul));
        using (var canvas = new SKCanvas(bitmap)) {
            canvas.Clear(SKColors.Transparent);canvas.DrawBitmap(highBitmap,new SKRect(0,0,pixels,pixels),new SKSamplingOptions(SKCubicResampler.Mitchell));
        }
        using var image = SKImage.FromBitmap(bitmap);using var png = image.Encode(SKEncodedImageFormat.Png,100);
        return png.ToArray();
    }

    // Geometry is generated from Python's integer 256px ImageDraw raster and BOX filter.
    // Four lazy coverage entries at most: 16 KiB resident at the largest physical size.
    private readonly Dictionary<string, (byte[] Bytes, long Use)> rings = new();
    private long ringUse;
    public int CachedRingCount => rings.Count;
    private byte[] RenderPillowRing(IconRenderOptions o, bool active, SKColor foreground)
    {
        string state = !active ? "0" : o.Level?.ToString(CultureInfo.InvariantCulture)
            ?? (o.Charging ? (101 + (int)Math.Floor((o.AnimationPhase % 1 + 1) % 1 * ChargingFrames + 1e-8)).ToString(CultureInfo.InvariantCulture) : "unknown");
        string name = $"{o.Size}-{(o.ClassicRing ? 1 : 0)}-{state}.bin";
        if (!rings.TryGetValue(name, out var item))
        {
            using var stream = typeof(IconRenderer).Assembly.GetManifestResourceStream("HaloBattery.Core.Rendering.PillowRingCoverage.zip")!;
            using var archive = new System.IO.Compression.ZipArchive(stream, System.IO.Compression.ZipArchiveMode.Read);
            using var entry = archive.GetEntry(name)!.Open();
            byte[] coverage = new byte[o.Size * o.Size * 2]; entry.ReadExactly(coverage);
            if (rings.Count == 4) rings.Remove(rings.MinBy(p => p.Value.Use).Key);
            item = (coverage, ++ringUse); rings[name] = item;
        }
        else rings[name] = (item.Bytes, ++ringUse);
        SKColor arc = o.Ring.Arc(o.Level, o.Charging, o.LowThreshold, foreground);
        int arcAlpha = arc == foreground ? 230 : 255;
        if (o.Charging && o.Level.HasValue) arcAlpha = (int)(arcAlpha * BreathLevel(o.AnimationPhase));
        int trackAlpha = NeutralAlpha(active ? 70 : 45);
        byte[] result = new byte[o.Size * o.Size * 4];
        for (int i = 0; i < o.Size * o.Size; i++)
        {
            int a = item.Bytes[i * 2], t = item.Bytes[i * 2 + 1];
            int aa = (a * arcAlpha + 127) / 255, ta = (t * trackAlpha + 127) / 255;
            result[i*4] = (byte)((arc.Blue * aa + foreground.Blue * ta + 127) / 255);
            result[i*4+1] = (byte)((arc.Green * aa + foreground.Green * ta + 127) / 255);
            result[i*4+2] = (byte)((arc.Red * aa + foreground.Red * ta + 127) / 255);
            result[i*4+3] = (byte)Math.Min(255, aa + ta);
        }
        return result;
    }

    private static byte NeutralAlpha(int alpha) => (byte)Math.Round(alpha * 230 / 255d);

    public static (float StrokeWidth, float Radius) RingGeometry(int size, bool classic)
    {
        if (size is not (16 or 20 or 24 or 32)) throw new ArgumentOutOfRangeException(nameof(size));
        float stroke=(classic?6.5f:4f)*size/64f;
        return (stroke,(size*63f/64f-stroke)/2);
    }

    private static void StorePixel(byte[] bytes, int pixel, SKColor color, byte alpha)
    {
        int offset = pixel * 4;
        bytes[offset] = (byte)((color.Blue * alpha + 127) / 255);
        bytes[offset + 1] = (byte)((color.Green * alpha + 127) / 255);
        bytes[offset + 2] = (byte)((color.Red * alpha + 127) / 255);
        bytes[offset + 3] = alpha;
    }

    private void DrawGlyph(SKCanvas canvas, IconRenderOptions o, SKColor fg, byte alpha)
    {
        string kind = o.Kind switch
        {
            "M" => "mouse", "H" => "headset", "K" => "keyboard", "B" => "bluetooth",
            "C" or "mic" => "microphone", "G" or "xbox" or "dualshock" or "dualsense" or "ps4" or "ps5" => "gamepad", _ => o.Kind,
        };
        bool controller = kind == "gamepad";
        bool branded = controller && o.Brand is "xbox" or "playstation" or "nintendo";
        string name = branded ? o.Brand : kind;
        bool colored = branded && o.BrandColor;
        if (colored && name is "xbox" or "playstation") name += "-color";
        string prefix = "HaloBattery.Core.Rendering.Artwork.";
        string suffix = o.Filled && !branded ? "-filled" : "";
        string classic = o.ClassicRing ? "-classic" : "";
        SKColor[]? pixels = LoadGlyph($"{prefix}{name}{suffix}{classic}-{o.Size}.png", $"{prefix}{name}{classic}-{o.Size}.png");
        if (pixels is null) return;
        using var layer = new SKBitmap(new SKImageInfo(o.Size, o.Size, SKColorType.Bgra8888, SKAlphaType.Premul));
        byte[] bytes = new byte[o.Size * o.Size * 4];
        for (int y = 0; y < o.Size; y++)
            for (int x = 0; x < o.Size; x++)
            {
                var pixel = pixels[y * o.Size + x];
                bool fullColor = colored && o.Brand is "xbox" or "playstation";
                byte mask = fullColor ? pixel.Alpha : pixel.Red;
                var color = fullColor ? pixel : colored ? new SKColor(230, 0, 18) : fg;
                int opacity = colored ? alpha : NeutralAlpha(alpha);
                StorePixel(bytes, y * o.Size + x, color, (byte)Math.Round(mask * opacity / 255d));
            }
        Marshal.Copy(bytes, 0, layer.GetPixels(), bytes.Length);
        canvas.DrawBitmap(layer, new SKRect(0, 0, o.Size, o.Size), new SKSamplingOptions(SKFilterMode.Nearest));
    }

    private SKColor[]? LoadGlyph(string requested, string fallback)
    {
        lock (glyphGate)
        {
            if (glyphs.TryGetValue(requested, out var cached))
            {
                glyphs[requested] = (cached.Pixels, ++glyphUse);
                return cached.Pixels;
            }
            var assembly = typeof(IconRenderer).Assembly;
            using var stream = assembly.GetManifestResourceStream(requested) ?? assembly.GetManifestResourceStream(fallback);
            if (stream is null) return null;
            using var source = SKBitmap.Decode(stream);
            SKColor[] pixels = source.Pixels;
            if (glyphs.Count == 4) glyphs.Remove(glyphs.MinBy(p => p.Value.Use).Key);
            glyphs.Add(requested, (pixels, ++glyphUse));
            return pixels;
        }
    }

    private static void DrawSvg(SKCanvas canvas, IconRenderOptions o, SKColor color, bool fullSize = false)
    {
        // Iconify artwork is local vector geometry only. Never resolve DTD, image, URL or CSS resources.
        if (o.CustomSvg!.Length > 262144) throw new ArgumentException("SVG exceeds the glyph budget.");
        using var reader = XmlReader.Create(new StringReader(o.CustomSvg), new XmlReaderSettings
        { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = 262144 });
        var doc = XDocument.Load(reader);
        string[] allowed = ["svg", "g", "path", "circle", "ellipse", "rect", "line", "polyline", "polygon"];
        foreach (var element in doc.Descendants())
        {
            if (!allowed.Contains(element.Name.LocalName)) throw new ArgumentException("Unsupported SVG element.");
            foreach (var a in element.Attributes())
                if (a.Name.LocalName is "href" or "style" || a.Name.LocalName.StartsWith("on", StringComparison.OrdinalIgnoreCase)
                    || a.Value.Contains("url", StringComparison.OrdinalIgnoreCase)) throw new ArgumentException("External SVG resources are forbidden.");
        }
        using var svg = new SKSvg();
        svg.FromSvg(doc.ToString().Replace("currentColor", "#ffffff", StringComparison.Ordinal));
        var picture = svg.Picture ?? throw new ArgumentException("Invalid SVG.");
        var bounds = picture.CullRect;
        if (bounds.Width <= 0 || bounds.Height <= 0 || !float.IsFinite(bounds.Width) || !float.IsFinite(bounds.Height))
            throw new ArgumentException("Invalid SVG dimensions.");
        canvas.Save();
        // Same central glyph-only disk as the existing Iconify renderer.
        using var clipBuilder = new SKPathBuilder();
        clipBuilder.AddCircle(o.Size / 2f, o.Size / 2f, o.Size * 5.9f / 16);
        using var clip = clipBuilder.Detach();
        if (!fullSize) canvas.ClipPath(clip, SKClipOperation.Intersect, true);
        float extent = fullSize ? o.Size : o.Size * 11.8f / 16;
        float scale = extent / Math.Max(bounds.Width, bounds.Height);
        canvas.Translate(o.Size / 2f, o.Size / 2f);
        canvas.Scale(scale);
        canvas.Translate(-bounds.MidX, -bounds.MidY);
        using var filter = SKColorFilter.CreateBlendMode(color, SKBlendMode.SrcIn);
        using var paint = new SKPaint { ColorFilter = filter };
        canvas.DrawPicture(picture, paint);
        canvas.Restore();
    }
}
