using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Core.Transport;
using HaloBattery.Tests.Golden;
using Xunit;
using static HaloBattery.Tests.CompxBatchOneWire;

namespace HaloBattery.Tests;

// Attack Shark R11 Ultra on its USB cable 3554:FB43, from BatteryHub 1.1.4 src/drivers/kysona.cpp
// IsR11Ultra (krisgfx9/Wireless-Device-Battery-Monitor @ 1f964ae1, GPL-3.0; protocol reference
// only): "receiver 3554:FB44 and cable 3554:FB43, same protocol; one entry". The cable gets the
// receiver's FF02:0002 layout; a standard mouse collection is added to prove it is never opened.
public sealed class BatteryHubAttackSharkR11CablePortTests
{
    private static HidDeviceInfo Cable(string path = "cable", int page = 0xff02, int usage = 2) => Info(0xfb43, path, page, usage, vid: 0x3554);

    [Fact]
    public async Task CableAloneIsReadUnderTheReceiversKeyWithItsChargingFlag()
    {
        var cable = Cable(); var standard = Cable("mouse", 0x0001, 2); var steps = new List<HidReplayStep> { Enum(0x3554, standard, cable) };
        R11Query(steps, cable, Power(66, true));
        var t = new CompxBatchOneTransport(steps); var p = new AttackSharkR11Provider(t, t.Clock, t.Caps);
        var r = Assert.Single(await p.PollAsync()); t.Complete();
        Assert.Equal(("attackshark:fb44", "Attack Shark R11 Ultra", (int?)66, true, true), (r.Key, r.Name, r.Level, r.Charging, r.Online));
        Assert.Contains("[Attack Shark R11] pid=fb43 (cable) interfaces=2", p.Diagnostics);
    }

    [Fact]
    public async Task AnsweringCableWinsAndTheReceiverIsNotAsked()
    {
        var cable = Cable(); var receiver = R11(); var steps = new List<HidReplayStep> { Enum(0x3554, receiver, cable) };
        R11Query(steps, cable, Power(70, true));
        var t = new CompxBatchOneTransport(steps); var r = Assert.Single(await new AttackSharkR11Provider(t, t.Clock, t.Caps).PollAsync()); t.Complete();
        Assert.Equal(((int?)70, true), (r.Level, r.Charging));
    }

    [Fact]
    public async Task SilentCableFallsBackToTheReceiver()
    {
        var cable = Cable(); var receiver = R11(); var steps = new List<HidReplayStep> { Enum(0x3554, receiver, cable) };
        R11Query(steps, cable, null); R11Query(steps, receiver, Power(52, false));
        var t = new CompxBatchOneTransport(steps); var r = Assert.Single(await new AttackSharkR11Provider(t, t.Clock, t.Caps).PollAsync()); t.Complete();
        Assert.Equal(("attackshark:fb44", (int?)52, false), (r.Key, r.Level, r.Charging));
    }

    [Fact]
    public async Task SiblingIdIsNeverOpened()
    {
        var steps = new List<HidReplayStep> { Enum(0x3554, Info(0xfb45, "x", vid: 0x3554)) };
        var t = new CompxBatchOneTransport(steps); Assert.Empty(await new AttackSharkR11Provider(t, t.Clock, t.Caps).PollAsync()); t.Complete();
    }
}
