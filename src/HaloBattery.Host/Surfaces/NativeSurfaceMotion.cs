namespace HaloBattery.Host.Surfaces;

internal readonly record struct NativeSurfaceFrame(double Opacity,double TranslationDip);

/// <summary>Accepted 4.2 composition curves evaluated on the native timer.
/// Bezier x controls 0/0 (entry) and 1/1 (exit) admit exact cubic inverses.</summary>
internal static class NativeSurfaceMotion
{
    internal const int EntryMs=250,ExitMs=167;internal const double EntryDip=36;
    internal static byte Alpha255(double opacity)=>(byte)Math.Clamp(Math.Round(255*opacity),0,255);
    internal static NativeSurfaceFrame Evaluate(bool entering,bool fadeOnly,double progress,double exitStartOpacity=1,double exitStartTranslation=0)
    {
        progress=Math.Clamp(progress,0,1);double t=entering?Math.Cbrt(progress):1-Math.Cbrt(1-progress);double eased=t*t*(3-2*t);
        return entering?new(eased,fadeOnly?0:EntryDip*(1-eased)):new(exitStartOpacity*(1-eased),fadeOnly?0:exitStartTranslation+(EntryDip-exitStartTranslation)*eased);
    }
}
