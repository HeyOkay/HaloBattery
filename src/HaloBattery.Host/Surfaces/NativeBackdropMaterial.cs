namespace HaloBattery.Host.Surfaces;

internal enum NativeBackdropBackend { CanonicalTintSwca, SystemTransient }

internal static class NativeBackdropMaterial
{
    // The canonical path is WS_POPUP only. Framed styles remain an
    // explicit diagnostic variant, never the default or an automatic fallback.
    internal const bool DefaultNativeFrameHint=false;
    // Canonical SWCA has no system-backdrop state to clear. Attribute38 is
    // reserved for the explicit experimental SystemTransient probe.
    internal static int? SystemBackdropType(NativeBackdropBackend backend)=>backend==NativeBackdropBackend.SystemTransient?3:null;
    internal static uint WindowStyle(bool nativeFrameHint)=>nativeFrameHint?0x80C40000u:0x80000000u;
    internal static double TintOpacity(bool light)=>light ? .30 : .55;
    internal static double SourceLuminosityOpacity(bool light)=>light ? .90 : .94;
    internal static uint TintAbgr(bool light)
    {
        uint gray=light?243u:32u;
        uint alpha=(uint)Math.Round(TintOpacity(light)*255,MidpointRounding.AwayFromZero);
        return (alpha<<24)|(gray<<16)|(gray<<8)|gray;
    }
    // Every level is one ordered group. No auxiliary HWND owns its content
    // window, which would force an incorrect owner-above-shadow z-order.
    internal static nint[] WindowsBottomToTop(nint shadow,nint backdrop,nint content)=>
        new[]{shadow,backdrop,content}.Where(handle=>handle!=0).ToArray();
}
