using HaloBattery.Core.Presentation;
using HaloBattery.Host.Surfaces;
using RECT = HaloBattery.Host.Surfaces.NativeSurfaceInterop.RECT;

namespace HaloBattery.Tests;

public sealed class NativeTaskbarGeometryTests
{
    private static readonly RECT Monitor = new(0, 0, 1920, 1080);

    private static void AssertRect(RECT expected, RECT actual) =>
        Assert.Equal((expected.Left, expected.Top, expected.Right, expected.Bottom), (actual.Left, actual.Top, actual.Right, actual.Bottom));

    [Fact]
    public void DockedTaskbarKeepsTheShellWorkArea()
    {
        var work = new RECT(0, 0, 1920, 1032);
        AssertRect(work, NativeTaskbarGeometry.ExcludeAutoHideBars(Monitor, work, (_, _) => null));
        AssertRect(work, NativeTaskbarGeometry.ExcludeEdge(Monitor, work, TrayTaskbarEdge.Bottom, new RECT(0, 1032, 1920, 1080)));
    }

    [Theory]
    [InlineData(0, 1032, 1920, 1080)] // shown
    [InlineData(0, 1078, 1920, 1126)] // slid off-screen
    public void AutoHideBottomTaskbarIsRemovedFromTheFullMonitorWorkArea(int left, int top, int right, int bottom)
    {
        AssertRect(new RECT(0, 0, 1920, 1032), NativeTaskbarGeometry.ExcludeEdge(Monitor, Monitor, TrayTaskbarEdge.Bottom, new RECT(left, top, right, bottom)));
    }

    [Theory]
    [InlineData(0, 1078, 1920, 1080)] // 2 px activation strip
    [InlineData(0, 1069, 1920, 1080)] // 11 px, below minimum visible thickness
    public void RetractedThinStripLeavesWorkAreaUnchanged(int left, int top, int right, int bottom)
    {
        AssertRect(Monitor, NativeTaskbarGeometry.ExcludeEdge(Monitor, Monitor, TrayTaskbarEdge.Bottom, new RECT(left, top, right, bottom)));
    }

    [Fact]
    public void MinimumVisibleThicknessIsExcluded()
    {
        AssertRect(new RECT(0, 0, 1920, 1068), NativeTaskbarGeometry.ExcludeEdge(Monitor, Monitor, TrayTaskbarEdge.Bottom, new RECT(0, 1068, 1920, 1080)));
    }

    [Theory]
    [InlineData(TrayTaskbarEdge.Top, 0, -46, 1920, 2, 0, 48, 1920, 1080)]
    [InlineData(TrayTaskbarEdge.Left, -46, 0, 2, 1080, 48, 0, 1920, 1080)]
    [InlineData(TrayTaskbarEdge.Right, 1918, 0, 1966, 1080, 0, 0, 1872, 1080)]
    public void AutoHideTaskbarOnOtherEdges(TrayTaskbarEdge edge, int left, int top, int right, int bottom, int wl, int wt, int wr, int wb)
    {
        AssertRect(new RECT(wl, wt, wr, wb), NativeTaskbarGeometry.ExcludeEdge(Monitor, Monitor, edge, new RECT(left, top, right, bottom)));
    }

    [Fact]
    public void StackedMonitorsOnlyExcludeTheirOwnAutoHideBar()
    {
        var topMonitor = new RECT(0, 0, 1920, 1080);
        var bottomMonitor = new RECT(0, 1080, 1920, 2160);
        var slidIntoBottom = new RECT(0, 1078, 1920, 1126);

        RECT? Lookup(RECT mon, TrayTaskbarEdge edge) =>
            mon.Top == topMonitor.Top && mon.Bottom == topMonitor.Bottom && edge == TrayTaskbarEdge.Bottom ? slidIntoBottom : null;

        AssertRect(new RECT(0, 0, 1920, 1032), NativeTaskbarGeometry.ExcludeAutoHideBars(topMonitor, topMonitor, Lookup));
        AssertRect(bottomMonitor, NativeTaskbarGeometry.ExcludeAutoHideBars(bottomMonitor, bottomMonitor, Lookup));
    }

    [Fact]
    public void SecondaryMonitorWithNegativeCoordinates()
    {
        var monitor = new RECT(-1920, -200, 0, 880);
        AssertRect(new RECT(-1920, -200, 0, 832), NativeTaskbarGeometry.ExcludeEdge(monitor, monitor, TrayTaskbarEdge.Bottom, new RECT(-1920, 832, 0, 880)));
    }

    [Fact]
    public void MissingOrInvalidTaskbarKeepsTheShellWorkArea()
    {
        AssertRect(Monitor, NativeTaskbarGeometry.ExcludeEdge(Monitor, Monitor, TrayTaskbarEdge.Bottom, null));
        AssertRect(Monitor, NativeTaskbarGeometry.ExcludeEdge(Monitor, Monitor, TrayTaskbarEdge.Bottom, new RECT(0, 1080, 1920, 1080)));
        AssertRect(Monitor, NativeTaskbarGeometry.ExcludeEdge(Monitor, Monitor, TrayTaskbarEdge.Bottom, new RECT(10, 10, 0, 0)));
    }

    [Fact]
    public void OversizeTaskbarRemovesAtMostHalfTheMonitor()
    {
        AssertRect(new RECT(0, 0, 1920, 540), NativeTaskbarGeometry.ExcludeEdge(Monitor, Monitor, TrayTaskbarEdge.Bottom, new RECT(0, 0, 1920, 1080)));
    }

    [Theory]
    [InlineData(TrayTaskbarEdge.Left, 0u)]
    [InlineData(TrayTaskbarEdge.Top, 1u)]
    [InlineData(TrayTaskbarEdge.Right, 2u)]
    [InlineData(TrayTaskbarEdge.Bottom, 3u)]
    public void AppBarEdgeMatchesWin32Constants(TrayTaskbarEdge edge, uint expected)
    {
        Assert.Equal(expected, NativeTaskbarGeometry.AppBarEdge(edge));
    }

    [Fact]
    public void AutoHideCardAndMenuOpenAboveTheTaskbar()
    {
        var work = NativeTaskbarGeometry.ExcludeAutoHideBars(Monitor, Monitor, (_, edge) =>
            edge == TrayTaskbarEdge.Bottom ? new RECT(0, 1032, 1920, 1080) : null);
        var card = NativeDayLayout.Place(1850, 1056, 360, 300, work.Left, work.Top, work.Right, work.Bottom, 0, work.Bottom, 1920, 1080, 1);
        Assert.Equal(1032 - 12 - 300, card.Y);
        var menu = TrayPopupPlacement.AtEdge(1850, 1056, 200, 300, new(work.Left, work.Top, work.Width, work.Height), TrayTaskbarEdge.Bottom, 96);
        Assert.Equal(1032 - 12 - 300, menu.Y);
    }
}
