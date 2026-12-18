using HaloBattery.Host.Surfaces;

namespace HaloBattery.Tests;

public sealed class WidgetFocusTests
{
    [Theory]
    [InlineData(11, 0, 0, 0x8001, true)]
    [InlineData(11, 0, 0, 0x8003, true)]
    [InlineData(11, 0, 0, 0x8017, true)]
    [InlineData(11, 0, 0, 0x8002, false)]
    [InlineData(11, -4, 0, 0x8001, false)]
    [InlineData(11, 0, 1, 0x8003, false)]
    [InlineData(12, 0, 0, 0x8001, false)]
    public void InputHostRetiresOnlyOnItsPickerWindowDeparture(int hwnd, int obj, int child, int type, bool expected)
    {
        var lease = new WidgetInputLease();
        Assert.True(lease.TryRetain(3, 3, 11, _ => true));
        Assert.Equal(expected, lease.IsPickerDeparture(hwnd, obj, child, (uint)type));
        Assert.Equal(3, lease.TakeExpired());
        Assert.False(lease.IsPickerDeparture(hwnd, obj, child, (uint)type));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(12)]
    public void InputPickerKeepsOnlyItsOwnForegroundHostUntilDismissedOrReplaced(int nextPicker)
    {
        var lease = new WidgetInputLease();
        Assert.False(lease.TryRetain(3, 5, 11, _ => throw new InvalidOperationException()));
        Assert.False(lease.TryRetain(3, 3, 0, _ => throw new InvalidOperationException()));
        Assert.False(lease.TryRetain(3, 3, 11, _ => false));
        Assert.False(lease.Active);
        Assert.True(lease.TryRetain(3, 3, 11, hwnd => hwnd == 3));
        Assert.False(lease.TryRetain(4, 4, 11, _ => throw new InvalidOperationException()));
        Assert.Equal(0, lease.TakeExpired(11));
        Assert.True(lease.Active);
        Assert.Equal(3, lease.TakeExpired(nextPicker));
        Assert.False(lease.Active);
        Assert.Equal(0, lease.TakeExpired());
    }

    [Theory]
    [InlineData(2113, 2033, 1370, true)]
    [InlineData(2153, 2033, 1370, false)] // Adjacent system button.
    [InlineData(2113, 2073, 1370, false)] // Flyout anchored elsewhere.
    [InlineData(2113, 2033, 900, false)]  // Other monitor.
    public void OnlyTheFirstTrayButtonUnderTheOverflowIsAnAnchor(int left, int popupLeft, int bottom, bool expected)
    {
        var bar = new WidgetTaskbar(0, 2113, 1380, 60, 120);
        Assert.Equal(expected, bar.IsOverflowAnchor(new(left, 1380, left + 40, 1440),
            new(popupLeft, bottom - 180, popupLeft + 200, bottom)));
    }

    [Theory]
    [InlineData(10, 20, 10, true, false)] // Delayed Control Center event, card still foreground.
    [InlineData(30, 20, 10, false, false)]
    [InlineData(10, 10, 10, false, false)] // Initial owner, before the card took focus.
    [InlineData(10, 10, 10, true, true)]  // Real return to initial owner.
    [InlineData(30, 30, 10, false, true)]
    [InlineData(30, 30, 10, true, true)]
    [InlineData(30, 0, 10, true, false)]
    public void OnlyCurrentForeignForegroundCanDismiss(int reported, int current, int initial, bool hadFocus, bool expected)
    {
        Assert.Equal(expected, NativeSurfaceDismiss.ShouldDismissForeground(reported, current, initial, hadFocus));
    }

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
