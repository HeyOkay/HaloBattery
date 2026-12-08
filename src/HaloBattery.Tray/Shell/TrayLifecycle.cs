using HaloBattery.Tray.Lifecycle;

namespace HaloBattery.Tray.Shell;

internal enum TrayLifecycleAction { None, Redraw, ExplorerRestarted, Suspend, Resume, DevicesChanged }

/// <summary>Thin Shell message policy plus modern source transitions. DeviceWatcher owns debounce.</summary>
internal sealed class TrayLifecycle(uint taskbarCreated)
{
    public bool Suspended { get; private set; }
    public TrayLifecycleAction Message(uint message, nuint unused = 0)
    {
        if (taskbarCreated != 0 && message == taskbarCreated) return TrayLifecycleAction.ExplorerRestarted;
        // The hidden callback HWND need not share the taskbar's monitor/DPI.
        // Display/settings broadcasts also invalidate Shell metrics.
        return message is 0x02E0 or 0x001A or 0x007E
            ? TrayLifecycleAction.Redraw : TrayLifecycleAction.None; // DPI / SETTINGCHANGE / DISPLAYCHANGE
    }
    public TrayLifecycleAction Signal(LifecycleSignal signal)
    {
        switch (signal)
        {
            case LifecycleSignal.ThemeChanged: return TrayLifecycleAction.Redraw;
            case LifecycleSignal.DevicesChanged: return TrayLifecycleAction.DevicesChanged;
            case LifecycleSignal.Suspend:
                if (Suspended) return TrayLifecycleAction.None;
                Suspended = true; return TrayLifecycleAction.Suspend;
            case LifecycleSignal.Resume:
                if (!Suspended) return TrayLifecycleAction.None;
                Suspended = false; return TrayLifecycleAction.Resume;
            default: return TrayLifecycleAction.None;
        }
    }
}
