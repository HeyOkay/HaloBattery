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
}
