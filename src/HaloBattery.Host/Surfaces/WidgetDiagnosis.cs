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

// #962 review: the section the widget thread last published, when it was
// captured, and since when the widget rests (null while active).
internal sealed record WidgetReportSnapshot(string[] Lines, double CapturedMs, double? RestingSinceMs);

/// <summary>#962 review: the published Diagnostics section with its capture
/// time. The widget thread calls <see cref="Due"/> on every refresh (its
/// 200 ms timer). That records the check even when nothing is rebuilt, so a
/// healthy widget whose outcome has not changed never looks stale, also while
/// it rests and the section is deliberately not rebuilt. The section is
/// rebuilt at once when the outcome changes, otherwise at most every 2 s, and
/// never while resting. <see cref="Lines"/> formats it on any thread from two
/// published fields; it never calls into the widget thread. Times are
/// milliseconds on the widget's monotonic clock.</summary>
internal sealed class WidgetReportCache<TKey> where TKey : struct, IEquatable<TKey>
{
    internal const double RebuildMs = 2000;
    // A healthy widget checks every 200 ms. 30 s is 150 missed ticks and 15
    // rebuild periods, far beyond a timer delayed by load, so a last check
    // that old means the widget thread stopped running its timer.
    internal const double StaleMs = 30_000;
    private TKey? key;
    private double nextRebuild;
    private WidgetReportSnapshot? snapshot;
    private double checkedMs;

    // Widget thread: records this check; true when the section must be rebuilt.
    internal bool Due(TKey next, bool resting, double now)
    {
        Volatile.Write(ref checkedMs, now);
        return key is not { } held || !held.Equals(next) || (now >= nextRebuild && !resting);
    }

    // Widget thread: publishes a rebuilt section captured at now.
    internal void Publish(TKey next, string[] lines, bool resting, double now)
    {
        key = next;
        nextRebuild = now + RebuildMs;
        double? since = resting ? snapshot?.RestingSinceMs ?? now : null;
        Volatile.Write(ref snapshot, new WidgetReportSnapshot(lines, now, since));
        Volatile.Write(ref checkedMs, now);
    }

    // Any thread: the section with its age, the status line first.
    internal string[] Lines(double now)
    {
        if (Volatile.Read(ref snapshot) is not { } shot) return [];
        double check = Math.Max(Volatile.Read(ref checkedMs), shot.CapturedMs);
        string age = "captured " + Seconds(now - shot.CapturedMs) + " s ago";
        if (shot.RestingSinceMs is { } since) age += ", resting since " + Seconds(now - since) + " s ago";
        age += now - check >= StaleMs
            ? " (not checked for " + Seconds(now - check) + " s: the widget thread may be blocked)"
            : (shot.RestingSinceMs is null ? "" : " (not re-captured while resting)") + ", widget thread last checked " + Seconds(now - check) + " s ago";
        if (shot.Lines.Length == 0) return [age];
        var lines = new string[shot.Lines.Length + 1];
        lines[0] = shot.Lines[0];
        lines[1] = age;
        Array.Copy(shot.Lines, 1, lines, 2, shot.Lines.Length - 1);
        return lines;
    }

    private static string Seconds(double ms) => ((long)(Math.Max(0, ms) / 1000)).ToString(CultureInfo.InvariantCulture);
}
