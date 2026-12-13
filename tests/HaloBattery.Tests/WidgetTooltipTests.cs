using HaloBattery.Host.Surfaces;
using static HaloBattery.Host.Surfaces.NativeSurfaceInterop;

namespace HaloBattery.Tests;

public sealed class WidgetTooltipTests
{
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
