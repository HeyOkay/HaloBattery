using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Core.Scheduling;
using HaloBattery.Core.Transport;
using HaloBattery.Tests.Golden;
using HaloBattery.Tray.Shell;
using Xunit;
using static HaloBattery.Tests.KeyboardTransactionsWire;

namespace HaloBattery.Tests;

// #952 review: a Hyzen reading held through the five-minute wait is shown but is not a new battery sample.
public sealed class LofreeHyzenLifecycleTests
{
    private const string Key = "lofree:0025";
    private static readonly HidDeviceInfo Keys = Info(0x388d, 0x25, "k", page: 1, usage: 6, iface: 0, product: "HYZEN67@Lofree");
    private static readonly HidDeviceInfo Vendor = Info(0x388d, 0x25, "a", page: 0xff1c, usage: 0x92, iface: 1, product: "HYZEN67@Lofree");
    private static void Poll(List<HidReplayStep> s) => s.Add(Enum(0x388d, Keys, Vendor));
    private static void Ask(List<HidReplayStep> s, byte level) { s.Add(Open(Vendor)); Transaction(s, 0xaa, 7); Transaction(s, 0x1a, level); s.Add(Close()); }

    [Fact]
    public async Task AHeldReadingIsShownButOnlyRealAnswersAreFreshSamples()
    {
        // Real read -> typing again inside the five-minute wait (held reading) -> real read after 300 s, through the
        // real PollingCoordinator: only the two answers are in FreshKeys and pass the tray's history/notification gate.
        var s = new List<HidReplayStep>();
        Poll(s); Ask(s, 83); LofreeRemainingEnums(s);
        Poll(s); LofreeRemainingEnums(s);
        Poll(s); Ask(s, 82); LofreeRemainingEnums(s);
        var activity = new MchoseFakeActivity();
        var t = new KeyboardTransactionsTransport(s);
        using var p = new LofreeProvider(t, t.Clock, t.Caps, hyzenActivity: activity);
        using var c = new PollingCoordinator([new(p)]);

        var first = await c.PollOnceAsync(force: true);
        var read = Assert.Single(first.Statuses);
        Assert.Equal(((int?)83, true, false, false, false), (read.Level, read.Online, read.PollingPaused, read.Charging, read.ChargingKnown));
        Assert.Contains(Key, first.FreshKeys);
        Assert.True(TrayApplication.IsNewSample(first, read));

        t.Clock.Milliseconds += 120_000;
        var second = await c.PollOnceAsync(force: true);
        var held = Assert.Single(second.Statuses);
        Assert.Equal(((int?)83, true, true, false, false), (held.Level, held.Online, held.PollingPaused, held.Charging, held.ChargingKnown));
        Assert.DoesNotContain(Key, second.FreshKeys);
        Assert.False(TrayApplication.IsNewSample(second, held));

        t.Clock.Milliseconds += 185_000;
        var third = await c.PollOnceAsync(force: true);
        var again = Assert.Single(third.Statuses);
        Assert.Equal(((int?)82, true, false, false, false), (again.Level, again.Online, again.PollingPaused, again.Charging, again.ChargingKnown));
        Assert.Contains(Key, third.FreshKeys);
        Assert.True(TrayApplication.IsNewSample(third, again));
        t.Complete();
    }
}
