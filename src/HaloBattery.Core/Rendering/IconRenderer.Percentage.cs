using System.Globalization;
using System.Runtime.InteropServices;
using SkiaSharp;

namespace HaloBattery.Core.Rendering;

public sealed partial class IconRenderer
{
    private readonly Func<SKTypeface?>? percentageFontSource;
    private SKTypeface? percentageTypeface;
    private bool ownsPercentageTypeface;
    private SKBitmap? percentageMaster;
    private SKCanvas? percentageCanvas;
    private SKFont? percentageFont;
    private readonly Dictionary<(int Level, int Size, uint Ink), (SKBitmap Image, long Use)> percentageImages = new();
    private readonly Dictionary<int, BoxRange[]> percentageFilters = new();
    private long percentageUse;
    internal int CachedPercentageImageCount => percentageImages.Count;
    internal const int PercentageMasterSize = 256;
    private sealed record BoxRange(int Start, int[] Weights);
    public IconRenderer() { }
    internal IconRenderer(Func<SKTypeface?> percentageFontSource) => this.percentageFontSource=percentageFontSource ?? throw new ArgumentNullException(nameof(percentageFontSource));
    internal bool PercentageFontLoaded {get {lock(renderGate)return percentageTypeface is not null;}}
    internal string PercentageFontFamily {get {lock(renderGate)return PercentageTypeface().FamilyName;}}
    // Python 1.18 uses segoeuib.ttf; the 80px Settings preview is generated from
    // that same release face. Keep it lazy and owned, without a bundled UI font.
    private SKTypeface PercentageTypeface()
    {
        if(percentageTypeface is not null)return percentageTypeface;
        ObjectDisposedException.ThrowIf(disposed,this);
        try
        {
            if (percentageFontSource is not null) percentageTypeface = percentageFontSource();
            else
            {
                // Use the exact release file before a font-manager family alias.
                string path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Fonts), "segoeuib.ttf");
                percentageTypeface = File.Exists(path) ? SKTypeface.FromFile(path) : null;
                percentageTypeface ??= SKTypeface.FromFamilyName("Segoe UI", SKFontStyle.Bold);
            }
        }
        catch(Exception error) when(error is IOException or ArgumentException or InvalidOperationException or System.Runtime.InteropServices.ExternalException) { }
        percentageTypeface ??= SKTypeface.FromFamilyName("Arial",SKFontStyle.Bold);
        ownsPercentageTypeface=percentageTypeface is not null;
        percentageTypeface ??= SKTypeface.Default;
        return percentageTypeface;
    }
    private void DisposePercentageTypeface()
    {
        foreach (var item in percentageImages.Values) item.Image.Dispose();
        percentageImages.Clear(); percentageFilters.Clear();
        percentageFont?.Dispose(); percentageFont = null;
        percentageCanvas?.Dispose(); percentageCanvas = null;
        percentageMaster?.Dispose(); percentageMaster = null;
        if(ownsPercentageTypeface)percentageTypeface?.Dispose();
        percentageTypeface=null;ownsPercentageTypeface=false;
    }

    // halo/icons.py v1.18.0: _number uses a fixed64*4 master, integer font
    // fitting and advance-inclusive BASIC layout. A tight ink box at tray size
    // enlarges the digits; a size*4 raster/Mitchell pass cannot reproduce BOX.
    // Explicit grayscale AA without hinting keeps outlines independent of the
    // small-size native font grid. FreeType and Skia coverage are not identical.
    private void DrawNumber(SKCanvas target, IconRenderOptions o, SKColor foreground, bool active, byte alpha)
    {
        SKColor color = active ? ArcColor(o.Level, false, o.LowThreshold, foreground) : foreground;
        color = color.WithAlpha(color == foreground ? NeutralAlpha(alpha) : alpha);
        var key = (o.Level!.Value, o.Size, (uint)color);
        if (!percentageImages.TryGetValue(key, out var cached))
        {
            var image = RasterizePercentage(o.Level.Value.ToString(CultureInfo.InvariantCulture), o.Size, color, caption: false);
            if (percentageImages.Count == 4)
            {
                var oldest = percentageImages.MinBy(item => item.Value.Use);
                oldest.Value.Image.Dispose(); percentageImages.Remove(oldest.Key);
            }
            cached = (image, ++percentageUse); percentageImages.Add(key, cached);
        }
        else percentageImages[key] = (cached.Image, ++percentageUse);
        target.DrawBitmap(cached.Image, new SKRect(0, 0, o.Size, o.Size), new SKSamplingOptions(SKFilterMode.Nearest));
    }

    /// <summary>Owned square bitmap with centered percentage text for a taskbar caption.</summary>
    public SKBitmap RenderPercentageLabel(int level, int size, bool lightTaskbar, bool showPercentSign = true)
    {
        if (level is < 0 or > 100) throw new ArgumentOutOfRangeException(nameof(level));
        if (size is < 1 or > 128) throw new ArgumentOutOfRangeException(nameof(size));
        lock (renderGate)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            var ink = (lightTaskbar ? SKColors.Black : SKColors.White).WithAlpha(NeutralAlpha(255));
            string number = level.ToString(CultureInfo.InvariantCulture);
            return RasterizePercentage(showPercentSign ? number + "%" : number, size, ink, caption: true);
        }
    }

    private SKBitmap RasterizePercentage(string text, int size, SKColor color, bool caption)
    {
        percentageFont ??= new SKFont(PercentageTypeface(), 168)
        {
            Hinting = SKFontHinting.None, Edging = SKFontEdging.Antialias,
            Subpixel = true, LinearMetrics = true
        };
        // A fixed em keeps "0%" and "100%" on the same baseline below the icon.
        // The ring uses its original narrower fitting box and may shrink three digits.
        int fontSize = caption ? 84 : 168;
        SKRect box = default;
        Span<int> offsets = stackalloc int[4];
        for (int step = 0; step < 6; step++)
        {
            percentageFont.Size = fontSize;
            box = MeasurePercentageBasic(percentageFont, text, offsets);
            double fit = Math.Min((caption ? 244d : 160d) / Math.Max(1, box.Width),
                (caption ? 68d : 120d) / Math.Max(1, box.Height));
            if (fit >= .98) break;
            fontSize = Math.Max(8, (int)(fontSize * fit));
        }
        percentageMaster ??= new SKBitmap(new SKImageInfo(PercentageMasterSize, PercentageMasterSize,
            SKColorType.Alpha8, SKAlphaType.Premul));
        percentageCanvas ??= new SKCanvas(percentageMaster);
        percentageCanvas.Clear(SKColors.Transparent);
        using (var ink = new SKPaint { IsAntialias = true, Color = SKColors.White })
        {
            float x = 128 - box.MidX, y = 128 - box.MidY;
            for (int i = 0; i < text.Length; i++)
                percentageCanvas.DrawText(text[i].ToString(), x + offsets[i], y, SKTextAlign.Left, percentageFont, ink);
        }
        percentageCanvas.Flush();
        byte[] mask = new byte[PercentageMasterSize * PercentageMasterSize];
        Marshal.Copy(percentageMaster.GetPixels(), mask, 0, mask.Length);
        // Apply semantic opacity before BOX, once; no gamma correction or
        // artificial thinning. Premultiply final colour once after reduction.
        for (int i = 0; i < mask.Length; i++) mask[i] = (byte)((mask[i] * color.Alpha + 127) / 255);
        if (!percentageFilters.TryGetValue(size, out var filters))
        {
            if (percentageFilters.Count >= 8) percentageFilters.Clear();
            percentageFilters.Add(size, filters = PercentageBoxRanges(size));
        }
        var reduced = ReducePercentageMask(mask, size, filters);
        byte[] pixels = new byte[size * size * 4];
        for (int i = 0; i < reduced.Length; i++) StorePixel(pixels, i, color, reduced[i]);
        var image = new SKBitmap(new SKImageInfo(size, size, SKColorType.Bgra8888, SKAlphaType.Premul));
        Marshal.Copy(pixels, 0, image.GetPixels(), pixels.Length);
        return image;
    }

    private static SKRect MeasurePercentageBasic(SKFont font, string text, Span<int> offsets)
    {
        int pen = 0;
        float left = 0, top = 0, right = 0, bottom = 0;
        for (int i = 0; i < text.Length; i++)
        {
            offsets[i] = pen;
            float advance = font.MeasureText(text[i].ToString(), out var ink);
            left = Math.Min(left, (float)Math.Floor(pen + ink.Left));
            top = Math.Min(top, (float)Math.Floor(ink.Top));
            right = Math.Max(right, (float)Math.Ceiling(pen + ink.Right));
            bottom = Math.Max(bottom, (float)Math.Ceiling(ink.Bottom));
            pen += (int)Math.Floor(advance + .5);
            right = Math.Max(right, pen);
        }
        return new(left, top, right, bottom);
    }

    // Pillow12.2 libImaging/Resample.c BOX: asymmetric support boundary,
    // normalized22-bit coefficients and byte rounding after each separable pass.
    private static BoxRange[] PercentageBoxRanges(int output)
    {
        double scale = (double)PercentageMasterSize / output, support = scale / 2;
        var ranges = new BoxRange[output];
        for (int n = 0; n < output; n++)
        {
            double center = (n + .5) * scale;
            int start = Math.Max(0, (int)(center - support + .5));
            int end = Math.Min(PercentageMasterSize, (int)(center + support + .5));
            var weights = new int[end - start];
            int count = 0;
            for (int k = 0; k < weights.Length; k++)
            {
                double distance = (k + start - center + .5) / scale;
                if (distance > -.5 && distance <= .5) { weights[k] = 1; count++; }
            }
            for (int k = 0; k < weights.Length; k++) weights[k] = (int)(.5 + (double)weights[k] / count * (1 << 22));
            ranges[n] = new(start, weights);
        }
        return ranges;
    }

    internal static byte[] ReducePercentageMask(ReadOnlySpan<byte> mask, int output)
    {
        if (mask.Length != PercentageMasterSize * PercentageMasterSize || output is not (16 or 20 or 24 or 32))
            throw new ArgumentException("Invalid numeric master or output size.");
        return ReducePercentageMask(mask, output, PercentageBoxRanges(output));
    }

    private static byte[] ReducePercentageMask(ReadOnlySpan<byte> mask, int output, BoxRange[] ranges)
    {
        byte[] horizontal = new byte[PercentageMasterSize * output], result = new byte[output * output];
        for (int y = 0; y < PercentageMasterSize; y++)
            for (int x = 0; x < output; x++)
            {
                var range = ranges[x]; int sum = 1 << 21;
                for (int k = 0; k < range.Weights.Length; k++) sum += mask[y * PercentageMasterSize + range.Start + k] * range.Weights[k];
                horizontal[y * output + x] = (byte)Math.Clamp(sum >> 22, 0, 255);
            }
        for (int y = 0; y < output; y++)
            for (int x = 0; x < output; x++)
            {
                var range = ranges[y]; int sum = 1 << 21;
                for (int k = 0; k < range.Weights.Length; k++) sum += horizontal[(range.Start + k) * output + x] * range.Weights[k];
                result[y * output + x] = (byte)Math.Clamp(sum >> 22, 0, 255);
            }
        return result;
    }
}
