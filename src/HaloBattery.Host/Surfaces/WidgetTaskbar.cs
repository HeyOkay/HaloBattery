using System.Runtime.InteropServices;
using static HaloBattery.Host.Surfaces.NativeSurfaceInterop;

namespace HaloBattery.Host.Surfaces;

// Where an auto-hide taskbar stands: fully in view, moving, or parked past
// the screen edge with only its activation strip showing.
internal enum WidgetBarState { Revealed, Sliding, Retracted }

// Hide: no widget. Rest: keep the rendered child attached, run no frames,
// hover or timers. Draw: the normal frame loop.
internal enum WidgetPlan { Hide, Rest, Draw }

internal readonly record struct WidgetTaskbar(nint Shell, int Right, int Top, int Height, uint Dpi)
{
    // While an auto-hide bar is retracted or sliding, the result still names
    // where the bar stands when revealed. #962: report says which check
    // decided, with the rectangles it saw, for the Diagnostics file.
    internal static WidgetTaskbar? Locate(out WidgetBarState state, out WidgetLocateReport report)
    {
        state = WidgetBarState.Retracted;
        report = new(WidgetLocateOutcome.NoTaskbar);
        nint shell = FindWindowW("Shell_TrayWnd", null);
        if (shell == 0) return null;
        if (!IsWindowVisible(shell)) { report = new(WidgetLocateOutcome.TaskbarHidden); return null; }
        if (ReadDwmInt(shell, 14) > 0) { report = new(WidgetLocateOutcome.TaskbarCloaked); return null; }
        nint tray = FindWindowExW(shell, 0, "TrayNotifyWnd", null);
        if (tray == 0) { report = new(WidgetLocateOutcome.NoTray); return null; }
        if (!IsWindowVisible(tray)) { report = new(WidgetLocateOutcome.TrayHidden); return null; }
        var bar = Bounds(shell);
        var notify = Bounds(tray);
        var monitor = new MONITORINFO { Size = (uint)Marshal.SizeOf<MONITORINFO>() };
        report = new(WidgetLocateOutcome.NoMonitor, bar, notify);
        if (!GetMonitorInfoW(MonitorFromPoint(default, 1), ref monitor)) return null;
        var screen = monitor.Monitor;
        report = new(WidgetLocateOutcome.Geometry, bar, notify, screen);
        if (Shift(bar, notify, screen) is not int shift) return null;

        var foreground = GetForegroundWindow();
        if (foreground != 0 && foreground != shell && IsWindowVisible(foreground))
        {
            var frame = ReadDwmRect(foreground, 9) ?? Bounds(foreground);
            long style = GetWindowLongPtrW(foreground, -16); // GWL_STYLE
            if (FullScreen(frame, screen, monitor.Work, IsZoomed(foreground), style) && !Desktop(foreground))
            {
                report = new(WidgetLocateOutcome.FullScreen, bar, notify, screen);
                return null;
            }
        }
        report = new(WidgetLocateOutcome.Ok, bar, notify, screen);
        state = Position(shift, bar.Height);
        // TrayNotifyWnd is Explorer's native proxy for the XAML notification
        // area. Its first button is the overflow chevron when one is present.
        // Leave one physical pixel for fractional-DPI rounding of the proxy.
        int top = bar.Top - shift;
        return new(shell, notify.Left - 1, top, bar.Height, DpiAt(notify.Left, top));
    }

    // #826: a retracted auto-hide bar leaves only a narrow activation strip on
    // the screen, and it slides back in when revealed. Returns how far the bar
    // stands past the screen edge (0 when fully in view, positive below the
    // bottom edge, negative above the top edge), or null when it is no taskbar
    // in reach of the primary screen.
    internal static int? Shift(RECT bar, RECT notify, RECT screen)
    {
        if (bar.Height is < 12 or > 512 || bar.Width <= bar.Height || bar.Height >= screen.Height ||
            notify.Left <= screen.Left || notify.Left >= screen.Right ||
            notify.Top >= bar.Bottom || notify.Bottom <= bar.Top) return null;
        int shift = bar.Bottom > screen.Bottom ? bar.Bottom - screen.Bottom
            : bar.Top < screen.Top ? bar.Top - screen.Top : 0;
        return Math.Abs(shift) <= bar.Height ? shift : null;
    }

    internal static bool Covers(RECT frame, RECT screen) =>
        frame.Left <= screen.Left && frame.Top <= screen.Top &&
        frame.Right >= screen.Right && frame.Bottom >= screen.Bottom;

    // WS_CAPTION (WS_BORDER | WS_DLGFRAME).
    internal const long WindowCaption = 0x00C00000;

    // #826: with an auto-hide taskbar the work area is the whole monitor, so a
    // maximized window's frame covers the monitor just like a full-screen one,
    // and Windows still reveals the bar over it. Only that case is exempt: the
    // work area is the whole monitor (no taskbar space reserved), and the window
    // is maximized and keeps its caption. Ordinary windows keep WS_CAPTION when
    // maximized, custom-drawn title bars included; full-screen modes and
    // borderless games drop it, so a zoomed borderless window that covers the
    // monitor still hides the widget. With taskbar space reserved, a maximized
    // window stops at the work area and never covers the monitor; one that does
    // anyway is full screen, zoomed or not.
    internal static bool FullScreen(RECT frame, RECT screen, RECT work, bool zoomed, long style) =>
        Covers(frame, screen) &&
        !(zoomed && (style & WindowCaption) == WindowCaption && Covers(work, screen));

    // A retracted bar leaves only its activation strip on the screen (2 px at
    // 100 %); anything thinner than an eighth of the bar counts as parked.
    internal static WidgetBarState Position(int shift, int height) =>
        shift == 0 ? WidgetBarState.Revealed
        : height - Math.Abs(shift) <= Math.Max(2, height / 8) ? WidgetBarState.Retracted
        : WidgetBarState.Sliding;

    // #826: an already shown child widget stays attached through a retract and
    // slide: it moves with Explorer's window. The first appearance, and the
    // top-level fallback window, which does not move with the bar, wait for a
    // revealed bar. While the bar is parked off screen the child rests: no
    // frames, charging pulse, hover tracking or animation timers, so a hidden
    // bar costs no more than the old hidden widget did, and the first tick of
    // a slide resumes drawing on the same child.
    internal static WidgetPlan Plan(WidgetBarState state, bool child, bool shown, bool sameBar) =>
        state == WidgetBarState.Revealed ? WidgetPlan.Draw
        : !(child && shown && sameBar) ? WidgetPlan.Hide
        : state == WidgetBarState.Retracted ? WidgetPlan.Rest
        : WidgetPlan.Draw;

    internal bool IsTrayTip(RECT bounds)
    {
        int margin = (int)(32 * Dpi / 96);
        return bounds.Width > 0 && bounds.Width <= 720 * Dpi / 96 &&
            bounds.Height > 0 && bounds.Height <= 160 * Dpi / 96 &&
            bounds.Right >= Right && bounds.Left <= Right + 1024 * Dpi / 96 &&
            (Math.Abs(bounds.Bottom - Top) <= margin || Math.Abs(bounds.Top - Top - Height) <= margin);
    }

    internal bool HasTrayTip()
    {
        GetWindowThreadProcessId(Shell, out uint explorer);
        return explorer != 0 && (HasTrayTip("Xaml_WindowedPopupClass", explorer) ||
            HasTrayTip("tooltips_class32", explorer));
    }

    // The widget is a non-activating child of Shell_TrayWnd. Explorer's
    // outside-click handling treats it as part of the notification area.
    internal nint ActiveOverflow()
    {
        nint overflow = GetForegroundWindow();
        if (overflow == 0 || overflow != FindWindowW("TopLevelWindowForOverflowXamlIsland", null) ||
            !IsWindowVisible(overflow) || ReadDwmInt(overflow, 14) != 0) return 0;
        GetWindowThreadProcessId(Shell, out uint explorer);
        GetWindowThreadProcessId(overflow, out uint owner);
        return explorer != 0 && owner == explorer ? overflow : 0;
    }

    internal static nint InputPicker()
    {
        nint shell = FindWindowW("Shell_TrayWnd", null);
        if (shell == 0 || GetWindowThreadProcessId(shell, out uint explorer) == 0) return 0;
        nint picker = 0;
        while ((picker = FindWindowExW(0, picker, "Shell_InputSwitchTopLevelWindow", null)) != 0)
        {
            GetWindowThreadProcessId(picker, out uint pid);
            if (pid == explorer && IsWindowVisible(picker) && ReadDwmInt(picker, 14) == 0) return picker;
        }
        return 0;
    }

    internal bool IsOverflowAnchor(RECT button, RECT flyout) =>
        Math.Abs(button.Left - Right) <= 2 && button.Width > 0 && button.Width <= Height &&
        button.Top >= Top && button.Bottom <= Top + Height && button.Height > 0 &&
        flyout.Width > 0 && flyout.Height > 0 && flyout.Bottom <= Top + Height &&
        flyout.Bottom >= Top - Height && button.Contains(flyout.Left + flyout.Width / 2, button.Top);

    private bool HasTrayTip(string className, uint explorer)
    {
        nint tip = 0;
        while ((tip = FindWindowExW(0, tip, className, null)) != 0)
        {
            if (!IsWindowVisible(tip)) continue;
            GetWindowThreadProcessId(tip, out uint pid);
            if (pid == explorer && IsTrayTip(Bounds(tip)) && ReadDwmInt(tip, 14) == 0) return true;
        }
        return false;
    }

    private static unsafe bool Desktop(nint window)
    {
        char* buffer = stackalloc char[64];
        int length = GetClassNameW(window, buffer, 64);
        return new ReadOnlySpan<char>(buffer, length) is "Progman" or "WorkerW";
    }

    private static unsafe string ClassOf(nint window)
    {
        char* buffer = stackalloc char[128];
        int length = GetClassNameW(window, buffer, 128);
        return new string(buffer, 0, Math.Max(0, length));
    }

    // The Windows 11 taskbar draws everything in this XAML surface. Without
    // it, Explorer runs the classic (Windows 10 style) taskbar, as StartAllBack
    // and ExplorerPatcher restore it.
    internal const string ContentBridge = "Windows.UI.Composition.DesktopWindowContentBridge";
    // #962: the classic taskbar's task band, which holds the task buttons and
    // spans from the Start button up to the notification area.
    internal const string TaskBand = "ReBarWindow32";

    // Explorer can place its XAML surface over existing child windows on
    // activation. Leave other independent taskbar widgets above our slot.
    internal void StackChild(nint window)
    {
        nint content = FindWindowExW(Shell, 0, ContentBridge, null);
        // #962: on a classic taskbar the task band sits where the widget
        // draws, and while it is above the widget it hides the rings. The
        // band is only looked up and read, never moved or reordered.
        nint band = content == 0 ? FindWindowExW(Shell, 0, TaskBand, null) : 0;
        // While Quick Settings is open, GetWindow(GW_HWNDPREV) can return
        // NULL for every sibling. Walking from the taskbar's first child
        // still gives the actual order without fighting other widgets.
        StackAmongChildren(Shell, window, content, band,
            band != 0 && IsWindowVisible(band) ? Bounds(band) : null, band != 0 ? Bounds(window) : default,
            static (shell, after) => FindWindowExW(shell, after, null, null), PlaceChild);
    }

    // #962: the sibling the widget child stays directly above. On the Windows
    // 11 taskbar that is Explorer's XAML surface, exactly as before. On a
    // classic taskbar (no XAML surface) it is the task band, but only while
    // the band is visible and overlaps the widget, so a band that ends left of
    // the widget never changes our place. Anything else Explorer or other
    // programs put above that sibling keeps its place above us.
    internal static void StackAmongChildren(nint shell, nint window, nint content, nint band, RECT? bandBounds,
        RECT widget, Func<nint, nint, nint> next, Action<nint, nint> place)
    {
        nint anchor = content != 0 ? content
            : band != 0 && bandBounds is { } covered && Overlaps(covered, widget) ? band : 0;
        if (anchor == 0) return;
        EnsureAboveContent(shell, window, anchor, next, place);
    }

    internal static bool Overlaps(RECT a, RECT b) =>
        a.Width > 0 && a.Height > 0 && b.Width > 0 && b.Height > 0 &&
        a.Left < b.Right && b.Left < a.Right && a.Top < b.Bottom && b.Top < a.Bottom;

    // #962 Diagnostics: the visible siblings above the widget child that
    // overlap it, top first, or null when the widget was not among the
    // children (the walk is incomplete). Read only; nothing is reordered.
    internal static List<TaskbarSibling>? SiblingsAbove(nint shell, nint window, RECT widget,
        Func<nint, nint, nint> next, Func<nint, TaskbarSibling?> describe)
    {
        var above = new List<TaskbarSibling>();
        nint previous = 0;
        for (int i = 0; i < 64; i++)
        {
            nint child = next(shell, previous);
            if (child == 0 || child == previous) return null;
            if (child == window) return above;
            if (describe(child) is { } sibling && Overlaps(sibling.Bounds, widget)) above.Add(sibling);
            previous = child;
        }
        return null;
    }

    // #962 Diagnostics: whether Explorer runs the Windows 11 taskbar (false),
    // a classic one (true) or none (null), and for a child widget the visible
    // siblings above it that overlap it. Runs on the widget thread.
    internal static (bool? Classic, IReadOnlyList<TaskbarSibling>? Above) Inspect(nint child)
    {
        nint shell = FindWindowW("Shell_TrayWnd", null);
        if (shell == 0) return (null, null);
        bool classic = FindWindowExW(shell, 0, ContentBridge, null) == 0;
        if (child == 0) return (classic, null);
        return (classic, SiblingsAbove(shell, child, Bounds(child),
            static (parent, after) => FindWindowExW(parent, after, null, null),
            static window => IsWindowVisible(window) ? new TaskbarSibling(ClassOf(window), Bounds(window)) : null));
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
    [DllImport("user32")] private static extern bool IsZoomed(nint hwnd);
    [DllImport("user32", ExactSpelling = true)] private static extern unsafe int GetClassNameW(nint hwnd, char* buffer, int length);
}
