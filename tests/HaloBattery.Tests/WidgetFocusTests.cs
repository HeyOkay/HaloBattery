using HaloBattery.Host.Surfaces;

namespace HaloBattery.Tests;

public sealed class WidgetFocusTests
{
    [Theory]
    [InlineData(0x204, 100, false)] // The right-click will replace the open menu.
    [InlineData(0x204, 146, true)]  // Outside the active strip.
    [InlineData(0x201, 100, true)]  // The left-click opens a day card.
    [InlineData(0x207, 100, true)]
    [InlineData(0x20b, 100, true)]
    [InlineData(0x201, 10, false)]  // Inside the menu.
    [InlineData(0x204, 10, false)]
    public void OnlyRightButtonDownOnTheWidgetDefersOutsideDismissal(int message, int x, bool expected)
    {
        Assert.Equal(expected, NativeSurfaceDismiss.ShouldDismiss(message, x, 20,
            (px, py) => px < 50 && py == 20, (px, py) => px is >= 100 and < 146 && py == 20));
    }

    [Fact]
    public void PopupKeepsAllLayersBehindTheTaskbarWithoutActivatingIt()
    {
        NativeSurfaceLayerPosition[] group = [new(1, default), new(2, default), new(3, default)];
        var frame = NativeSurfaceWindowBatch.Plan(group, 42);
        Assert.Equal(new nint[] { 42, 3, 2 }, frame.Select(layer => layer.InsertAfter));
        Assert.All(frame, layer => Assert.Equal(0x210u, layer.Flags));
    }

    [Theory]
    [InlineData(-40, 100, 20, 200, false, true)]
    [InlineData(-40, 100, 20, 200, true, false)]
    [InlineData(0, 0, 10, 100, false, false)]
    [InlineData(200, 150, 280, 190, false, false)]
    [InlineData(30, 150, 30, 170, false, false)]
    public void OnlyOverlappingForeignWindowsObstructWidgetPopup(
        int left, int top, int right, int bottom, bool sameProcess, bool expected)
    {
        Assert.Equal(expected, NativeSurfaceInterop.ObstructsPopup(
            new(-100, 100, 200, 260), new(left, top, right, bottom), sameProcess));
    }

    [Fact]
    public void OpenCardTracksItsDeviceThroughReorderingAndRemoval()
    {
        var card = new WidgetPopup("mouse", false);
        Assert.True(card.Pinned);
        Assert.Equal([true, false], new[] { "mouse", "keyboard" }.Select(card.Highlights));
        Assert.Equal([false, true], new[] { "keyboard", "mouse" }.Select(card.Highlights));
        Assert.False(card.Highlights("other"));
        Assert.False(card.Highlights(null));
    }

    [Fact]
    public void MenuKeepsTheStripOpenWithoutSelectingAnOutgoingCard()
    {
        var menu = new WidgetPopup("mouse", true);
        Assert.True(menu.Pinned);
        Assert.False(menu.Highlights("mouse"));
        WidgetPopup closed = default;
        Assert.False(closed.Pinned);
        Assert.False(closed.Highlights("mouse"));
        Assert.False(closed.Highlights(null));
    }

    [Fact]
    public void TrayWithoutWidgetKeepsItsOutsideClickRule()
    {
        Assert.True(NativeSurfaceDismiss.ShouldDismiss(0x204, 100, 20, (_, _) => false, null));
    }
}
