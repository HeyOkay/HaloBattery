using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Core.Transport;
using HaloBattery.Tests.Golden;
using Xunit;
using Compx = HaloBattery.Tests.CompxBatchOneWire;
using Selectors = HaloBattery.Tests.ReceiverSelectorsTestWire;
using Wire = HaloBattery.Tests.KeyboardTransactionsWire;

namespace HaloBattery.Tests;

// Cable ids taken from OpenMouse-Project/mouse-protocol @fbb6b751 (AGPL-3.0, facts only). Every
// frame below is a capture quoted in that repository, not a guess.
public sealed class OpenMouseOemTests
{
    // docs/vortexseries-ignix-f3-pro.md: the IGNIX F3 Pro's frames on its cable and receiver.
    private static readonly byte[] IgnixCableCharging = [0x03, 0xbc, 0x40, 0x03, 0x64];

    [Fact]
    public async Task IgnixCableShowsChargingWithoutALevelUnderItsOwnIcon()
    {
        var a = Selectors.Inphic(pid: 0x211b); var s = new List<HidReplayStep> { Wire.Enum(0x1d57, a) }; Selectors.Passive(s, a, 100, IgnixCableCharging, attempts: 12);
        var t = new KeyboardTransactionsTransport(s) { AdvanceReadTime = false }; var p = new InphicProvider(t, t.Clock);
        var status = Assert.Single(await p.PollAsync());
        // State 03 never shows the level byte as a reading (the reader's rule for every model).
        Assert.Equal(("inphic:211b", "VortexSeries IGNIX F3 Pro (USB cable)", (int?)null, true, true), (status.Key, status.Name, status.Level, status.Charging, status.Online));
        t.Complete();
    }

    [Fact]
    public void IgnixCableAcceptsOnlyItsOwnModelByte()
    {
        var models = InphicProvider.Pids[0x211b].Models;
        Assert.Equal(((int?)61, false), InphicProvider.ParseFrame([0x03, 0xbc, 0x40, 0x01, 0x3d], models));
        Assert.Equal(((int?)null, true), InphicProvider.ParseFrame(IgnixCableCharging, models));
        Assert.Null(InphicProvider.ParseFrame([0x03, 0x55, 0x40, 0x01, 0x3d], models));
    }

    [Fact]
    public async Task IgnixCableIsListenedToForTwelveReads()
    {
        // The cable announces about every 2 s: the frame on the twelfth read is still taken (a
        // charging frame carries no level, so the window is always used up).
        var a = Selectors.Inphic(pid: 0x211b); var s = new List<HidReplayStep> { Wire.Enum(0x1d57, a), Wire.Open(a) };
        for (int i = 0; i < 11; i++) s.Add(Wire.Read(100, 250));
        s.Add(Wire.Read(100, 250, IgnixCableCharging)); s.Add(Wire.Close());
        var t = new KeyboardTransactionsTransport(s) { AdvanceReadTime = false };
        Assert.True(Assert.Single(await new InphicProvider(t, t.Clock).PollAsync()).Charging);
        t.Complete();
    }

    private static void IgnixListen(List<HidReplayStep> s, HidDeviceInfo cable, byte[] frame)
    { s.Add(Wire.Open(cable)); s.Add(Wire.Read(100, 250, frame)); if (frame[3] != 1) for (int i = 0; i < 11; i++) s.Add(Wire.Read(100, 250)); s.Add(Wire.Close()); }

    [Fact]
    public async Task AnotherIgnixCableInTheSamePollDoesNotKeepTheOldCablesLevel()
    {
        // Cable A reads 61 % on battery; in the next poll only cable B is enumerated and sends a
        // charging frame (no level): B's icon shows no level, not A's 61.
        var a = Selectors.Inphic("ignix-a", pid: 0x211b); var b = Selectors.Inphic("ignix-b", pid: 0x211b);
        var s = new List<HidReplayStep> { Wire.Enum(0x1d57, a) }; IgnixListen(s, a, [0x03, 0xbc, 0x40, 0x01, 0x3d]);
        s.Add(Wire.Enum(0x1d57, b)); IgnixListen(s, b, IgnixCableCharging);
        var t = new KeyboardTransactionsTransport(s) { AdvanceReadTime = false }; var p = new InphicProvider(t, t.Clock);
        Assert.Equal(61, Assert.Single(await p.PollAsync()).Level);
        var r = Assert.Single(await p.PollAsync());
        Assert.Equal(("inphic:211b", (int?)null, true, true), (r.Key, r.Level, r.Charging, r.Online));
        t.Complete();
    }

    [Fact]
    public async Task TheSameIgnixCableKeepsItsLevelThroughAChargingFrame()
    {
        var a = Selectors.Inphic("ignix-a", pid: 0x211b);
        var s = new List<HidReplayStep> { Wire.Enum(0x1d57, a) }; IgnixListen(s, a, [0x03, 0xbc, 0x40, 0x01, 0x3d]);
        s.Add(Wire.Enum(0x1d57, a)); IgnixListen(s, a, IgnixCableCharging);
        var t = new KeyboardTransactionsTransport(s) { AdvanceReadTime = false }; var p = new InphicProvider(t, t.Clock);
        await p.PollAsync();
        var r = Assert.Single(await p.PollAsync());
        Assert.Equal(((int?)61, true, true), (r.Level, r.Charging, r.Online));
        t.Complete();
    }

    private static void FantechAsk(List<HidReplayStep> s, HidDeviceInfo cmd, string id, byte[] reply)
    { s.Add(Compx.Open(cmd, id)); s.Add(Compx.Feature(id)); s.Add(Compx.Read(reply, id)); s.Add(Compx.Close(id)); }

    [Fact]
    public async Task InvaderProCableIsReadInTenthsUnderItsOwnKeyNextToTheReceiver()
    {
        var receiver = Compx.Info(0xfa7e, "r", 1, 0, 9); var cable = Compx.Info(0xfab0, "c", 1, 0, 9);
        var s = new List<HidReplayStep> { Compx.Enum(0x25a7, receiver, cable) };
        FantechAsk(s, receiver, "r", Compx.Fantech(8)); FantechAsk(s, cable, "c", Compx.Fantech(9, 1));
        var t = new CompxBatchOneTransport(s); t.Caps.Set(receiver, input: 6, feature: 17); t.Caps.Set(cable, input: 6, feature: 17);
        var statuses = await new FantechProvider(t, t.Clock, t.Caps).PollAsync();
        Assert.Equal(2, statuses.Count);
        Assert.Equal(("fantech:fa7e", "Redragon Invader Pro", (int?)80, false, "2.4 GHz receiver"), (statuses[0].Key, statuses[0].Name, statuses[0].Level, statuses[0].Charging, statuses[0].Via));
        Assert.Equal(("fantech:fab0", "Redragon Invader Pro", (int?)90, true, "USB cable"), (statuses[1].Key, statuses[1].Name, statuses[1].Level, statuses[1].Charging, statuses[1].Via));
        t.Complete();
    }

    [Fact]
    public async Task InvaderProCableAloneIsRead()
    {
        var cable = Compx.Info(0xfab0, "c", 1, 0, 9); var s = new List<HidReplayStep> { Compx.Enum(0x25a7, cable) };
        FantechAsk(s, cable, "c", Compx.Fantech(10, 0));
        var t = new CompxBatchOneTransport(s); t.Caps.Set(cable, input: 6, feature: 17);
        var status = Assert.Single(await new FantechProvider(t, t.Clock, t.Caps).PollAsync());
        Assert.Equal(("fantech:fab0", (int?)100, false, "USB cable"), (status.Key, status.Level, status.Charging, status.Via));
        t.Complete();
    }

    [Fact]
    public async Task TheFirstAnsweringFantechIdStillEndsTheRoundForTheOtherTwo()
    {
        var cable = Compx.Info(0xfa7b, "x", 1, 0, 9); var receiver = Compx.Info(0xfa7c, "y", 1, 0, 9);
        var s = new List<HidReplayStep> { Compx.Enum(0x25a7, cable, receiver) }; FantechAsk(s, cable, "x", Compx.Fantech(72));
        var t = new CompxBatchOneTransport(s); t.Caps.Set(cable, input: 6, feature: 17); t.Caps.Set(receiver, input: 6, feature: 17);
        Assert.Equal("fantech:fa7b", Assert.Single(await new FantechProvider(t, t.Clock, t.Caps).PollAsync()).Key);
        t.Complete();
    }
}
