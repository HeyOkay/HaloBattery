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
        AssertRect(work, NativeTaskbarGeometry.ExcludeTaskbar(Monitor, work, new RECT(0, 1032, 1920, 1080)));
    }

    [Theory]
    [InlineData(0, 1032, 1920, 1080)] // shown
    [InlineData(0, 1078, 1920, 1126)] // slid off-screen
    public void AutoHideBottomTaskbarIsRemovedFromTheFullMonitorWorkArea(int left, int top, int right, int bottom)
    {
        AssertRect(new RECT(0, 0, 1920, 1032), NativeTaskbarGeometry.ExcludeTaskbar(Monitor, Monitor, new RECT(left, top, right, bottom)));
    }

    [Theory]
    [InlineData(0, -46, 1920, 2, 0, 48, 1920, 1080)]
    [InlineData(-46, 0, 2, 1080, 48, 0, 1920, 1080)]
    [InlineData(1918, 0, 1966, 1080, 0, 0, 1872, 1080)]
    public void AutoHideTaskbarOnOtherEdges(int left, int top, int right, int bottom, int wl, int wt, int wr, int wb)
    {
        AssertRect(new RECT(wl, wt, wr, wb), NativeTaskbarGeometry.ExcludeTaskbar(Monitor, Monitor, new RECT(left, top, right, bottom)));
    }

    [Fact]
    public void SecondaryMonitorWithNegativeCoordinates()
    {
        var monitor = new RECT(-1920, -200, 0, 880);
        AssertRect(new RECT(-1920, -200, 0, 832), NativeTaskbarGeometry.ExcludeTaskbar(monitor, monitor, new RECT(-1920, 832, 0, 880)));
    }

    [Fact]
    public void MissingOrInvalidTaskbarKeepsTheShellWorkArea()
    {
        AssertRect(Monitor, NativeTaskbarGeometry.ExcludeTaskbar(Monitor, Monitor, null));
        AssertRect(Monitor, NativeTaskbarGeometry.ExcludeTaskbar(Monitor, Monitor, new RECT(0, 1080, 1920, 1080)));
        AssertRect(Monitor, NativeTaskbarGeometry.ExcludeTaskbar(Monitor, Monitor, new RECT(10, 10, 0, 0)));
    }

    [Fact]
    public void OversizeTaskbarRemovesAtMostHalfTheMonitor()
    {
        AssertRect(new RECT(0, 0, 1920, 540), NativeTaskbarGeometry.ExcludeTaskbar(Monitor, Monitor, new RECT(0, 0, 1920, 1080)));
    }

    [Fact]
    public void AutoHideCardAndMenuOpenAboveTheTaskbar()
    {
        var work = NativeTaskbarGeometry.ExcludeTaskbar(Monitor, Monitor, new RECT(0, 1032, 1920, 1080));
        var card = NativeDayLayout.Place(1850, 1056, 360, 300, work.Left, work.Top, work.Right, work.Bottom, 0, work.Bottom, 1920, 1080, 1);
        Assert.Equal(1032 - 12 - 300, card.Y);
        var menu = TrayPopupPlacement.AtEdge(1850, 1056, 200, 300, new(work.Left, work.Top, work.Width, work.Height), TrayTaskbarEdge.Bottom, 96);
        Assert.Equal(1032 - 12 - 300, menu.Y);
    }
}
