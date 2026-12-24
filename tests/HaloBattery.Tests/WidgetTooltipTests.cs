using HaloBattery.Host.Surfaces;
using static HaloBattery.Host.Surfaces.NativeSurfaceInterop;

namespace HaloBattery.Tests;

public sealed class WidgetTooltipTests
{
    [Theory]
    [InlineData(96, 10, 7, 9)]
    [InlineData(120, 13, 9, 11)]
    [InlineData(144, 15, 11, 14)]
    [InlineData(168, 18, 12, 16)]
    [InlineData(192, 20, 14, 18)]
    public void TrackingControlInsetsIncludeItsNativeBorder(uint dpi, int side, int top, int bottom)
    {
        var margins = WidgetTooltipStyle.Margins(dpi);
        Assert.Equal(side, margins.Left + 2);
        Assert.Equal(side, margins.Right + 3);
        Assert.Equal(top, margins.Top + 1);
        Assert.Equal(bottom, margins.Bottom + 2);
    }

    [Theory]
    [InlineData(1, 0xE50, false)] // DT_CALCRECT for a wrapped label
    [InlineData(1, 0xA50, true)]
    [InlineData(2, 0xA50, false)] // CDDS_POSTPAINT
    public void AcrylicOnlyReplacesTheFinalTextPass(int stage, uint flags, bool expected) =>
        Assert.Equal(expected, WidgetTooltipStyle.ShouldPaint(stage, flags));

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void DepartingExplorerTipPostponesRevealWithoutRestartingHover(bool animate)
    {
        var tip = new WidgetTooltipMotion();
        tip.Update(0, 0, 400, animate);
        Assert.False(tip.ReadyToShow(399, 0));
        Assert.True(tip.ReadyToShow(400, 0));
        tip.Update(400, 0, 0, animate, true);
        tip.Update(720, 0, 0, animate, true);
        Assert.Equal(-1, tip.Showing);
        tip.Update(740, 0, 0, animate);
        Assert.Equal(0, tip.Showing);
        Assert.Equal(animate ? 0 : 255, tip.Alpha);
        Assert.False(tip.ReadyToShow(750, 0));
    }

    [Fact]
    public void LeavingWhileExplorerIsFadingCancelsThePendingTip()
    {
        var tip = new WidgetTooltipMotion();
        tip.Update(0, 1, 400, true);
        tip.Update(450, 1, 0, true, true);
        tip.Update(475, -1, 0, true);
        tip.Update(750, -1, 0, true);
        Assert.Equal(-1, tip.Showing);
        Assert.False(tip.Moving);
    }

    [Theory]
    [InlineData(2070, 1320, 2196, 1375, true)]
    [InlineData(2080, 1250, 2270, 1365, true)]
    [InlineData(1980, 1320, 2100, 1375, false)]
    [InlineData(2070, 1000, 2196, 1375, false)]
    [InlineData(2070, 1020, 2196, 1095, false)]
    public void OnlyNotificationAreaPopupsCanHoldOffRingTip(int left, int top, int right, int bottom, bool expected)
    {
        var bar = new WidgetTaskbar(0, 2113, 1380, 60, 120);
        Assert.Equal(expected, bar.IsTrayTip(new(left, top, right, bottom)));
    }

    [Theory]
    [InlineData(96, 12)]
    [InlineData(120, 15)]
    [InlineData(144, 18)]
    [InlineData(192, 24)]
    public void HintCentersAboveTheHoveredRing(uint dpi, int gap)
    {
        var bar = new WidgetTaskbar(0, 1300, 1000, 60, dpi);
        var origin = WidgetTooltip.Position(bar, 1210, new RECT(0, 0, 1440, 1000), 180, 34);
        Assert.Equal(1120, origin.X);
        Assert.Equal(bar.Top - gap - 34, origin.Y);
    }

    [Theory]
    [InlineData(-1910, -1920)]
    [InlineData(-10, -240)]
    public void HintRespectsBothEdgesAndTopTaskbar(int center, int left)
    {
        var bar = new WidgetTaskbar(0, -1, 0, 60, 120);
        var origin = WidgetTooltip.Position(bar, center, new RECT(-1920, 60, 0, 1080), 240, 40);
        Assert.Equal(left, origin.X);
        Assert.Equal(75, origin.Y);
    }

    [Fact]
    public void CrossingRingsFadesTheOldTextBeforeShowingTheNewOne()
    {
        var tip = new WidgetTooltipMotion();
        tip.Update(0, 0, 400, true);
        tip.Update(399, 0, 400, true);
        Assert.Equal(-1, tip.Showing);
        tip.Update(400, 0, 400, true);
        Assert.True(tip.Moving);
        Assert.Equal(0, tip.Alpha);
        tip.Update(487.5, 0, 400, true);
        Assert.Equal(128, tip.Alpha);
        tip.Update(575, 0, 400, true);
        Assert.Equal(255, tip.Alpha);
        tip.Update(600, 1, 400, true);
        tip.Update(687.5, 2, 400, true);
        Assert.Equal(0, tip.Showing);
        Assert.Equal(128, tip.Alpha);
        tip.Update(775, 2, 400, true);
        Assert.Equal(-1, tip.Showing);
        Assert.False(tip.Moving);
        tip.Update(1087.5, 2, 400, true);
        Assert.Equal(2, tip.Showing);
        Assert.True(tip.Moving);
    }

    [Fact]
    public void ReturningToTheSameRingReversesAnExitWithoutFlashing()
    {
        var tip = new WidgetTooltipMotion();
        tip.Update(0, 1, 0, true);
        tip.Update(175, 1, 0, true);
        tip.Update(200, -1, 0, true);
        tip.Update(260, -1, 0, true);
        byte leaving = tip.Alpha;
        tip.Update(260, 1, 400, true);
        Assert.Equal(leaving, tip.Alpha);
        tip.Update(321, 1, 400, true);
        Assert.Equal(255, tip.Alpha);
        tip.Reset();
        Assert.Equal(-1, tip.Showing);
        Assert.Equal(0, tip.Alpha);
    }

    [Fact]
    public void ReducedMotionKeepsHoverDelayAndSkipsBothFades()
    {
        var tip = new WidgetTooltipMotion();
        tip.Update(0, 0, 400, false);
        Assert.Equal(-1, tip.Showing);
        tip.Update(400, 0, 400, false);
        Assert.Equal(255, tip.Alpha);
        tip.Update(410, -1, 0, false);
        Assert.Equal(-1, tip.Showing);
        Assert.Equal(0, tip.Alpha);
        Assert.False(tip.Moving);
    }
}
