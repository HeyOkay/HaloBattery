using HaloBattery.Core.Presentation;

namespace HaloBattery.Host.Surfaces;

/// <summary>Excludes auto-hide taskbars from a monitor's work area.</summary>
internal static class NativeTaskbarGeometry
{
    internal const int MinVisibleThickness = 12;

    internal static uint AppBarEdge(TrayTaskbarEdge edge) => edge switch
    {
        TrayTaskbarEdge.Left => 0u,
        TrayTaskbarEdge.Top => 1u,
        TrayTaskbarEdge.Right => 2u,
        _ => 3u
    };

    internal static NativeSurfaceInterop.RECT ExcludeAutoHideBars(
        NativeSurfaceInterop.RECT monitor,
        NativeSurfaceInterop.RECT work,
        Func<NativeSurfaceInterop.RECT, TrayTaskbarEdge, NativeSurfaceInterop.RECT?> autoHideBar)
    {
        if (monitor.Width <= 0 || monitor.Height <= 0) return work;
        var result = work;
        result = ExcludeEdge(monitor, result, TrayTaskbarEdge.Bottom, autoHideBar(monitor, TrayTaskbarEdge.Bottom));
        result = ExcludeEdge(monitor, result, TrayTaskbarEdge.Top, autoHideBar(monitor, TrayTaskbarEdge.Top));
        result = ExcludeEdge(monitor, result, TrayTaskbarEdge.Left, autoHideBar(monitor, TrayTaskbarEdge.Left));
        result = ExcludeEdge(monitor, result, TrayTaskbarEdge.Right, autoHideBar(monitor, TrayTaskbarEdge.Right));
        return result.Width > 0 && result.Height > 0 ? result : work;
    }

    internal static NativeSurfaceInterop.RECT ExcludeEdge(
        NativeSurfaceInterop.RECT monitor,
        NativeSurfaceInterop.RECT work,
        TrayTaskbarEdge edge,
        NativeSurfaceInterop.RECT? taskbar)
    {
        if (taskbar is not { } bar || bar.Width <= 0 || bar.Height <= 0 || monitor.Width <= 0 || monitor.Height <= 0) return work;
        bool horizontal = edge is TrayTaskbarEdge.Top or TrayTaskbarEdge.Bottom;
        int rawThickness = horizontal ? bar.Height : bar.Width;
        if (rawThickness < MinVisibleThickness) return work;
        int thickness = Math.Min(rawThickness, (horizontal ? monitor.Height : monitor.Width) / 2);
        var result = work;
        switch (edge)
        {
            case TrayTaskbarEdge.Bottom: result.Bottom = Math.Min(work.Bottom, monitor.Bottom - thickness); break;
            case TrayTaskbarEdge.Top: result.Top = Math.Max(work.Top, monitor.Top + thickness); break;
            case TrayTaskbarEdge.Right: result.Right = Math.Min(work.Right, monitor.Right - thickness); break;
            case TrayTaskbarEdge.Left: result.Left = Math.Max(work.Left, monitor.Left + thickness); break;
        }
        return result.Width > 0 && result.Height > 0 ? result : work;
    }
}
