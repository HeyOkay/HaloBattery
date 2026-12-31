using System.Text.Json.Nodes;
using HaloBattery.Core.Diagnostics;
using HaloBattery.Host.Surfaces;
using static HaloBattery.Host.Surfaces.NativeSurfaceInterop;

namespace HaloBattery.Tests;

// #962: with StartAllBack's classic (Windows 10 style) taskbar the widget's
// rings never appeared. There is no XAML content bridge there; Explorer's task
// band ReBarWindow32 spans up to the notification area and can sit above the
// widget child. Fake sibling lists, no desktop needed.
public sealed class WidgetClassicTaskbarTests
{
    // 1 = One Ring, 2 = Start, 3 = XAML content bridge, 4 = TrayNotifyWnd,
    // 5 = ReBarWindow32, 7 = another program's taskbar widget.
    private static Func<nint, nint, nint> Children(params nint[] order) => (shell, after) =>
    {
        Assert.Equal((nint)99, shell);
        int index = after == 0 ? 0 : Array.IndexOf(order, after) + 1;
        return index < order.Length ? order[index] : 0;
    };

    // Classic bar at 150 %: the band reaches the notification area at x=1503.
    private static readonly RECT Band = new(330, 1032, 1503, 1080);
    private static readonly RECT Widget = new(1407, 1032, 1502, 1080);

    [Fact]
    public void ClassicTaskbarMovesTheWidgetDirectlyAboveTheTaskBandOnceAndVerifies()
    {
        var children = Children(2, 5, 4, 1);
        List<nint> placements = [];
        WidgetTaskbar.StackAmongChildren(99, 1, 0, 5, Band, Widget, (shell, after) => children(shell, after),
            (window, after) => { placements.Add(after); children = Children(2, window, 5, 4); });
        // Inserted below Start (the sibling right above the band), not at the top.
        Assert.Equal([(nint)2], placements);
    }

    [Fact]
    public void ClassicTaskbarBandFirstRaisesTheWidgetOnlyOnce()
    {
        var children = Children(5, 4, 1);
        List<nint> placements = [];
        WidgetTaskbar.StackAmongChildren(99, 1, 0, 5, Band, Widget, (shell, after) => children(shell, after),
            (window, after) => { placements.Add(after); children = Children(window, 5, 4); });
        Assert.Equal([(nint)0], placements);
    }

    [Fact]
    public void ClassicTaskbarWidgetAlreadyAboveTheBandIsNotMoved()
    {
        foreach (var order in new[] { Children(1, 5, 4), Children(2, 1, 5), Children(7, 1, 2, 5, 4) })
            WidgetTaskbar.StackAmongChildren(99, 1, 0, 5, Band, Widget, order,
                (_, _) => Assert.Fail("Already above the task band"));
    }

    [Fact]
    public void AnotherProgramsWidgetAboveTheBandKeepsItsPlaceAboveOurs()
    {
        // Above the band and above us: we go between it and the band.
        var children = Children(7, 5, 1);
        List<nint> placements = [];
        WidgetTaskbar.StackAmongChildren(99, 1, 0, 5, Band, Widget, (shell, after) => children(shell, after),
            (window, after) => { placements.Add(after); children = Children(7, window, 5); });
        Assert.Equal([(nint)7], placements);
        // Above us while we are already above the band: nothing moves.
        WidgetTaskbar.StackAmongChildren(99, 1, 0, 5, Band, Widget, Children(7, 1, 5),
            (_, _) => Assert.Fail("Do not raise One Ring above other widgets"));
    }

    [Fact]
    public void ClassicTaskbarPlacementThatDoesNotTakeFallsBackToTopWithinTheTaskbar()
    {
        List<nint> placements = [];
        WidgetTaskbar.StackAmongChildren(99, 1, 0, 5, Band, Widget, Children(2, 5, 1),
            (_, after) => placements.Add(after));
        Assert.Equal([(nint)2, 0], placements);
    }

    [Fact]
    public void ABandThatDoesNotReachTheWidgetOrIsHiddenNeverMovesIt()
    {
        // Left-aligned task buttons ending at x=764, and a band ending exactly
        // where the widget starts (touching is no overlap).
        foreach (var band in new RECT?[] { new RECT(330, 1032, 764, 1080), new RECT(330, 1032, 1407, 1080), new RECT(330, 1032, 330, 1080), null })
            WidgetTaskbar.StackAmongChildren(99, 1, 0, 5, band, Widget, Children(5, 1),
                (_, _) => Assert.Fail("The band does not cover the widget"));
        // No band at all.
        WidgetTaskbar.StackAmongChildren(99, 1, 0, 0, Band, Widget, Children(5, 1),
            (_, _) => Assert.Fail("No task band"));
        // A one-pixel overlap counts.
        List<nint> placements = [];
        WidgetTaskbar.StackAmongChildren(99, 1, 0, 5, new RECT(330, 1032, 1408, 1080), Widget, Children(5, 1),
            (_, after) => placements.Add(after));
        Assert.Equal([(nint)0], placements);
    }

    [Fact]
    public void Windows11TaskbarStillStaysAboveTheContentBridgeOnly()
    {
        // With the XAML bridge present the band plays no part, even if it overlaps.
        List<nint> placements = [];
        WidgetTaskbar.StackAmongChildren(99, 1, 3, 5, Band, Widget, Children(3, 5, 1), (_, after) => placements.Add(after));
        Assert.Equal([(nint)0], placements);
        placements.Clear();
        var children = Children(5, 3, 1);
        WidgetTaskbar.StackAmongChildren(99, 1, 3, 5, Band, Widget, (shell, after) => children(shell, after),
            (window, after) => { placements.Add(after); children = Children(5, window, 3); });
        Assert.Equal([(nint)5], placements);
        WidgetTaskbar.StackAmongChildren(99, 1, 3, 0, null, default, Children(1, 3),
            (_, _) => Assert.Fail("Already above Explorer"));
    }

    [Fact]
    public void TheWidgetLooksUpTheTaskBandOnlyWithoutTheContentBridge()
    {
        Assert.Equal("ReBarWindow32", WidgetTaskbar.TaskBand);
        Assert.Equal("Windows.UI.Composition.DesktopWindowContentBridge", WidgetTaskbar.ContentBridge);
        // StackChild needs Explorer's taskbar; guard its wiring to the tested helper.
        string source = File.ReadAllText(Path.Combine(ProviderContractTests.FindRepository(), "src", "HaloBattery.Host", "Surfaces", "WidgetTaskbar.cs"))
            .Replace("\r\n", "\n");
        int at = source.IndexOf("internal void StackChild(nint window)", StringComparison.Ordinal);
        Assert.True(at >= 0);
        string body = source[at..source.IndexOf("internal static void StackAmongChildren", at, StringComparison.Ordinal)];
        Assert.Contains("nint band = content == 0 ? FindWindowExW(Shell, 0, TaskBand, null) : 0;", body);
        Assert.Contains("StackAmongChildren(Shell, window, content, band,", body);
        Assert.Contains("band != 0 && IsWindowVisible(band) ? Bounds(band) : null, band != 0 ? Bounds(window) : default,", body);
        Assert.DoesNotContain("SetWindowPos", body);
    }

    [Fact]
    public void DiagnosticsListOnlyVisibleOverlappingSiblingsAboveTheWidget()
    {
        var described = new Dictionary<nint, TaskbarSibling?>
        {
            [2] = new TaskbarSibling("Start", new RECT(0, 1032, 72, 1080)),
            [5] = new TaskbarSibling("ReBarWindow32", Band),
            [6] = null, // hidden
            [7] = new TaskbarSibling("TrafficMonitor", new RECT(1450, 1032, 1500, 1080)),
            [4] = new TaskbarSibling("TrayNotifyWnd", new RECT(1503, 1032, 1920, 1080)),
        };
        var above = WidgetTaskbar.SiblingsAbove(99, 1, Widget, Children(2, 5, 6, 7, 1, 4), h => described[h]);
        Assert.Equal([new TaskbarSibling("ReBarWindow32", Band), new TaskbarSibling("TrafficMonitor", new RECT(1450, 1032, 1500, 1080))], above);
        Assert.Empty(WidgetTaskbar.SiblingsAbove(99, 1, Widget, Children(1, 5, 4), h => described[h])!);
        Assert.Null(WidgetTaskbar.SiblingsAbove(99, 1, Widget, Children(2, 5), h => described[h]));
    }

    private static readonly RECT Bar = new(0, 1032, 1920, 1080);
    private static readonly RECT Notify = new(1503, 1032, 1920, 1080);
    private static readonly RECT Screen = new(0, 0, 1920, 1080);

    private static WidgetDiagnosis Diagnosis(WidgetLocateOutcome outcome, WidgetPlan plan = WidgetPlan.Draw, bool narrow = false,
        bool shown = false) =>
        new(new(outcome, Bar, Notify, Screen), plan, narrow, WidgetWindowKind.Child, shown, Widget, true,
            [new("ReBarWindow32", Band)], true, null);

    [Theory]
    [InlineData((int)WidgetLocateOutcome.NoTaskbar, "status: hidden: no Shell_TrayWnd (Explorer's taskbar window not found)")]
    [InlineData((int)WidgetLocateOutcome.TaskbarHidden, "status: hidden: Shell_TrayWnd is not visible")]
    [InlineData((int)WidgetLocateOutcome.TaskbarCloaked, "status: hidden: Shell_TrayWnd is cloaked")]
    [InlineData((int)WidgetLocateOutcome.NoTray, "status: hidden: Shell_TrayWnd has no TrayNotifyWnd")]
    [InlineData((int)WidgetLocateOutcome.TrayHidden, "status: hidden: TrayNotifyWnd is not visible")]
    [InlineData((int)WidgetLocateOutcome.NoMonitor, "status: hidden: no primary monitor information")]
    [InlineData((int)WidgetLocateOutcome.Geometry, "status: hidden: taskbar geometry rejected")]
    [InlineData((int)WidgetLocateOutcome.FullScreen, "status: hidden: a full-screen app is in front")]
    public void DiagnosticsNameWhichLocateCheckHidTheWidget(int value, string status)
    {
        var outcome = (WidgetLocateOutcome)value;
        string[] lines = Diagnosis(outcome).Lines();
        Assert.Equal(status, lines[0]);
        // Rectangles only once Locate had read them.
        bool rects = outcome is WidgetLocateOutcome.NoMonitor or WidgetLocateOutcome.Geometry or WidgetLocateOutcome.FullScreen;
        Assert.Equal(rects, lines.Contains(outcome == WidgetLocateOutcome.NoMonitor
            ? "bar (0,1032,1920,1080), notification area (1503,1032,1920,1080)"
            : "bar (0,1032,1920,1080), notification area (1503,1032,1920,1080), screen (0,0,1920,1080)"));
    }

    [Theory]
    [InlineData((int)WidgetPlan.Draw, false, true, "status: shown")]
    [InlineData((int)WidgetPlan.Draw, false, false, "status: not shown yet")]
    [InlineData((int)WidgetPlan.Draw, true, false, "status: hidden: no room left of the notification area")]
    [InlineData((int)WidgetPlan.Hide, false, false, "status: hidden: waiting for the auto-hide taskbar to be revealed")]
    [InlineData((int)WidgetPlan.Rest, false, true, "status: resting: the auto-hide taskbar is parked off screen")]
    public void DiagnosticsNameWhatFollowedASuccessfulLocate(int plan, bool narrow, bool shown, string status) =>
        Assert.Equal(status, Diagnosis(WidgetLocateOutcome.Ok, (WidgetPlan)plan, narrow, shown).Lines()[0]);

    [Fact]
    public void DiagnosticsSectionForAClassicTaskbarNamesTheBandAboveTheWidget()
    {
        Assert.Equal([
            "status: shown",
            "taskbar: classic taskbar (no XAML content bridge: StartAllBack, ExplorerPatcher or similar)",
            "bar (0,1032,1920,1080), notification area (1503,1032,1920,1080), screen (0,0,1920,1080)",
            "window: child of Shell_TrayWnd, shown, rect (1407,1032,1502,1080)",
            "above the widget and overlapping it: ReBarWindow32 (330,1032,1503,1080)",
            "task buttons: none found (no Windows 11 task buttons), backdrop drawn behind the whole widget",
        ], Diagnosis(WidgetLocateOutcome.Ok, shown: true).Lines());
    }

    [Fact]
    public void DiagnosticsSectionForTheWindows11TaskbarAndOtherWindowStates()
    {
        var win11 = new WidgetDiagnosis(new(WidgetLocateOutcome.Ok, Bar, new RECT(1087, 1032, 1920, 1080), Screen), WidgetPlan.Draw,
            false, WidgetWindowKind.Child, true, new RECT(990, 1032, 1086, 1080), false, [], true, 764);
        Assert.Equal([
            "status: shown",
            "taskbar: Windows 11 taskbar (XAML content bridge present)",
            "bar (0,1032,1920,1080), notification area (1087,1032,1920,1080), screen (0,0,1920,1080)",
            "window: child of Shell_TrayWnd, shown, rect (990,1032,1086,1080)",
            "above the widget and overlapping it: none",
            "task buttons: last one ends at x=764",
        ], win11.Lines());
        var fallback = win11 with { Window = WidgetWindowKind.TopLevel, Shown = false, Above = null, Measured = false };
        Assert.Equal([
            "status: not shown yet",
            "taskbar: Windows 11 taskbar (XAML content bridge present)",
            "bar (0,1032,1920,1080), notification area (1087,1032,1920,1080), screen (0,0,1920,1080)",
            "window: top-level fallback (child window refused), hidden, rect (990,1032,1086,1080)",
            "task buttons: not measured yet",
        ], fallback.Lines());
        var gone = new WidgetDiagnosis(new(WidgetLocateOutcome.NoTaskbar), WidgetPlan.Hide, false, WidgetWindowKind.None, false,
            default, null, null, false, null);
        Assert.Equal([
            "status: hidden: no Shell_TrayWnd (Explorer's taskbar window not found)",
            "taskbar: no Shell_TrayWnd",
            "window: not created",
            "task buttons: not measured yet",
        ], gone.Lines());
        Assert.Contains("above the widget and overlapping it: unknown (widget not found among the taskbar's windows)",
            (win11 with { Above = null }).Lines());
        Assert.Contains("above the widget and overlapping it: ReBarWindow32 (330,1032,1503,1080), TrafficMonitor (1450,1032,1500,1080)",
            (win11 with { Above = [new("ReBarWindow32", Band), new("TrafficMonitor", new RECT(1450, 1032, 1500, 1080))] }).Lines());
    }

    // #962 review (HeyOkay): a blocked or stopped widget thread must not leave
    // its last "status: shown" looking current. Literal clock values in ms on
    // the widget's monotonic clock; the section is formatted at report time.
    private static readonly string[] Section = ["status: shown", "taskbar: classic taskbar", "window: child of Shell_TrayWnd"];
    private const string Parked = "status: resting: the auto-hide taskbar is parked off screen";

    [Fact]
    public void FreshWidgetSectionShowsASmallCaptureAgeAndNoStaleMarker()
    {
        var cache = new WidgetReportCache<int>();
        Assert.Empty(cache.Lines(1_000)); // nothing published yet: the report prints its placeholder
        Assert.True(cache.Due(1, false, 10_000));
        cache.Publish(1, Section, false, 10_000);
        Assert.Equal([
            "status: shown",
            "captured 1 s ago, widget thread last checked 1 s ago",
            "taskbar: classic taskbar",
            "window: child of Shell_TrayWnd",
        ], cache.Lines(11_500));
        // Just under the 30 s threshold: still no marker.
        Assert.Equal("captured 29 s ago, widget thread last checked 29 s ago", cache.Lines(39_999)[1]);
    }

    [Fact]
    public void ActiveSectionNotCheckedForThirtySecondsIsMarkedAsPossiblyBlocked()
    {
        var cache = new WidgetReportCache<int>();
        Assert.True(cache.Due(1, false, 10_000));
        cache.Publish(1, Section, false, 10_000);
        // The widget thread stopped after this: "status: shown" stays, but marked.
        Assert.Equal("captured 30 s ago (not checked for 30 s: the widget thread may be blocked)", cache.Lines(40_000)[1]);
        Assert.Equal([
            "status: shown",
            "captured 45 s ago (not checked for 45 s: the widget thread may be blocked)",
            "taskbar: classic taskbar",
            "window: child of Shell_TrayWnd",
        ], cache.Lines(55_000));
    }

    [Fact]
    public void UnchangedOutcomeStillRecordsTheCheckBetweenRebuilds()
    {
        var cache = new WidgetReportCache<int>();
        Assert.True(cache.Due(1, false, 10_000));
        cache.Publish(1, Section, false, 10_000);
        // Same outcome within 2 s: not rebuilt, but the check is recorded.
        Assert.False(cache.Due(1, false, 11_900));
        Assert.Equal("captured 1 s ago, widget thread last checked 0 s ago", cache.Lines(11_900)[1]);
        // Same outcome 2 s after the capture: rebuilt; another outcome: rebuilt at once.
        Assert.True(cache.Due(1, false, 12_000));
        cache.Publish(1, Section, false, 12_000);
        Assert.True(cache.Due(2, false, 12_200));
        cache.Publish(2, ["status: hidden: a full-screen app is in front"], false, 12_200);
        Assert.Equal(["status: hidden: a full-screen app is in front", "captured 0 s ago, widget thread last checked 0 s ago"],
            cache.Lines(12_200));
    }

    [Fact]
    public void RestingWidgetSaysSoAndIsNotStaleWhileItsThreadKeepsChecking()
    {
        var cache = new WidgetReportCache<int>();
        Assert.True(cache.Due(1, false, 10_000));
        cache.Publish(1, Section, false, 10_000);
        // The auto-hide bar parks: rebuilt once, then never while it rests.
        Assert.True(cache.Due(2, true, 12_000));
        cache.Publish(2, [Parked], true, 12_000);
        for (int now = 12_200; now <= 312_000; now += 200) Assert.False(cache.Due(2, true, now));
        Assert.Equal([Parked, "captured 300 s ago, resting since 300 s ago (not re-captured while resting), widget thread last checked 0 s ago"],
            cache.Lines(312_100));
        // A thread that stops while the widget rests is still caught.
        Assert.Equal("captured 340 s ago, resting since 340 s ago (not checked for 40 s: the widget thread may be blocked)",
            cache.Lines(352_000)[1]);
        // A rebuild during the same rest keeps when the rest began.
        Assert.True(cache.Due(3, true, 352_000));
        cache.Publish(3, [Parked], true, 352_000);
        Assert.Equal("captured 0 s ago, resting since 340 s ago (not re-captured while resting), widget thread last checked 0 s ago",
            cache.Lines(352_500)[1]);
        // Revealed again: active, no resting part.
        Assert.True(cache.Due(4, false, 360_000));
        cache.Publish(4, Section, false, 360_000);
        Assert.Equal("captured 0 s ago, widget thread last checked 0 s ago", cache.Lines(360_500)[1]);
    }

    [Fact]
    public void TheWidgetRecordsEveryCheckAndFormatsTheAgeOnTheReadersThread()
    {
        // TaskbarWidget needs a desktop; guard its wiring to the tested cache.
        string source = File.ReadAllText(Path.Combine(ProviderContractTests.FindRepository(), "src", "HaloBattery.Host", "Surfaces", "TaskbarWidget.cs"))
            .Replace("\r\n", "\n");
        Assert.Contains("        RefreshLayout();\n        Describe(Now);\n", source);
        Assert.Contains("internal IReadOnlyList<string> Report => report.Lines(Now);", source);
        int at = source.IndexOf("private void Describe(double now)", StringComparison.Ordinal);
        Assert.True(at >= 0);
        string body = source[at..source.IndexOf("private void RefreshLayout()", at, StringComparison.Ordinal)];
        Assert.Contains("bool resting = lastPlan == WidgetPlan.Rest;", body);
        Assert.Contains("if (!report.Due(key, resting, now)) return;", body);
        Assert.Contains(".Lines(), resting, now);", body);
    }

    [Fact]
    public void DiagnosticsReportPrintsTheWidgetSectionOnlyInWidgetMode()
    {
        string Report(JsonObject settings, IReadOnlyList<string> lines) => DiagnosticsReport.Generate(new DiagnosticsContext
        {
            Settings = settings, WidgetLines = lines, ThemeReport = () => ["taskbar icons: 24 physical pixels"],
        });
        string widget = Report(new JsonObject { ["display_mode"] = "widget" }, ["status: shown", "taskbar: classic taskbar"]);
        Assert.Contains("taskbar icons: 24 physical pixels\n\n=== Taskbar widget ===\nstatus: shown\ntaskbar: classic taskbar\n\n=== Protocol details ===", widget);
        Assert.Contains("\n=== Taskbar widget ===\n(no report from the widget yet)\n\n=== Protocol details ===",
            Report(new JsonObject { ["display_mode"] = "widget" }, []));
        foreach (var settings in new[] { new JsonObject(), new JsonObject { ["display_mode"] = "tray" } })
            Assert.DoesNotContain("Taskbar widget", Report(settings, ["status: shown"]));
    }
}
