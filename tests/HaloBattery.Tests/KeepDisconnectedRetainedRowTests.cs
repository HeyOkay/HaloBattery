using System.Text.Json.Nodes;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Presentation;
using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Core.Scheduling;
using HaloBattery.Core.Transport;
using HaloBattery.Host.Surfaces;
using HaloBattery.Tests.Golden;
using HaloBattery.Tray.Shell;
using SkiaSharp;
using Xunit;
using static HaloBattery.Tests.KeyboardTransactionsWire;

namespace HaloBattery.Tests;

// #952 review (5069001602): with keep_disconnected on, the tray kept a device the poll left out with Online, Charging and
// PollingStale cleared but PollingPaused intact. A paused 15 % Hyzen unplugged next to an online 60 % mouse then stayed a
// paused row with its level: DeviceLiveRow called it live, so One Ring picked the unplugged keyboard over the mouse and the
// widget drew its percentage. These tests run real snapshot transitions: the real LofreeProvider (paused, asleep, then
// its receiver unplugged) and a mouse reader through the real PollingCoordinator, then the tray's own row merge
// (TrayApplication.MergeRows, the code Apply runs) and the widget's selection, icon and caption rules.
public sealed class KeepDisconnectedRetainedRowTests
{
    private const string Key = "lofree:0025";
    private static readonly HidDeviceInfo Keys = Info(0x388d, 0x25, "k", page: 1, usage: 6, iface: 0, product: "HYZEN67@Lofree");
    private static readonly HidDeviceInfo Vendor = Info(0x388d, 0x25, "a", page: 0xff1c, usage: 0x92, iface: 1, product: "HYZEN67@Lofree");
    private static void Idle(List<HidReplayStep> s) { s.Add(Enum(0x388d, Keys, Vendor)); LofreeRemainingEnums(s); }
    // #943 test build 7: the first idle poll now asks once at start without typing; these tests used to send nothing there.
    // Here that question cannot be sent (the receiver does not open): nothing written, the same row, the key at 1 s still asks.
    private static void StartNotSent(List<HidReplayStep> s) { s.Add(Enum(0x388d, Keys, Vendor)); s.Add(Open(Vendor) with { Failure = new IOException("injected: the receiver could not be opened") }); LofreeRemainingEnums(s); }
    private static void Ask(List<HidReplayStep> s, byte level) { s.Add(Enum(0x388d, Keys, Vendor)); s.Add(Open(Vendor)); Transaction(s, 0xaa, 7); Transaction(s, 0x1a, level); s.Add(Close()); LofreeRemainingEnums(s); }
    private static void Check(List<HidReplayStep> s, byte online) { s.Add(Enum(0x388d, Keys, Vendor)); s.Add(Open(Vendor)); Transaction(s, 0xaa, online); s.Add(Close()); LofreeRemainingEnums(s); }
    private static void Unplugged(List<HidReplayStep> s) { s.Add(Enum(0x388d)); LofreeRemainingEnums(s); }

    private sealed class Listener : IKeyboardActivityListener
    {
        public bool Start(Action<int, string> observe, CancellationToken token = default) => true;
        public void Close() { }
        public void Dispose() { }
    }

    private sealed class MouseReader : IDeviceProvider
    {
        public DeviceStatus[] Rows = [new("mouse", "Mouse", 60, Kind: "mouse")];
        public string Name => "mouse_fixture";
        public IReadOnlyList<string> Diagnostics => [];
        public Task<IReadOnlyList<DeviceStatus>> PollAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<DeviceStatus>>(Rows);
    }

    private sealed class Rig : IDisposable
    {
        public readonly KeyboardTransactionsTransport T;
        public readonly KeyboardActivityGate Gate;
        public readonly LofreeProvider P;
        public readonly MouseReader Mouse = new();
        public readonly PollingCoordinator C;
        // The tray's rows (TrayApplication.statuses; WidgetDevices is its Values) and the keys it forgot.
        public readonly Dictionary<string, DeviceStatus> Rows = new(StringComparer.Ordinal);
        public readonly List<string> Forgotten = [];
        public readonly TrayPreferences Preferences;
        public Rig(List<HidReplayStep> s, bool keep)
        {
            T = new KeyboardTransactionsTransport(s);
            double Now() => T.Clock.Milliseconds / 1000d;
            Gate = new KeyboardActivityGate(Now, new Listener());
            P = new LofreeProvider(T, T.Clock, T.Caps, hyzenActivity: Gate, monotonicSeconds: Now);
            C = new PollingCoordinator([new(P), new(Mouse)]);
            Preferences = new TrayPreferences(new JsonObject { ["keep_disconnected"] = keep });
        }
        public void At(double seconds) { long ms = (long)(seconds * 1000); Assert.True(ms >= T.Clock.Milliseconds); T.Clock.Milliseconds = ms; }
        public void Type() => Gate.Observe(1, "k");
        // One poll through the coordinator, then the tray's merge as Apply runs it (with_power_state, then MergeRows
        // with keep_disconnected from the tray's own preferences). Returns the provider's own Hyzen row, if any.
        public async Task<DeviceStatus?> PollAt(double seconds)
        {
            At(seconds);
            var snapshot = await C.PollOnceAsync(force: true);
            TrayApplication.MergeRows(Rows, snapshot.Statuses.Select(status => status.WithPowerState()).ToArray(),
                (key, _) => Preferences.RetainMissing(key), Forgotten.Add);
            return snapshot.Statuses.SingleOrDefault(status => status.Key == Key);
        }
        public DeviceStatus[] Widget => Rows.Values.ToArray();
        public void Dispose() { C.Dispose(); P.Dispose(); Gate.Dispose(); }
    }

    private static readonly WidgetLayout Grid = WidgetLayout.Measure(20, 120, 60);

    // Ink in the caption band under the ring, drawn with the tray's own icon options, as TaskbarWidgetHost does.
    private static int Caption(TrayPreferences preferences, DeviceStatus device)
    {
        using var glyphs = new WidgetGlyphs();
        using var image = new SKBitmap(100, 60);
        using var canvas = new SKCanvas(image);
        canvas.Clear(SKColors.Transparent);
        var icon = new WidgetIcon(preferences.RenderOptions(device, 20, false, 0), default, false, ShowCaption: true);
        glyphs.DrawButton(canvas, device, 25, Grid, false, new(1), false, 20, icon, 0);
        canvas.Flush();
        int sum = 0;
        for (int row = 44; row < 55; row++)
        for (int col = 6; col < 44; col++) sum += image.GetPixel(col, row).Alpha;
        return sum;
    }

    // The flags that say "connected right now", all cleared on a kept row; the level, kind and ChargingKnown stay.
    private static (int?, bool, bool, bool, bool, bool, bool, bool) Flags(DeviceStatus row) =>
        (row.Level, row.Online, row.PollingPaused, row.Asleep, row.Charging, row.Full, row.PollingStale, row.WakeOnInput);

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task APausedHyzenUnpluggedNextToAnOnlineMouseIsKeptGreyAndOneRingPicksTheMouse(bool keep)
    {
        var s = new List<HidReplayStep>();
        StartNotSent(s);            // 0 s: before typing (the start-up question, not sent)
        Ask(s, 15);                 // 1 s: typed, read 15 %
        Idle(s);                    // 30 s: idle, held 15 % with Online=false, PollingPaused=true
        Unplugged(s);               // 40 s: the receiver is unplugged: the provider leaves the row out
        using var rig = new Rig(s, keep);
        await rig.PollAt(0);
        rig.At(1); rig.Type();
        Assert.Equal(15, (await rig.PollAt(1))!.Level);

        var paused = (await rig.PollAt(30))!;
        Assert.Equal(((int?)15, false, true, false, false, false, false, true), Flags(paused));
        Assert.Equal([Key, "mouse"], WidgetLayout.Order(rig.Widget, null).Select(d => d.Key));   // lowest charge, live
        Assert.True(Caption(rig.Preferences, rig.Rows[Key]) > 0);

        Assert.Null(await rig.PollAt(40));
        Assert.Contains(Key, rig.Forgotten);
        Assert.Equal(["mouse"], WidgetLayout.Order(rig.Widget, null).Select(d => d.Key));        // One Ring: the mouse
        if (!keep)
        {
            Assert.Equal(["mouse"], rig.Rows.Keys);                                                // as before: gone
            rig.T.Complete();
            return;
        }
        var kept = rig.Rows[Key];
        Assert.Equal(((int?)15, false, false, false, false, false, false, false), Flags(kept));
        Assert.Equal(("keyboard", false), (kept.Kind, kept.ChargingKnown));
        Assert.False(DeviceLiveRow.ShownAsLive(kept));
        // All mode keeps both saved slots: the keyboard as a grey disconnected row with its last level, no caption.
        Assert.Equal(["mouse", Key], WidgetLayout.Order(rig.Widget, ["mouse", Key]).Select(d => d.Key));
        var icon = rig.Preferences.RenderOptions(kept, 32, false, 0);
        Assert.Equal(((int?)15, false, false), (icon.Level, icon.Online, icon.ForceActive));
        Assert.Equal(0, Caption(rig.Preferences, kept));
        Assert.True(Caption(rig.Preferences, rig.Rows["mouse"]) > 0);
        rig.T.Complete();
    }

    [Fact]
    public async Task AnAsleepHyzenUnpluggedIsKeptAsADisconnectedRowNotAsAnAsleepOne()
    {
        // f77b5b67: the receiver says the idle keyboard is asleep (Online=false, Asleep=true, the last level). Once the
        // receiver is gone nothing answers any more: the kept row is disconnected, not "the receiver says it sleeps".
        var s = new List<HidReplayStep>();
        StartNotSent(s); Ask(s, 15); // 0 s (the start-up question, not sent), 1 s: read 15 %
        Check(s, 0);                // 302 s: 240 s after the key and past the hold: AA only, asleep
        Unplugged(s);               // 310 s
        using var rig = new Rig(s, keep: true);
        await rig.PollAt(0);
        rig.At(1); rig.Type();
        Assert.Equal(15, (await rig.PollAt(1))!.Level);
        var asleep = (await rig.PollAt(302))!;
        Assert.Equal(((int?)15, false, false, true, false, false, false, true), Flags(asleep));

        Assert.Null(await rig.PollAt(310));
        var kept = rig.Rows[Key];
        Assert.Equal(((int?)15, false, false, false, false, false, false, false), Flags(kept));
        Assert.False(DeviceLiveRow.ShownAsLive(kept));
        Assert.Equal(["mouse"], WidgetLayout.Order(rig.Widget, null).Select(d => d.Key));
        Assert.Equal(0, Caption(rig.Preferences, kept));
        rig.T.Complete();
    }

    [Fact]
    public async Task AFullyChargedMouseThatDisappearsIsKeptWithoutItsFullOrChargingState()
    {
        // A live charging 100 % becomes Full (with_power_state). A kept row is not on power any more.
        var s = new List<HidReplayStep>();
        StartNotSent(s); Idle(s);   // the Hyzen's start-up question at 0 s (not sent), nothing at 10 s
        using var rig = new Rig(s, keep: true);
        rig.Mouse.Rows = [new("mouse", "Mouse", 100, Charging: true, Kind: "mouse")];
        await rig.PollAt(0);
        Assert.Equal((true, true), (rig.Rows["mouse"].Full, rig.Rows["mouse"].Charging));
        rig.Mouse.Rows = [];
        await rig.PollAt(10);
        var kept = rig.Rows["mouse"];
        Assert.Equal(((int?)100, false, false, false, false, false, false, false), Flags(kept));
        var icon = rig.Preferences.RenderOptions(kept, 32, false, 0);
        Assert.Equal((false, false, false), (icon.Online, icon.Charging, icon.FullyCharged));
        Assert.Contains("mouse", rig.Forgotten);
        rig.T.Complete();
    }
}
