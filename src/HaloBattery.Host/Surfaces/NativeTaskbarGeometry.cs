namespace HaloBattery.Host.Surfaces;

/// <summary>Excludes the taskbar from a monitor's work area when auto-hide reports the full screen.</summary>
internal static class NativeTaskbarGeometry
{
    internal static NativeSurfaceInterop.RECT ExcludeTaskbar(NativeSurfaceInterop.RECT monitor, NativeSurfaceInterop.RECT work, NativeSurfaceInterop.RECT? taskbar)
    {
        if (taskbar is not { } bar || bar.Width <= 0 || bar.Height <= 0 || monitor.Width <= 0 || monitor.Height <= 0) return work;
        long barCenterX = (long)bar.Left + bar.Right, barCenterY = (long)bar.Top + bar.Bottom;
        long monitorCenterX = (long)monitor.Left + monitor.Right, monitorCenterY = (long)monitor.Top + monitor.Bottom;
        var result = work;
        if (bar.Width >= bar.Height)
        {
            int thickness = Math.Min(bar.Height, monitor.Height / 2);
            if (barCenterY >= monitorCenterY) result.Bottom = Math.Min(work.Bottom, monitor.Bottom - thickness);
            else result.Top = Math.Max(work.Top, monitor.Top + thickness);
        }
        else
        {
            int thickness = Math.Min(bar.Width, monitor.Width / 2);
            if (barCenterX >= monitorCenterX) result.Right = Math.Min(work.Right, monitor.Right - thickness);
            else result.Left = Math.Max(work.Left, monitor.Left + thickness);
        }
        return result.Width > 0 && result.Height > 0 ? result : work;
    }
}
