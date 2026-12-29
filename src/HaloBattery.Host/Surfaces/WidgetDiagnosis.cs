using System.Globalization;
using static HaloBattery.Host.Surfaces.NativeSurfaceInterop;

namespace HaloBattery.Host.Surfaces;

// #962: which check of WidgetTaskbar.Locate decided, in its order.
internal enum WidgetLocateOutcome { NoTaskbar, TaskbarHidden, TaskbarCloaked, NoTray, TrayHidden, NoMonitor, Geometry, FullScreen, Ok }

// The rectangles are those Locate had read when it decided (default before).
internal readonly record struct WidgetLocateReport(WidgetLocateOutcome Outcome, RECT Bar = default, RECT Notify = default, RECT Screen = default);

internal readonly record struct TaskbarSibling(string Class, RECT Bounds);

internal enum WidgetWindowKind { None, Child, TopLevel }

/// <summary>#962: the Diagnostics "Taskbar widget" section. The widget thread
/// fills it from what it has just computed; formatting reads nothing.</summary>
internal sealed record WidgetDiagnosis(
    WidgetLocateReport Locate,
    WidgetPlan Plan,
    bool Narrow,
    WidgetWindowKind Window,
    bool Shown,
    RECT Bounds,
    bool? Classic,
    IReadOnlyList<TaskbarSibling>? Above,
    bool Measured,
    int? ButtonsRight)
{
    internal string[] Lines()
    {
        var lines = new List<string>
        {
            "status: " + Status(),
            "taskbar: " + Classic switch
            {
                null => "no Shell_TrayWnd",
                false => "Windows 11 taskbar (XAML content bridge present)",
                true => "classic taskbar (no XAML content bridge: StartAllBack, ExplorerPatcher or similar)",
            },
        };
        if (Locate.Outcome >= WidgetLocateOutcome.NoMonitor)
            lines.Add($"bar {Rect(Locate.Bar)}, notification area {Rect(Locate.Notify)}" +
                (Locate.Outcome == WidgetLocateOutcome.NoMonitor ? "" : $", screen {Rect(Locate.Screen)}"));
        lines.Add("window: " + Window switch
        {
            WidgetWindowKind.Child => $"child of Shell_TrayWnd, {(Shown ? "shown" : "hidden")}, rect {Rect(Bounds)}",
            WidgetWindowKind.TopLevel => $"top-level fallback (child window refused), {(Shown ? "shown" : "hidden")}, rect {Rect(Bounds)}",
            _ => "not created",
        });
        if (Window == WidgetWindowKind.Child)
            lines.Add("above the widget and overlapping it: " + (Above is null ? "unknown (widget not found among the taskbar's windows)"
                : Above.Count == 0 ? "none"
                : string.Join(", ", Above.Select(sibling => $"{sibling.Class} {Rect(sibling.Bounds)}"))));
        lines.Add("task buttons: " + (!Measured ? "not measured yet"
            : ButtonsRight is int right ? $"last one ends at x={right.ToString(CultureInfo.InvariantCulture)}"
            : "none found (no Windows 11 task buttons), backdrop drawn behind the whole widget"));
        return [.. lines];
    }

    private string Status() => Locate.Outcome switch
    {
        WidgetLocateOutcome.NoTaskbar => "hidden: no Shell_TrayWnd (Explorer's taskbar window not found)",
        WidgetLocateOutcome.TaskbarHidden => "hidden: Shell_TrayWnd is not visible",
        WidgetLocateOutcome.TaskbarCloaked => "hidden: Shell_TrayWnd is cloaked",
        WidgetLocateOutcome.NoTray => "hidden: Shell_TrayWnd has no TrayNotifyWnd",
        WidgetLocateOutcome.TrayHidden => "hidden: TrayNotifyWnd is not visible",
        WidgetLocateOutcome.NoMonitor => "hidden: no primary monitor information",
        WidgetLocateOutcome.Geometry => "hidden: taskbar geometry rejected",
        WidgetLocateOutcome.FullScreen => "hidden: a full-screen app is in front",
        _ => Plan switch
        {
            WidgetPlan.Hide => "hidden: waiting for the auto-hide taskbar to be revealed",
            WidgetPlan.Rest => "resting: the auto-hide taskbar is parked off screen",
            _ => Narrow ? "hidden: no room left of the notification area"
                : Shown ? "shown" : "not shown yet",
        },
    };

    private static string Rect(RECT r) => string.Create(CultureInfo.InvariantCulture, $"({r.Left},{r.Top},{r.Right},{r.Bottom})");
}
