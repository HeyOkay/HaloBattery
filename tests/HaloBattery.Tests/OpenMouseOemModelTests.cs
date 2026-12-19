using HaloBattery.Core.Providers.Generic;
using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Core.Transport;
using HaloBattery.Tests.Golden;
using Xunit;
using Push = HaloBattery.Tests.ReceiverPushWire;

namespace HaloBattery.Tests;

// Model naming on shared receiver ids, from OpenMouse-Project/mouse-protocol @fbb6b751 (AGPL-3.0,
// facts only). Every frame below is a capture quoted in that repository, not a guess.
public sealed class OpenMouseOemModelTests
{
    // docs/valkyrie-m3-series.md and captures/valkyrie-m3-lite-*.json: VK M3 Lite identity replies.
    private static readonly byte[] ValkyrieReceiver = Convert.FromHexString("1000010B4D3232308401110100" + "4E01" + new string('0', 32) + "C7");
    private static readonly byte[] ValkyrieCable = Convert.FromHexString("1000010B4D3232301703110101" + "6401" + new string('0', 32) + "73");

    [Fact]
    public void ModelCodeIsReadFromAValidInfoReplyOnly()
    {
        Assert.Equal(32, ValkyrieReceiver.Length);
        Assert.Equal("M220", AjazzProvider.ModelCode(ValkyrieReceiver));
        Assert.Equal("M220", AjazzProvider.ModelCode([0, .. ValkyrieCable]));
        Assert.Equal("N625", AjazzProvider.ModelCode(Push.AjInfo()));
        Assert.Null(AjazzProvider.ModelCode(Push.Announce()));
        var broken = ValkyrieReceiver.ToArray(); broken[31] ^= 1; Assert.Null(AjazzProvider.ModelCode(broken));
        Assert.Equal("Valkyrie VK M3 Lite", AjazzProvider.NameFor("M220"));
        Assert.Equal("Valkyrie VK M3", AjazzProvider.NameFor("E023"));
        Assert.Equal("AJAZZ AJ179 V2 MAX", AjazzProvider.NameFor("N625"));
        Assert.Equal("AJAZZ AJ179 V2 MAX", AjazzProvider.NameFor(null));
    }

    [Fact]
    public async Task ValkyrieOnTheReceiverIsNamedFromItsCodeWithChargingUnknown()
    {
        var a = Push.Aj(); var s = new List<HidReplayStep> { Push.Enum(0x249a, a) }; Push.AjAsk(s, a, ValkyrieReceiver);
        var t = new ReceiverPushTransport(s); var r = Assert.Single(await new AjazzProvider(t, t.Clock, t.Caps).PollAsync());
        Assert.Equal(("ajazz:5c2f", "Valkyrie VK M3 Lite", (int?)78, false, false, true), (r.Key, r.Name, r.Level, r.Charging, r.ChargingKnown, r.Online));
        t.Complete();
    }

    [Fact]
    public async Task ValkyrieOnItsCableIsNamedFromItsCodeWithChargingUnknown()
    {
        var w = Push.Aj("wire", true); var s = new List<HidReplayStep> { Push.Enum(0x249a), Push.Enum(0x248a, w) }; Push.AjAsk(s, w, ValkyrieCable);
        var t = new ReceiverPushTransport(s); var r = Assert.Single(await new AjazzProvider(t, t.Clock, t.Caps).PollAsync());
        Assert.Equal(("Valkyrie VK M3 Lite", (int?)100, false, false), (r.Name, r.Level, r.Charging, r.ChargingKnown));
        t.Complete();
    }

    [Fact]
    public async Task AValkyrieFrameWithByteFourteenClearIsNotShownAsCharging()
    {
        // The AJ179's charging value in byte 14, checksum adjusted: for a VK M3 it means nothing known.
        var frame = ValkyrieReceiver.ToArray(); frame[14] = 0; frame[31]--;
        var a = Push.Aj(); var s = new List<HidReplayStep> { Push.Enum(0x249a, a) }; Push.AjAsk(s, a, frame);
        var t = new ReceiverPushTransport(s); var r = Assert.Single(await new AjazzProvider(t, t.Clock, t.Caps).PollAsync());
        Assert.Equal(("Valkyrie VK M3 Lite", (int?)78, false, false), (r.Name, r.Level, r.Charging, r.ChargingKnown));
        t.Complete();
    }

    [Fact]
    public async Task ACancelledPollKeepsTheModelOfTheLastCompletedOne()
    {
        // Poll 2 finds neither id (which drops the model) and is then cancelled in the alternate
        // receivers' enumeration: the drop is undone with the rest of that poll's state.
        var a = Push.Aj(); var s = new List<HidReplayStep> { Push.Enum(0x249a, a) }; Push.AjAsk(s, a, ValkyrieReceiver);
        s.Add(Push.Enum(0x249a)); s.Add(Push.Enum(0x248a)); s.Add(Push.Enum(0x3151));
        s.Add(Push.Enum(0x249a, a)); AnnouncementOnly(s, a);
        var t = new ReceiverPushTransport(s); var p = new AjazzProvider(t, t.Clock, t.Caps);
        await p.PollAsync();
        using (var c = new CancellationTokenSource())
        {
            t.AfterEnumerate = vid => { if (vid == 0x3151) c.Cancel(); };
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => p.PollAsync(c.Token));
            t.AfterEnumerate = null;
        }
        Assert.Equal("Valkyrie VK M3 Lite", Assert.Single(await p.PollAsync()).Name);
        t.Complete();
    }

    [Fact]
    public async Task TheAj179KeepsItsNameAndItsByteFourteenChargingRule()
    {
        var a = Push.Aj(); var s = new List<HidReplayStep> { Push.Enum(0x249a, a) }; Push.AjAsk(s, a, Push.AjInfo(56, 0));
        var t = new ReceiverPushTransport(s); var r = Assert.Single(await new AjazzProvider(t, t.Clock, t.Caps).PollAsync());
        Assert.Equal(("AJAZZ AJ179 V2 MAX", (int?)56, true, true), (r.Name, r.Level, r.Charging, r.ChargingKnown));
        t.Complete();
    }

    private static void AnnouncementOnly(List<HidReplayStep> s, HidDeviceInfo a, byte level = 70)
    { s.Add(Push.Open(a)); s.Add(Push.Write(Push.AjRequest())); s.Add(Push.Read(33, 250, Push.Announce(level))); for (int n = 0; n < 4; n++) s.Add(Push.Read(33, 250)); s.Add(Push.Close()); }

    [Fact]
    public async Task AnAnnouncementKeepsTheModelOfTheLastInfoReplyAndASilentPollToo()
    {
        var a = Push.Aj(); var s = new List<HidReplayStep> { Push.Enum(0x249a, a) }; Push.AjAsk(s, a, ValkyrieReceiver);
        s.Add(Push.Enum(0x249a, a)); AnnouncementOnly(s, a);
        s.Add(Push.Enum(0x249a, a)); Push.AjAsk(s, a, null); s.Add(Push.Enum(0x248a));
        var t = new ReceiverPushTransport(s); var p = new AjazzProvider(t, t.Clock, t.Caps);
        await p.PollAsync();
        var announced = Assert.Single(await p.PollAsync());
        Assert.Equal(("Valkyrie VK M3 Lite", (int?)70, false, true), (announced.Name, announced.Level, announced.ChargingKnown, announced.Online));
        var held = Assert.Single(await p.PollAsync());
        Assert.Equal(("Valkyrie VK M3 Lite", (int?)70, false, false), (held.Name, held.Level, held.ChargingKnown, held.Online));
        t.Complete();
    }

    [Fact]
    public async Task AMouseThatLeftTheEnumerationTakesItsModelWithIt()
    {
        var a = Push.Aj(); var s = new List<HidReplayStep> { Push.Enum(0x249a, a) }; Push.AjAsk(s, a, ValkyrieReceiver);
        s.Add(Push.Enum(0x249a)); s.Add(Push.Enum(0x248a)); s.Add(Push.Enum(0x3151));
        s.Add(Push.Enum(0x249a, a)); AnnouncementOnly(s, a);
        var t = new ReceiverPushTransport(s); var p = new AjazzProvider(t, t.Clock, t.Caps);
        await p.PollAsync(); Assert.Empty(await p.PollAsync());
        var next = Assert.Single(await p.PollAsync());
        Assert.Equal(("AJAZZ AJ179 V2 MAX", true), (next.Name, next.ChargingKnown));
        t.Complete();
    }

    // The model, the held level and the charging state belong to the endpoint that produced them.
    // A direct swap: the old receiver is gone and another one is enumerated in the SAME poll.
    [Fact]
    public async Task ADirectSwapToAnotherReceiverThatOnlyAnnouncesIsNotNamedAfterTheOldMouse()
    {
        var vk = Push.Aj("vk-receiver"); var other = Push.Aj("aj179-receiver"); var s = new List<HidReplayStep> { Push.Enum(0x249a, vk) }; Push.AjAsk(s, vk, ValkyrieReceiver);
        s.Add(Push.Enum(0x249a, other)); AnnouncementOnly(s, other);
        var t = new ReceiverPushTransport(s); var p = new AjazzProvider(t, t.Clock, t.Caps);
        Assert.Equal("Valkyrie VK M3 Lite", Assert.Single(await p.PollAsync()).Name);
        var r = Assert.Single(await p.PollAsync());
        Assert.Equal(("AJAZZ AJ179 V2 MAX", (int?)70, false, true, true), (r.Name, r.Level, r.Charging, r.ChargingKnown, r.Online));
        t.Complete();
    }

    [Fact]
    public async Task ADirectSwapFromAValkyrieReceiverToACableThatOnlyAnnouncesIsNotNamedAfterTheValkyrie()
    {
        // The receiver-to-cable carry is the AJ179 V2 MAX's own handoff; a VK M3 never takes it.
        var vk = Push.Aj("vk-receiver"); var w = Push.Aj("wire", true); var s = new List<HidReplayStep> { Push.Enum(0x249a, vk) }; Push.AjAsk(s, vk, ValkyrieReceiver);
        s.Add(Push.Enum(0x249a)); s.Add(Push.Enum(0x248a, w)); AnnouncementOnly(s, w, 66);
        var t = new ReceiverPushTransport(s); var p = new AjazzProvider(t, t.Clock, t.Caps);
        await p.PollAsync();
        var r = Assert.Single(await p.PollAsync());
        Assert.Equal(("AJAZZ AJ179 V2 MAX", (int?)66, false, true, true), (r.Name, r.Level, r.Charging, r.ChargingKnown, r.Online));
        t.Complete();
    }

    [Fact]
    public async Task ADirectSwapToASilentReceiverDoesNotHoldTheOldMousesLevel()
    {
        var vk = Push.Aj("vk-receiver"); var other = Push.Aj("aj179-receiver"); var s = new List<HidReplayStep> { Push.Enum(0x249a, vk) }; Push.AjAsk(s, vk, ValkyrieReceiver);
        s.Add(Push.Enum(0x249a, other)); Push.AjAsk(s, other, null); s.Add(Push.Enum(0x248a));
        var t = new ReceiverPushTransport(s); var p = new AjazzProvider(t, t.Clock, t.Caps);
        await p.PollAsync();
        var r = Assert.Single(await p.PollAsync());
        Assert.Equal(("ajazz:5c2f", "AJAZZ AJ179 V2 MAX", (int?)null, false, true), (r.Key, r.Name, r.Level, r.Online, r.ChargingKnown));
        t.Complete();
    }

    [Fact]
    public async Task AnEmptyPollDropsTheHeldLevelAsWellAsTheModel()
    {
        var vk = Push.Aj("vk-receiver"); var s = new List<HidReplayStep> { Push.Enum(0x249a, vk) }; Push.AjAsk(s, vk, ValkyrieReceiver);
        s.Add(Push.Enum(0x249a)); s.Add(Push.Enum(0x248a)); s.Add(Push.Enum(0x3151));
        s.Add(Push.Enum(0x249a, vk)); Push.AjAsk(s, vk, null); s.Add(Push.Enum(0x248a));
        var t = new ReceiverPushTransport(s); var p = new AjazzProvider(t, t.Clock, t.Caps);
        await p.PollAsync(); Assert.Empty(await p.PollAsync());
        var r = Assert.Single(await p.PollAsync());
        Assert.Equal(("AJAZZ AJ179 V2 MAX", (int?)null, false), (r.Name, r.Level, r.Online));
        t.Complete();
    }

    [Fact]
    public async Task AFailedCableEnumerationDoesNotDropTheModel()
    {
        var vk = Push.Aj("vk-receiver"); var s = new List<HidReplayStep> { Push.Enum(0x249a, vk) }; Push.AjAsk(s, vk, ValkyrieReceiver);
        s.Add(Push.Enum(0x249a)); s.Add(Push.Enum(0x248a) with { Failure = new IOException("enumeration failed") }); s.Add(Push.Enum(0x3151));
        s.Add(Push.Enum(0x249a, vk)); AnnouncementOnly(s, vk);
        var t = new ReceiverPushTransport(s); var p = new AjazzProvider(t, t.Clock, t.Caps);
        await p.PollAsync(); Assert.Empty(await p.PollAsync());
        var r = Assert.Single(await p.PollAsync());
        Assert.Equal(("Valkyrie VK M3 Lite", (int?)70), (r.Name, r.Level));
        t.Complete();
    }

    [Fact]
    public async Task AFailedCableEnumerationKeepsTheCablesHeldLevel()
    {
        var w = Push.Aj("wire", true); var a = Push.Aj(); var s = new List<HidReplayStep> { Push.Enum(0x249a), Push.Enum(0x248a, w) }; Push.AjAsk(s, w, Push.AjInfo(64, 0));
        s.Add(Push.Enum(0x249a, a)); Push.AjAsk(s, a, null); s.Add(Push.Enum(0x248a) with { Failure = new IOException("enumeration failed") });
        var t = new ReceiverPushTransport(s); var p = new AjazzProvider(t, t.Clock, t.Caps);
        await p.PollAsync();
        var r = Assert.Single(await p.PollAsync());
        Assert.Equal(("AJAZZ AJ179 V2 MAX", (int?)64, true, false), (r.Name, r.Level, r.Charging, r.Online));
        t.Complete();
    }

    // The verified AJ179 V2 MAX paths stay as they were: one receiver (info, announcement, silence)
    // and the docked mouse read from its cable's own info reply while the receiver stays plugged in.
    [Fact]
    public async Task TheAj179OnOneReceiverKeepsItsReadingsAndHold()
    {
        var a = Push.Aj(); var s = new List<HidReplayStep> { Push.Enum(0x249a, a) }; Push.AjAsk(s, a, Push.AjInfo(56, 0));
        s.Add(Push.Enum(0x249a, a)); AnnouncementOnly(s, a, 74);
        s.Add(Push.Enum(0x249a, a)); Push.AjAsk(s, a, null); s.Add(Push.Enum(0x248a));
        var t = new ReceiverPushTransport(s); var p = new AjazzProvider(t, t.Clock, t.Caps);
        var info = Assert.Single(await p.PollAsync()); var announced = Assert.Single(await p.PollAsync()); var held = Assert.Single(await p.PollAsync());
        Assert.Equal(("AJAZZ AJ179 V2 MAX", (int?)56, true, true), (info.Name, info.Level, info.Charging, info.Online));
        Assert.Equal(("AJAZZ AJ179 V2 MAX", (int?)74, false, true), (announced.Name, announced.Level, announced.Charging, announced.Online));
        Assert.Equal(("AJAZZ AJ179 V2 MAX", (int?)74, false), (held.Name, held.Level, held.Online));
        t.Complete();
    }

    [Fact]
    public async Task ASilentCableKeepsItsOwnHeldLevel()
    {
        var w = Push.Aj("wire", true); var s = new List<HidReplayStep> { Push.Enum(0x249a), Push.Enum(0x248a, w) }; Push.AjAsk(s, w, Push.AjInfo(64, 0));
        s.Add(Push.Enum(0x249a)); s.Add(Push.Enum(0x248a, w)); Push.AjAsk(s, w, null);
        var t = new ReceiverPushTransport(s); var p = new AjazzProvider(t, t.Clock, t.Caps);
        await p.PollAsync();
        var r = Assert.Single(await p.PollAsync());
        Assert.Equal(("AJAZZ AJ179 V2 MAX", (int?)64, true, false), (r.Name, r.Level, r.Charging, r.Online));
        t.Complete();
    }

    // A cable is never taken for the receiver's mouse without its own info reply: these ids carry
    // several mice and no serial. The reviewer's replacement: the receiver with a held level is
    // unplugged and a different, silent mouse's cable appears in the same poll. Whether the
    // receiver's last reply named the AJ179's own code (an info reply) or nothing (an announcement),
    // the cable shows no level.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ADirectReplacementByAnotherSilentCableDoesNotShowTheReceiversLevel(bool receiverSentInfo)
    {
        var a = Push.Aj(); var w = Push.Aj("other-mouse-cable", true); var s = new List<HidReplayStep> { Push.Enum(0x249a, a) };
        if (receiverSentInfo) Push.AjAsk(s, a, Push.AjInfo(56, 0)); else AnnouncementOnly(s, a, 56);
        s.Add(Push.Enum(0x249a)); s.Add(Push.Enum(0x248a, w)); Push.AjAsk(s, w, null);
        var t = new ReceiverPushTransport(s); var p = new AjazzProvider(t, t.Clock, t.Caps);
        Assert.Equal(56, Assert.Single(await p.PollAsync()).Level);
        var r = Assert.Single(await p.PollAsync());
        Assert.Equal(("ajazz:5c2f", (int?)null, false, false), (r.Key, r.Level, r.Charging, r.Online));
        Assert.Null(p.SnapshotState().Last);
        t.Complete();
    }

    // An announcement on a cable that has sent no info reply of its own starts fresh: it doesn't
    // take the receiver's charging state, whether the receiver was unplugged or stays enumerated.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AnAnnouncementOnAnUnconfirmedCableDoesNotTakeTheReceiversCharging(bool receiverStays)
    {
        var a = Push.Aj(); var w = Push.Aj("other-mouse-cable", true); var s = new List<HidReplayStep> { Push.Enum(0x249a, a) }; Push.AjAsk(s, a, Push.AjInfo(56, 0));
        if (receiverStays) { s.Add(Push.Enum(0x249a, a)); Push.AjAsk(s, a, null); } else s.Add(Push.Enum(0x249a));
        s.Add(Push.Enum(0x248a, w)); AnnouncementOnly(s, w, 75);
        var t = new ReceiverPushTransport(s); var p = new AjazzProvider(t, t.Clock, t.Caps);
        Assert.True(Assert.Single(await p.PollAsync()).Charging);
        var r = Assert.Single(await p.PollAsync());
        Assert.Equal(("AJAZZ AJ179 V2 MAX", (int?)75, false, true), (r.Name, r.Level, r.Charging, r.Online));
        Assert.False(p.SnapshotState().Charging);
        t.Complete();
    }

    // The #74 docked shape: the receiver stays plugged in with its radio down (silent) and the mouse
    // answers on its cable. While the cable is still silent the receiver keeps its own held level;
    // the cable's info reply (the AJ179's own code) then carries its own level and charging, which
    // its later announcement and silence keep.
    [Fact]
    public async Task TheDockedAj179IsReadFromItsCablesOwnInfoReply()
    {
        var a = Push.Aj(); var w = Push.Aj("wire", true); var s = new List<HidReplayStep> { Push.Enum(0x249a, a) }; Push.AjAsk(s, a, Push.AjInfo(56, 1));
        s.Add(Push.Enum(0x249a, a)); Push.AjAsk(s, a, null); s.Add(Push.Enum(0x248a, w)); Push.AjAsk(s, w, null);
        s.Add(Push.Enum(0x249a, a)); Push.AjAsk(s, a, null); s.Add(Push.Enum(0x248a, w)); Push.AjAsk(s, w, Push.AjInfo(80, 0));
        s.Add(Push.Enum(0x249a, a)); Push.AjAsk(s, a, null); s.Add(Push.Enum(0x248a, w)); AnnouncementOnly(s, w, 79);
        s.Add(Push.Enum(0x249a, a)); Push.AjAsk(s, a, null); s.Add(Push.Enum(0x248a, w)); Push.AjAsk(s, w, null);
        var t = new ReceiverPushTransport(s); var p = new AjazzProvider(t, t.Clock, t.Caps);
        var wireless = Assert.Single(await p.PollAsync()); var docking = Assert.Single(await p.PollAsync());
        var cable = Assert.Single(await p.PollAsync()); var announced = Assert.Single(await p.PollAsync()); var held = Assert.Single(await p.PollAsync());
        Assert.Equal(("AJAZZ AJ179 V2 MAX", (int?)56, false, true), (wireless.Name, wireless.Level, wireless.Charging, wireless.Online));
        Assert.Equal(((int?)56, false, false), (docking.Level, docking.Charging, docking.Online));
        Assert.Equal(("ajazz:5c2f", "AJAZZ AJ179 V2 MAX", (int?)80, true, true, true), (cable.Key, cable.Name, cable.Level, cable.Charging, cable.ChargingKnown, cable.Online));
        Assert.Equal(((int?)79, true, true), (announced.Level, announced.Charging, announced.Online));
        Assert.Equal(((int?)79, true, false), (held.Level, held.Charging, held.Online));
        t.Complete();
    }

    [Fact]
    public void TheEndpointIsTheHidPathsDeviceInstance()
    {
        Assert.Equal("rx:8&2a1b&0", AjazzProvider.Endpoint(false, System.Text.Encoding.ASCII.GetBytes(@"\\?\HID#VID_249A&PID_5C2F&MI_02&Col01#8&2A1B&0&0000#{4d1e55b2-f16f-11cf-88cb-001111000030}")));
        Assert.Equal("rx:8&2a1b&0", AjazzProvider.Endpoint(false, System.Text.Encoding.ASCII.GetBytes(@"\\?\HID#VID_249A&PID_5C2F&MI_02&Col02#8&2A1B&0&0001#{4d1e55b2-f16f-11cf-88cb-001111000030}")));
        Assert.Equal("usb:wire", AjazzProvider.Endpoint(true, "wire"u8.ToArray()));
    }

    // captures/ajazz-aj159-apex.json and captures/angry-miao-infinity/*.json: the two product
    // strings seen on 3151:5007. The reply is our Windows report-5 form of the F7 status.
    private static async Task<IReadOnlyList<HaloBattery.Core.Abstractions.DeviceStatus>> AmPoll(string product, BhPortTransport t)
    {
        var control = BhPortTransport.Info(0x3151, 0x5007, "am-2", 0xffff, 2, 2, product);
        t.Infos.Add(control); t.Infos.Add(BhPortTransport.Info(0x3151, 0x5007, "am-0", 1, 2, 0, product));
        t.Device("am-2", featureReplies: [[5, 0, 0, 0x54, 1, 0, 1, 2, .. new byte[57]]]);
        return await new GenericHidProtocolProvider("am_infinity", t, t.Clock).PollAsync();
    }

    [Fact]
    public async Task AnAjazzReceiverOn5007GetsItsOwnNameAndKey()
    {
        var t = new BhPortTransport(); var status = Assert.Single(await AmPoll("AJAZZ 2.4G 8K", t));
        Assert.Equal(("am_infinity:aj159_apex", "AJAZZ AJ159 Apex", (int?)84, false), (status.Key, status.Name, status.Level, status.ChargingKnown && status.Charging));
        Assert.Equal(["am-2"], t.Opened);
    }

    [Fact]
    public async Task TheAmInfinityReceiverKeepsItsNameAndKey()
    {
        var t = new BhPortTransport(); var status = Assert.Single(await AmPoll("AM INFINITY 8K MOUSE", t));
        Assert.Equal(("am_infinity", "AM Infinity 8K Mouse", (int?)84), (status.Key, status.Name, status.Level));
        Assert.Equal(["am-2"], t.Opened);
    }

    [Fact]
    public async Task AnUnnamedReceiverOn5007IsNotAsked()
    {
        var t = new BhPortTransport(); Assert.Empty(await AmPoll("2.4G Wireless Mouse", t));
        Assert.Empty(t.Opened);
    }
}
