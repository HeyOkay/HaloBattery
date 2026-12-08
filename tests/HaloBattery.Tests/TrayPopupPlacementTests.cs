using HaloBattery.Core.Presentation;

namespace HaloBattery.Tests;

public sealed class TrayPopupPlacementTests
{
    [Theory]
    [InlineData(96, 12)] [InlineData(120, 15)] [InlineData(144, 18)] [InlineData(192, 24)]
    public void BottomTaskbarUsesItsWorkAreaBoundaryAndMonitorDpi(uint dpi, int gap)
    {
        var p = TrayPopupPlacement.AtEdge(1710, 1060, 450, 300, new(0, 0, 1920, 1040), TrayTaskbarEdge.Bottom, dpi);
        Assert.Equal(new PopupPlacement(1920 - 450 - gap, 1040 - 300 - gap, 450, 300), p);
    }

    [Theory]
    [InlineData(TrayTaskbarEdge.Left, 115, 400)]
    [InlineData(TrayTaskbarEdge.Top, 350, 215)]
    [InlineData(TrayTaskbarEdge.Right, 785, 400)]
    [InlineData(TrayTaskbarEdge.Bottom, 350, 785)]
    public void FourEdgesShareInsetsAndCenterAlongTheParallelAxis(TrayTaskbarEdge edge, int x, int y) =>
        Assert.Equal(new PopupPlacement(x, y, 300, 200),
            TrayPopupPlacement.AtEdge(500, 500, 300, 200, new(100, 200, 1000, 800), edge, 120));

    [Theory]
    [InlineData(TrayTaskbarEdge.Top, 1455, 55)]
    [InlineData(TrayTaskbarEdge.Left, 55, 750)]
    [InlineData(TrayTaskbarEdge.Right, 1415, 750)]
    public void OffsetWorkAreaSupportsAllTaskbarSides(TrayTaskbarEdge edge, int x, int y)
    {
        var work = edge switch
        {
            TrayTaskbarEdge.Top => new PopupWorkArea(0, 40, 1920, 1040),
            TrayTaskbarEdge.Left => new PopupWorkArea(40, 0, 1880, 1080),
            _ => new PopupWorkArea(0, 0, 1880, 1080),
        };
        int cx = edge == TrayTaskbarEdge.Top ? 1710 : edge == TrayTaskbarEdge.Left ? 20 : 1900;
        Assert.Equal(new PopupPlacement(x, y, 450, 300), TrayPopupPlacement.AtEdge(cx, 900, 450, 300, work, edge, 120));
    }

    [Fact]
    public void SecondaryMonitorMayHaveNegativeCoordinates() =>
        Assert.Equal(new PopupPlacement(-468, -358, 450, 300),
            TrayPopupPlacement.AtEdge(-210, -20, 450, 300, new(-1920, -1080, 1920, 1040), TrayTaskbarEdge.Bottom, 144));

    [Theory]
    [InlineData(TrayTaskbarEdge.Left)] [InlineData(TrayTaskbarEdge.Top)]
    [InlineData(TrayTaskbarEdge.Right)] [InlineData(TrayTaskbarEdge.Bottom)]
    public void OversizeShrinksToProtectEveryFullInset(TrayTaskbarEdge edge) =>
        Assert.Equal(new PopupPlacement(-1905, 15, 1890, 1050),
            TrayPopupPlacement.AtEdge(-1900, 900, 5000, 5000, new(-1920, 0, 1920, 1080), edge, 120));

    [Theory]
    [InlineData(TrayTaskbarEdge.Left)] [InlineData(TrayTaskbarEdge.Top)]
    [InlineData(TrayTaskbarEdge.Right)] [InlineData(TrayTaskbarEdge.Bottom)]
    public void EveryScreenBoundaryClampsOutOfRangeIconCenters(TrayTaskbarEdge edge)
    {
        foreach (int center in new[] { int.MinValue, int.MaxValue })
        {
            var p = TrayPopupPlacement.AtEdge(center, center, 300, 200, new(0, 0, 1920, 1080), edge, 120);
            Assert.InRange(p.X, 15, 1920 - 300 - 15);
            Assert.InRange(p.Y, 15, 1080 - 200 - 15);
        }
    }

    [Fact]
    public void TaskbarAxisIgnoresIconCoordinatesAndPriorState()
    {
        var a = TrayPopupPlacement.AtEdge(500, int.MinValue, 300, 200, new(0, 0, 1920, 1000), TrayTaskbarEdge.Bottom, 96);
        var b = TrayPopupPlacement.AtEdge(500, int.MaxValue, 300, 200, new(0, 0, 1920, 1000), TrayTaskbarEdge.Bottom, 96);
        Assert.Equal(a, b); Assert.Equal(788, a.Y);
    }

    [Fact]
    public void CoordinatesNearInt32MaximumDoNotOverflow() =>
        Assert.Equal(new PopupPlacement(int.MaxValue - 462, -312, 450, 300),
            TrayPopupPlacement.AtEdge(int.MaxValue, 5, 450, 300, new(int.MaxValue - 1000, -500, 1000, 500), TrayTaskbarEdge.Bottom, 96));

    [Fact]
    public void CoordinatesNearInt32MinimumDoNotOverflow() =>
        Assert.Equal(new PopupPlacement(int.MinValue + 12, int.MinValue + 12, 450, 300),
            TrayPopupPlacement.AtEdge(int.MinValue, int.MinValue, 450, 300, new(int.MinValue, int.MinValue, 1000, 500), TrayTaskbarEdge.Left, 96));

    [Theory]
    [InlineData(1, 1, 0, 0, 1, 1)] [InlineData(10, 10, 4, 4, 2, 2)]
    [InlineData(25, 25, 12, 12, 1, 1)] [InlineData(200, 200, 12, 12, 176, 176)]
    public void TinyWorkAreasReduceInsetsSymmetricallyWithoutLosingThePopup(int w, int h, int x, int y, int pw, int ph) =>
        Assert.Equal(new PopupPlacement(x, y, pw, ph),
            TrayPopupPlacement.AtEdge(int.MaxValue, int.MinValue, 1000, 1000, new(0, 0, w, h), TrayTaskbarEdge.Bottom, 96));

    [Fact]
    public void ExtremelyLargeDpiRemainsBounded() =>
        Assert.Equal(new PopupPlacement(49, 49, 2, 2),
            TrayPopupPlacement.AtEdge(0, 0, int.MaxValue, int.MaxValue, new(0, 0, 100, 100), TrayTaskbarEdge.Top, uint.MaxValue));

    [Theory]
    [InlineData(0, 100)] [InlineData(-1, 100)] [InlineData(100, 0)] [InlineData(100, -1)]
    public void InvalidPopupSizeIsRejected(int width, int height) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => TrayPopupPlacement.AtEdge(0, 0, width, height, new(0, 0, 1000, 1000), TrayTaskbarEdge.Bottom, 96));

    [Theory]
    [InlineData(0, 100)] [InlineData(-1, 100)] [InlineData(100, 0)] [InlineData(100, -1)]
    public void InvalidWorkAreaIsRejected(int width, int height) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => TrayPopupPlacement.AtEdge(0, 0, 100, 100, new(0, 0, width, height), TrayTaskbarEdge.Bottom, 96));

    [Theory]
    [InlineData(int.MaxValue, 0)] [InlineData(0, int.MaxValue)]
    public void UnrepresentableWorkAreaEndpointIsRejected(int x, int y) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => TrayPopupPlacement.AtEdge(0, 0, 100, 100, new(x, y, 100, 100), TrayTaskbarEdge.Bottom, 96));

    [Fact]
    public void ZeroDpiIsRejected() => Assert.Throws<ArgumentOutOfRangeException>(() =>
        TrayPopupPlacement.AtEdge(0, 0, 100, 100, new(0, 0, 1000, 1000), TrayTaskbarEdge.Bottom, 0));

    [Fact]
    public void UnknownTaskbarEdgeIsRejected() => Assert.Throws<ArgumentOutOfRangeException>(() =>
        TrayPopupPlacement.AtEdge(0, 0, 100, 100, new(0, 0, 1000, 1000), (TrayTaskbarEdge)99, 96));
}
