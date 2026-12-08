using SkiaSharp;

namespace HaloBattery.Host.Surfaces;

internal readonly record struct NativeSurfaceShadowLayout(int Width, int Height, int Padding, int ContentWidth, int ContentHeight, float Scale)
{
    internal long Bytes => (long)Width * Height * 4;
    internal static NativeSurfaceShadowLayout Create(int width, int height, float scale)
    {
        if (width is < 1 or > 8192 || height is < 1 or > 8192 || !float.IsFinite(scale) || scale is < .5f or > 8)
            throw new ArgumentOutOfRangeException(nameof(width), "Invalid native shadow dimensions or DPI.");
        int padding = (int)Math.Round(80 * scale);
        int fullWidth = checked(width + 2 * padding), fullHeight = checked(height + 2 * padding);
        if ((long)fullWidth * fullHeight > 16_777_216)
            throw new ArgumentOutOfRangeException(nameof(width), "Native shadow exceeds its bounded 1x raster budget.");
        return new(fullWidth, fullHeight, padding, width, height, scale);
    }
}

/// <summary>Historical CPU shadow renderer retained for diagnostic comparisons
/// and immutable baseline tests only. Runtime main panels use the shared native
/// DWM backdrop shadow; painting this extra profile duplicated its density.
/// The panel-interior Clear remains part of the historical renderer.</summary>
internal sealed class NativeSurfaceShadow : IDisposable
{
    internal const float BlurRadiusDip = 28, OffsetDip = 8, CornerRadiusDip = 8, PaddingDip = 80;
    private readonly SKPaint paint = new() { IsAntialias = true };
    private readonly SKPaint knockout = new() { IsAntialias = true, BlendMode = SKBlendMode.Clear };
    private float scale;private bool disposed;
    internal static byte Alpha(bool light) => light ? (byte)0x4D : (byte)0x66;
    internal static float SigmaPixels(float scale) => BlurRadiusDip * scale / 3;
    internal void Draw(SKCanvas canvas, NativeSurfaceShadowLayout layout, bool light)
    {
        ObjectDisposedException.ThrowIf(disposed,this);
        if (scale != layout.Scale)
        {
            paint.MaskFilter?.Dispose();
            paint.MaskFilter = SKMaskFilter.CreateBlur(SKBlurStyle.Normal, SigmaPixels(layout.Scale));
            scale = layout.Scale;
        }
        paint.Color = new(0, 0, 0, Alpha(light));
        float left = layout.Padding, top = layout.Padding + OffsetDip * layout.Scale;
        canvas.DrawRoundRect(new SKRect(left, top, left + layout.ContentWidth, top + layout.ContentHeight),
            CornerRadiusDip * layout.Scale, CornerRadiusDip * layout.Scale, paint);
        // Acrylic is translucent: leaving the blurred silhouette underneath
        // the panel darkens its entire interior and compounds the perimeter.
        // Clear the ACTUAL panel, not the downward-offset shadow silhouette.
        // This changes only the owned shadow bitmap; border/grain stay intact.
        float panelTop=layout.Padding;
        canvas.DrawRoundRect(new SKRect(left,panelTop,left+layout.ContentWidth,panelTop+layout.ContentHeight),
            CornerRadiusDip*layout.Scale,CornerRadiusDip*layout.Scale,knockout);
    }
    public void Dispose() { if(disposed)return;disposed=true;paint.MaskFilter?.Dispose(); paint.MaskFilter = null; paint.Dispose();knockout.Dispose(); }
}
