using HaloBattery.Settings.Controls;
namespace HaloBattery.Tests;

public sealed class ExpanderMotionTests
{
    [Theory]
    [InlineData(5200, 600, 100, 500)]
    [InlineData(5200, 600, -200, 800)]
    [InlineData(5200, 600, -4900, 5200)]
    [InlineData(120, 600, 100, 120)]
    [InlineData(5200, 600, 700, 1)]
    [InlineData(5200, 0, 100, 5200)]
    public void AnimationOmitsOnlyOffscreenTravel(double full, double viewport, double top, double expected)
        => Assert.Equal(expected, ExpanderMotion.VisibleHeight(full, viewport, top));

    [Fact]
    public void LongListHasImmediateComparableVisibleMotionInBothDirections()
    {
        var visible = ExpanderMotion.VisibleHeight(5200, 600, 100);
        Assert.InRange(visible * ExpanderMotion.Ease(0.1), 1, 499);
        Assert.InRange(visible * (1 - ExpanderMotion.Ease(0.1)), 1, 499);
        Assert.Equal(0, ExpanderMotion.Ease(0));
        Assert.Equal(1, ExpanderMotion.Ease(1));
        for (int n = 0; n <= 100; n++)
        {
            var t = n / 100d;
            Assert.Equal(1 - ExpanderMotion.Ease(t), ExpanderMotion.Ease(1 - t), 10);
            if (n > 0) Assert.True(ExpanderMotion.Ease(t) > ExpanderMotion.Ease(t - 0.01));
        }
        Assert.Equal(300, ExpanderMotion.DurationMilliseconds);
    }

    [Theory]
    [InlineData(-5, 0)]
    [InlineData(0, 0)]
    [InlineData(150, 250)]
    [InlineData(300, 500)]
    [InlineData(900, 500)]
    public void CompositionTrajectoryUsesElapsedWallTime(double elapsed, double expected)
        => Assert.Equal(expected, ExpanderMotion.Interpolate(0, 500, elapsed));

    [Fact]
    public void ReversalStartsAtTheInterruptedHeightAndAngle()
    {
        var height = ExpanderMotion.Interpolate(0, 500, 120);
        var angle = ExpanderMotion.Interpolate(0, 180, 120);
        Assert.InRange(height, 0.1, 499.9);
        Assert.Equal(height, ExpanderMotion.Interpolate(height, 0, 0));
        Assert.Equal(angle, ExpanderMotion.Interpolate(angle, 0, 0));
        Assert.Equal(0, ExpanderMotion.Interpolate(height, 0, 300));
        Assert.Equal(0, ExpanderMotion.Interpolate(angle, 0, 300));
    }
}
