using HaloBattery.Core.Presentation;

namespace HaloBattery.Host.Surfaces;

internal static class NativeSurfaceViewport
{
    internal static NativeSurfaceInterop.POINT Motion(TrayTaskbarEdge edge, double distanceDip, float scale) => edge switch
    {
        TrayTaskbarEdge.Left => new(-(int)Math.Round(distanceDip * scale), 0),
        TrayTaskbarEdge.Right => new((int)Math.Round(distanceDip * scale), 0),
        TrayTaskbarEdge.Top => new(0, -(int)Math.Round(distanceDip * scale)),
        _ => new(0, (int)Math.Round(distanceDip * scale)),
    };
    // The clipping plane stays in desktop coordinates while a native window
    // moves. This is equivalent to the accepted stationary Root work-area clip.
    internal static NativeSurfaceInterop.RECT Clip(NativeSurfaceInterop.RECT window, NativeSurfaceInterop.RECT work)
    {
        int left = (int)Math.Clamp((long)work.Left - window.Left, 0, window.Width);
        int top = (int)Math.Clamp((long)work.Top - window.Top, 0, window.Height);
        int right = (int)Math.Clamp((long)work.Right - window.Left, left, window.Width);
        int bottom = (int)Math.Clamp((long)work.Bottom - window.Top, top, window.Height);
        return new(left, top, right, bottom);
    }
}
