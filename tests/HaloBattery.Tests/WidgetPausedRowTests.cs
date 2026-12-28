using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Presentation;
using HaloBattery.Host.Surfaces;
using SkiaSharp;

namespace HaloBattery.Tests;

// #952 review: the widget's One Ring selection filtered on raw Online, so a keyboard asked only after typing (Lofree
// Hyzen, ATK/VGN, MCHOSE K99), which holds its level with Online=false, PollingPaused=true while it sleeps, vanished
// from One Ring. Every widget check now uses DeviceLiveRow.ShownAsLive (Online, or paused with a level).
public sealed class WidgetPausedRowTests
{
    private static readonly DeviceStatus Mouse = new("mouse", "Mouse", 60, Kind: "mouse");
    private static readonly DeviceStatus Live = new("lofree:0025", "Lofree HYZEN67", 15, Kind: "keyboard", WakeOnInput: true, ChargingKnown: false);
    private static readonly DeviceStatus Paused = Live with { Online = false, PollingPaused = true };
    private static readonly DeviceStatus Held = Live with { PollingPaused = true };
    private static readonly DeviceStatus Offline = Live with { Online = false };
    private static readonly string[] SavedOrder = ["mouse", "lofree:0025"];

    [Fact]
    public void TheLiveRowRuleIsOnlineOrPausedWithALevel()
    {
        Assert.True(DeviceLiveRow.ShownAsLive(Live));
        Assert.True(DeviceLiveRow.ShownAsLive(Paused));
        Assert.True(DeviceLiveRow.ShownAsLive(Held));
        Assert.True(DeviceLiveRow.ShownAsLive(Paused with { Level = 0 }));
        Assert.True(DeviceLiveRow.ShownAsLive(Live with { Level = null }));   // online, not reported yet: as before
        Assert.False(DeviceLiveRow.ShownAsLive(Offline));
        Assert.False(DeviceLiveRow.ShownAsLive(Paused with { Level = null }));
        Assert.False(DeviceLiveRow.ShownAsLive(Paused with { Level = 101 }));
        Assert.False(DeviceLiveRow.ShownAsLive(Offline with { PollingStale = true }));
    }

    [Fact]
    public void OneRingPicksAPausedKeyboardWithTheLowestLevelNextToAnOnlineMouse()
    {
        Assert.Equal(["lofree:0025", "mouse"], WidgetLayout.Order([Mouse, Paused]).Select(d => d.Key));
        Assert.Equal(["lofree:0025", "mouse"], WidgetLayout.Order([Mouse, Held]).Select(d => d.Key));
        Assert.Equal(["lofree:0025", "mouse"], WidgetLayout.Order([Mouse, Live]).Select(d => d.Key));
        // A paused row keeps its place by level, not ahead of a lower live one.
        Assert.Equal(["mouse", "lofree:0025"], WidgetLayout.Order([Paused, Mouse with { Level = 5 }]).Select(d => d.Key));
        // All mode keeps the saved slots for every row the tray passes, as before.
        Assert.Equal(SavedOrder, WidgetLayout.Order([Paused, Mouse], SavedOrder).Select(d => d.Key));
        Assert.Equal(SavedOrder, WidgetLayout.Order([Live, Mouse], SavedOrder).Select(d => d.Key));
    }

    [Fact]
    public void OneRingStillSkipsATrulyOfflineKeyboardOrAPausedOneWithNoLevel()
    {
        Assert.Equal(["mouse"], WidgetLayout.Order([Offline, Mouse]).Select(d => d.Key));
        Assert.Equal(["mouse"], WidgetLayout.Order([Paused with { Level = null }, Mouse]).Select(d => d.Key));
        Assert.Equal(["mouse"], WidgetLayout.Order([Offline with { PollingStale = true }, Mouse]).Select(d => d.Key));
        Assert.Empty(WidgetLayout.Order([Offline]));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void WakingFromAPausedRowToAFreshReadingIsNotANewArrival(bool showAll)
    {
        IReadOnlyList<string>? order = showAll ? SavedOrder : null;
        var motion = new WidgetMotion();
        var asleep = WidgetLayout.Order([Mouse, Paused], order);
        var awake = WidgetLayout.Order([Mouse, Live with { Level = 14 }], order);
        var held = WidgetLayout.Order([Mouse, Held with { Level = 14 }], order);
        Assert.False(motion.ObserveDevices(0, asleep, awake, 2, showAll, true));
        Assert.False(motion.ObserveDevices(100, awake, asleep, 2, showAll, true));
        Assert.False(motion.ObserveDevices(200, asleep, held, 2, showAll, true));
        Assert.False(motion.Arriving);
        Assert.Null(motion.PreviewOrder);
    }

    [Fact]
    public void AKeyboardThatComesBackPausedWithALevelArrivesAndJoinsTheOneRingPreview()
    {
        // From truly offline (not drawn in One Ring) to paused with a held level (drawn): it arrives like a reconnect,
        // and the lower-charge keyboard is previewed next to the mouse that was the anchor.
        var motion = new WidgetMotion();
        var next = WidgetLayout.Order([Mouse, Paused]);
        Assert.Equal("lofree:0025", next[0].Key);
        Assert.True(motion.ObserveDevices(0, WidgetLayout.Order([Mouse, Offline]), next, 2, false, true));
        Assert.True(motion.Arriving);
        Assert.Equal(["mouse", "lofree:0025"], motion.PreviewOrder!.Select(d => d.Key));
        // A truly offline keyboard is no arrival and no preview partner.
        var still = new WidgetMotion();
        Assert.False(still.ObserveDevices(0, [Mouse], [Mouse, Offline], 2, false, true));
        Assert.Null(still.PreviewOrder);
    }

    [Fact]
    public void AnArrivalStillFadingKeepsGoingWhenTheKeyboardPauses()
    {
        var motion = new WidgetMotion();
        Assert.True(motion.ObserveDevices(0, [Mouse], WidgetLayout.Order([Mouse, Live]), 2, false, true));
        Assert.True(motion.Arriving);
        motion.ObserveDevices(50, WidgetLayout.Order([Mouse, Live]), WidgetLayout.Order([Mouse, Paused]), 2, false, true);
        Assert.True(motion.Arriving);
        motion.ObserveDevices(60, WidgetLayout.Order([Mouse, Paused]), [Mouse], 1, false, true);
        Assert.False(motion.Arriving);
    }

    [Fact]
    public void TheRingDrawnWithoutResolvedIconOptionsShowsAPausedLevelButGreysAnOfflineOne()
    {
        using var glyphs = new WidgetGlyphs();
        using var bitmap = new SKBitmap(30, 30);
        using var canvas = new SKCanvas(bitmap);
        byte[] Render(DeviceStatus device)
        {
            canvas.Clear(SKColors.Transparent);
            glyphs.Draw(canvas, device, 15, 15, 30, false, 1f);
            canvas.Flush();
            return bitmap.Bytes;
        }
        var live = Render(Live);
        Assert.Equal(live, Render(Paused));
        Assert.NotEqual(live, Render(Offline));
        Assert.Equal(Render(Offline with { Level = null }), Render(Paused with { Level = null }));
    }
}
