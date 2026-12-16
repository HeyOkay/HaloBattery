using System.Runtime.InteropServices;
using static HaloBattery.Host.Surfaces.NativeSurfaceInterop;

namespace HaloBattery.Host.Surfaces;

internal readonly record struct WidgetTaskbar(nint Shell, int Right, int Top, int Height, uint Dpi)
{
    internal static WidgetTaskbar? Locate()
    {
        nint shell = FindWindowW("Shell_TrayWnd", null);
        if (shell == 0 || !IsWindowVisible(shell) || ReadDwmInt(shell, 14) > 0) return null;
        nint tray = FindWindowExW(shell, 0, "TrayNotifyWnd", null);
        if (tray == 0 || !IsWindowVisible(tray)) return null;
        var bar = Bounds(shell);
        var notify = Bounds(tray);
        var monitor = new MONITORINFO { Size = (uint)Marshal.SizeOf<MONITORINFO>() };
        if (!GetMonitorInfoW(MonitorFromPoint(default, 1), ref monitor)) return null;
        var screen = monitor.Monitor;
        // A retracted or sliding auto-hide bar leaves a narrow activation strip.
        if (bar.Height is < 12 or > 512 || bar.Width <= bar.Height ||
            bar.Top < screen.Top || bar.Bottom > screen.Bottom ||
            notify.Left <= screen.Left || notify.Left >= screen.Right ||
            notify.Top >= bar.Bottom || notify.Bottom <= bar.Top) return null;

        var foreground = GetForegroundWindow();
        if (foreground != 0 && foreground != shell && IsWindowVisible(foreground))
        {
            var frame = ReadDwmRect(foreground, 9) ?? Bounds(foreground);
            if (Covers(frame, screen) && !Desktop(foreground)) return null;
        }
        // TrayNotifyWnd is Explorer's native proxy for the XAML notification
        // area. Its first button is the overflow chevron when one is present.
        // Leave one physical pixel for fractional-DPI rounding of the proxy.
        return new(shell, notify.Left - 1, bar.Top, bar.Height, DpiAt(notify.Left, bar.Top));
    }

    internal static bool Covers(RECT frame, RECT screen) =>
        frame.Left <= screen.Left && frame.Top <= screen.Top &&
        frame.Right >= screen.Right && frame.Bottom >= screen.Bottom;

    private static unsafe bool Desktop(nint window)
    {
        char* buffer = stackalloc char[64];
        int length = GetClassNameW(window, buffer, 64);
        return new ReadOnlySpan<char>(buffer, length) is "Progman" or "WorkerW";
    }

    // Explorer can place its XAML surface over existing child windows on
    // activation. Leave other independent taskbar widgets above our slot.
    internal void StackChild(nint window)
    {
        nint content = FindWindowExW(Shell, 0, "Windows.UI.Composition.DesktopWindowContentBridge", null);
        if (content == 0) return;
        // While Quick Settings is open, GetWindow(GW_HWNDPREV) can return
        // NULL for every sibling. Walking from the taskbar's first child
        // still gives the actual order without fighting other widgets.
        EnsureAboveContent(Shell, window, content,
            static (shell, after) => FindWindowExW(shell, after, null, null), PlaceChild);
    }

    private static void PlaceChild(nint window, nint after) =>
        SetWindowPos(window, after, 0, 0, 0, 0, 0x0013); // NOMOVE | NOSIZE | NOACTIVATE

    internal static void EnsureAboveContent(nint shell, nint window, nint content,
        Func<nint, nint, nint> next, Action<nint, nint> place)
    {
        bool IsBehind(out nint anchor)
        {
            anchor = 0;
            nint previous = 0;
            bool sawContent = false;
            // Only a complete, positive observation warrants a move. Explorer
            // may recreate or reorder children partway through the walk.
            for (int i = 0; i < 64; i++)
            {
                nint child = next(shell, previous);
                if (child == 0 || child == previous) return false;
                if (child == window) return sawContent;
                if (child == content)
                {
                    if (sawContent) return false;
                    sawContent = true;
                    anchor = previous;
                }
                previous = child;
            }
            return false;
        }

        if (!IsBehind(out nint anchor)) return;
        place(window, anchor);

        // A sibling can disappear or move during placement. Verify the actual
        // order before falling back to HWND_TOP within the taskbar's children.
        if (anchor != 0 && IsBehind(out _)) place(window, 0);
    }

    // Insert directly above the shell, preserving Start, popups and other
    // topmost windows already above it. Never take ownership of Explorer.
    internal void Stack(nint window)
    {
        nint previous = GetWindow(Shell, 3);
        if (previous == window) return;
        if (previous == 0) previous = (GetWindowLongPtrW(Shell, -20) & 8) != 0 ? -1 : 0;
        SetWindowPos(window, previous, 0, 0, 0, 0, 0x0013 | 0x0200);
    }

    [DllImport("user32", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern nint FindWindowW(string cls, string? name);
    [DllImport("user32", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern nint FindWindowExW(nint parent, nint after, string? cls, string? name);
    [DllImport("user32")] private static extern bool IsWindowVisible(nint hwnd);
    [DllImport("user32", ExactSpelling = true)] private static extern unsafe int GetClassNameW(nint hwnd, char* buffer, int length);
}
