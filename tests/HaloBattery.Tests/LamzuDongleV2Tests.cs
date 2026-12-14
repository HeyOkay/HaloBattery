using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Core.Transport;
using HaloBattery.Tests.Golden;
using Xunit;
using static HaloBattery.Tests.AuroraMouseWire;

namespace HaloBattery.Tests;

// #766: LAMZU Orbital 8K Dongle (37B0:0048, the LM20 receiver in LAMZU's own model table) and
// the LM20 cables, read with the Maya X / WLmouse Aurora feature exchange.
public sealed class LamzuDongleV2Tests
{
    // The reporter's whole receiver from the #766 diagnostics: the battery collection is the
    // ffff:0000 one on interface 2; interface 1 also carries ffa0:0001 and ffff:0001.
    private static HidDeviceInfo[] Orbital() =>
    [
        Info(0x37b0, 0x0048, "o-if0", 0x0001, 0x02, 0, "LAMZU Orbital 8K Dongle"),
        Info(0x37b0, 0x0048, "o-if1a", 0x000c, 0x01, 1, "LAMZU Orbital 8K Dongle"),
        Info(0x37b0, 0x0048, "o-if1b", 0x0001, 0x80, 1, "LAMZU Orbital 8K Dongle"),
        Info(0x37b0, 0x0048, "o-if1c", 0xffa0, 0x01, 1, "LAMZU Orbital 8K Dongle"),
        Info(0x37b0, 0x0048, "o-if1d", 0xffff, 0x01, 1, "LAMZU Orbital 8K Dongle"),
        Info(0x37b0, 0x0048, "o-if1e", 0x0001, 0x06, 1, "LAMZU Orbital 8K Dongle"),
        Info(0x37b0, 0x0048, "o-if2", 0xffff, 0x00, 2, "LAMZU Orbital 8K Dongle"),
    ];

    [Fact]
    public async Task OrbitalDongleIsReadOnItsInterfaceTwoCollectionUnderItsOwnIcon()
    {
        var o = Orbital(); var s = new List<HidReplayStep> { Enum(0x37b0, o) }; MayaQuery(s, o[6], AuroraReply(71, 1));
        var t = new AuroraMouseTransport(s); var r = Assert.Single(await new LamzuDongleV2Provider(t, t.Clock).PollAsync());
        Assert.Equal(("lamzu:37b00048", "LAMZU Orbital 8K Dongle", (int?)71, true, true, "mouse"), (r.Key, r.Name, r.Level, r.Charging, r.Online, r.Kind)); t.Complete();
    }

    [Fact]
    public async Task SilentReceiverKeepsTheLastReadingAsleepBelowThreeHundredSeconds()
    {
        var o = Orbital(); var s = new List<HidReplayStep> { Enum(0x37b0, o) }; MayaQuery(s, o[6], AuroraReply(55)); s.Add(Enum(0x37b0, o)); MayaQuery(s, o[6], null);
        s.Add(Enum(0x37b0, o)); MayaQuery(s, o[6], null);
        var t = new AuroraMouseTransport(s); var p = new LamzuDongleV2Provider(t, t.Clock); await p.PollAsync();
        var kept = Assert.Single(await p.PollAsync()); Assert.Equal((55, false, true), (kept.Level ?? -1, kept.Online, kept.Asleep));
        t.Clock.Milliseconds += 300000; Assert.Empty(await p.PollAsync()); t.Complete();
    }

    [Fact]
    public async Task TachiAndOtherLamzuIdsAreNeverOpened()
    {
        // The Tachi (37B0:000C) stays with its own held reader; other 37B0 ids in the model table,
        // including the 8K Dongle V2 (002E) and the Thorn V2 cable (0040), aren't claimed here.
        var t = new AuroraMouseTransport([Enum(0x37b0, Tachi(), Info(0x37b0, 0x0032, "thorn-v2-other-receiver"), Info(0x37b0, 0x002c, "maya-m-cable"),
            Info(0x37b0, 0x002e, "dongle-v2", 0xffff, 0x00, 2, "LAMZU 8K Dongle V2 Dongle"), Info(0x37b0, 0x0040, "thorn-v2-cable", 0xffff, 0x00, 2, "LAMZU THORN V2"))]);
        Assert.Empty(await new LamzuDongleV2Provider(t, t.Clock).PollAsync()); t.Complete();
    }

    [Fact]
    public async Task AReplyFromAnotherExchangeIsLoggedOnce()
    {
        var o = Orbital(); var other = AuroraReply(); other[6] = 0x08; var s = new List<HidReplayStep> { Enum(0x37b0, o), Open(o[6]), Send(), Feature(other) };
        for (int i = 0; i < 9; i++) s.Add(Feature(other)); s.Add(Close());
        var t = new AuroraMouseTransport(s); var p = new LamzuDongleV2Provider(t, t.Clock); Assert.Empty(await p.PollAsync());
        Assert.Single(p.Diagnostics, line => line.StartsWith("    other reply: ", StringComparison.Ordinal)); t.Complete();
    }

    // #766: with the cable in, the reporter's mouse also enumerates as 37B0:0044 "LAMZU Maya X V2"
    // (same ffff:0000 on interface 2) next to the Orbital dongle, which then gets no a1 reply.
    private static HidDeviceInfo[] MayaXCable() =>
    [
        Info(0x37b0, 0x0044, "c-if0", 0x0001, 0x02, 0, "LAMZU Maya X V2"),
        Info(0x37b0, 0x0044, "c-if1a", 0x0001, 0x06, 1, "LAMZU Maya X V2"),
        Info(0x37b0, 0x0044, "c-if1b", 0xffa0, 0x01, 1, "LAMZU Maya X V2"),
        Info(0x37b0, 0x0044, "c-if1c", 0xffff, 0x01, 1, "LAMZU Maya X V2"),
        Info(0x37b0, 0x0044, "c-if2", 0xffff, 0x00, 2, "LAMZU Maya X V2"),
    ];

    [Fact]
    public async Task MayaXV2CableWinsAndKeepsTheOrbitalIcon()
    {
        var o = Orbital(); var c = MayaXCable(); HidDeviceInfo[] all = [.. o, .. c];
        var s = new List<HidReplayStep> { Enum(0x37b0, all) }; MayaQuery(s, c[4], AuroraReply(96, 1));
        var t = new AuroraMouseTransport(s); var r = Assert.Single(await new LamzuDongleV2Provider(t, t.Clock).PollAsync());
        Assert.Equal(("lamzu:37b00048", "LAMZU Maya X V2 (wired)", (int?)96, true, true), (r.Key, r.Name, r.Level, r.Charging, r.Online)); t.Complete();
    }

    [Fact]
    public async Task BackOnTheDongleAfterTheCableTheDongleReadingReturns()
    {
        // The #766 reporter's test-build-2 sequence: cable in (charging), then unplugged and back on the dongle.
        var o = Orbital(); var c = MayaXCable(); HidDeviceInfo[] all = [.. o, .. c];
        var s = new List<HidReplayStep> { Enum(0x37b0, all) }; MayaQuery(s, c[4], AuroraReply(96, 1));
        s.Add(Enum(0x37b0, o)); MayaQuery(s, o[6], AuroraReply(97));
        var t = new AuroraMouseTransport(s); var p = new LamzuDongleV2Provider(t, t.Clock); await p.PollAsync();
        var r = Assert.Single(await p.PollAsync());
        Assert.Equal(("lamzu:37b00048", "LAMZU Orbital 8K Dongle", (int?)97, false, true), (r.Key, r.Name, r.Level, r.Charging, r.Online)); t.Complete();
    }

    [Theory]
    [InlineData(0x0044)] [InlineData(0x0050)] [InlineData(0x0052)] [InlineData(0x0056)] [InlineData(0x0058)] [InlineData(0x005a)]
    public void Lm20CablesShareTheOrbitalKey(int pid)
    {
        Assert.Equal("lamzu:37b00048", LamzuDongleV2Provider.KeyFor((ushort)pid));
        Assert.True(LamzuDongleV2Provider.IsCable((ushort)pid));
        Assert.False(LamzuDongleV2Provider.IsCable(0x0048));
    }
}
