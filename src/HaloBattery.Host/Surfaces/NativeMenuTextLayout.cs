using SkiaSharp;

namespace HaloBattery.Host.Surfaces;

internal static class NativeMenuTextLayout
{
    // CustomTrayMenuWindow.Measure constructs a new unattached TextBlock.
    // Cache its 96-DPI desired size, independently of the live window DPI.
    internal const float MeasurementScale = 1;
    internal static float LineHeight(SKTypeface face,float size)=>NativeSurfaceText.FullLine(face,size,MeasurementScale).Height;
    internal static float Measure(string text,SKTypeface face,float size,string? fallback=null)=>NativeSurfaceText.DesiredWidth(text,face,size,MeasurementScale,fallback);
    internal static SKPoint Origin(SKTypeface face,float size,float x,float top,float scale)
    {
        var metrics=NativeSurfaceText.FullLine(face,size,scale);
        // Canvas X remains fractional. The accepted renderer snaps final Y,
        // not every text origin's X (22.5px at125% must not become23px).
        return new(x,NativeSurfaceText.LayoutRound(NativeSurfaceText.LayoutRound(top,scale)+metrics.Baseline,scale));
    }
}
