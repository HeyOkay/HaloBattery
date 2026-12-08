using HaloBattery.Core.Presentation;
using HaloBattery.Host.Surfaces;
using SkiaSharp;

namespace HaloBattery.Tests;

public sealed class NativeMenuVisualContractTests
{
    [Fact]
    public void HeaderClampIncludesTheOriginalFourDipNameHoverInset()
    {
        var name = NativeMenuVisualContract.NameBounds(36, 166, 12, 32, 500);
        Assert.Equal(new SKRect(32, 8, 170, 48), name);
        var field = NativeMenuVisualContract.EditorBounds(180, name, 16);
        Assert.Equal(new SKRect(32, 8, 170, 32), field);
    }
    [Fact]
    public void NarrowRenameFieldKeepsTheOriginalTwentyDipMinimum()
    {
        var field = NativeMenuVisualContract.EditorBounds(40, new(32, 8, 38, 40), 16);
        Assert.Equal(20, field.Width);
        Assert.Equal(24, field.Height);
    }
    [Fact]
    public void SelectionOverridesOpenChildAndEditingSuppressesEveryHighlight()
    {
        Assert.True(NativeMenuVisualContract.Highlight(2, 2, 4, false));
        Assert.False(NativeMenuVisualContract.Highlight(4, 2, 4, false));
        Assert.True(NativeMenuVisualContract.Highlight(4, null, 4, false));
        Assert.False(NativeMenuVisualContract.Highlight(2, 2, 4, true));
        Assert.False(NativeMenuVisualContract.Highlight(4, null, 4, true));
    }
    [Theory]
    [InlineData(true, 226)]
    [InlineData(false, 55)]
    public void RenameUsesTheOpaqueSourceHoverComposite(bool light, byte expected)
    {
        Assert.Equal(new SKColor(expected, expected, expected), NativeMenuVisualContract.EditorFill(light));
        Assert.Equal(new SKColor(117, 117, 117, 102), NativeMenuVisualContract.Contour);
    }
    [Theory]
    [InlineData(TrayTaskbarEdge.Left, -45, 0)]
    [InlineData(TrayTaskbarEdge.Right, 45, 0)]
    [InlineData(TrayTaskbarEdge.Top, 0, -45)]
    [InlineData(TrayTaskbarEdge.Bottom, 0, 45)]
    public void EntryMotionComesFromTheActualTaskbarEdge(TrayTaskbarEdge edge, int x, int y)
    {
        var offset = NativeSurfaceViewport.Motion(edge, 36, 1.25f);
        Assert.Equal(x, offset.X); Assert.Equal(y, offset.Y);
        var end = NativeSurfaceViewport.Motion(edge, 0, 1.25f);
        Assert.Equal(0, end.X); Assert.Equal(0, end.Y);
    }
    [Fact]
    public void WorkAreaClipRemainsAtTheSameScreenPlaneDuringWindowMotion()
    {
        var work = new NativeSurfaceInterop.RECT(0, 0, 1920, 1080);
        var rest = NativeSurfaceViewport.Clip(new(100, 950, 550, 1250), work);
        var moving = NativeSurfaceViewport.Clip(new(100, 995, 550, 1295), work);
        Assert.Equal(1080, 950 + rest.Bottom);
        Assert.Equal(1080, 995 + moving.Bottom);
        Assert.Equal(450, moving.Right); Assert.Equal(0, moving.Left);
    }
    [Fact]
    public void NegativeMonitorAndCompletelyOutsideWindowProduceSafeRegions()
    {
        var clip = NativeSurfaceViewport.Clip(new(-2000, -100, -1500, 300), new(-1920, 0, 0, 1080));
        Assert.Equal(80, clip.Left); Assert.Equal(100, clip.Top); Assert.Equal(500, clip.Right); Assert.Equal(400, clip.Bottom);
        var outside = NativeSurfaceViewport.Clip(new(2000, 0, 2100, 100), new(0, 0, 1920, 1080));
        Assert.Equal(outside.Left, outside.Right);
    }
}
