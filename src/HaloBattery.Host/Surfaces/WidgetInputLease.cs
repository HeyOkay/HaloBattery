using static HaloBattery.Host.Surfaces.NativeSurfaceInterop;

namespace HaloBattery.Host.Surfaces;

// InputSwitcher borrows the previous foreground HWND. Keep only the transparent
// input host until the picker leaves, never its rendering resources. Everything
// here runs on the popup thread, not Explorer's attached widget thread.
internal sealed class WidgetInputLease
{
    [ThreadStatic] private static WidgetInputLease? current;
    private static readonly EventProc PickerEvent = OnPickerEvent;
    private nint picker, retiringInput, hook;
    private Action<Action>? post;
    internal bool Active => retiringInput != 0;

    internal static bool Retain(nint hwnd, Action<Action> post)
    {
        if (GetForegroundWindow() != hwnd) return false;
        nint picker = WidgetTaskbar.InputPicker();
        if (picker == 0) return false;
        current?.Release(picker);
        if (current != null) return false;
        uint thread = GetWindowThreadProcessId(picker, out uint pid);
        if (thread == 0 || pid == 0) return false;
        // Subscribe first so a close during setup cannot be lost.
        nint hook = SetWinEventHook(0x8001, 0x8017, 0, PickerEvent, pid, thread, 0);
        if (hook == 0) return false;
        var lease = new WidgetInputLease { post = post, hook = hook };
        if (WidgetTaskbar.InputPicker() != picker ||
            !lease.TryRetain(hwnd, GetForegroundWindow(), picker, static h => SetCloaked(h, true)))
        {
            UnhookWinEvent(hook);
            return false;
        }
        current = lease;
        return true;
    }

    private static void OnPickerEvent(nint hook, uint type, nint hwnd, int obj, int child, uint thread, uint time)
    {
        if (current is not { } lease || lease.hook != hook ||
            !lease.IsPickerDeparture(hwnd, obj, child, type)) return;
        // Out-of-context destroy/hide/cloak notifications arrive on the
        // installing thread. Leave the callback before destroying our HWND.
        lease.post?.Invoke(() => lease.Release(type == 0x8001 ? 0 : WidgetTaskbar.InputPicker()));
    }

    internal bool IsPickerDeparture(nint hwnd, int obj, int child, uint type) =>
        Active && hwnd == picker && obj == 0 && child == 0 && type is 0x8001 or 0x8003 or 0x8017;

    internal static void Shutdown() => current?.Release(0);

    private void Release(nint visiblePicker)
    {
        if (current != this) return;
        nint retired = TakeExpired(visiblePicker);
        if (retired == 0) return;
        current = null;
        UnhookWinEvent(hook);
        DestroyWindow(retired);
    }

    internal bool TryRetain(nint hwnd, nint foreground, nint visiblePicker, Func<nint, bool> cloak)
    {
        if (Active || hwnd == 0 || foreground != hwnd || visiblePicker == 0 || !cloak(hwnd)) return false;
        picker = visiblePicker;
        retiringInput = hwnd;
        return true;
    }

    internal nint TakeExpired(nint visiblePicker = 0)
    {
        if (visiblePicker == picker) return 0;
        nint retired = retiringInput;
        retiringInput = picker = 0;
        return retired;
    }
}
