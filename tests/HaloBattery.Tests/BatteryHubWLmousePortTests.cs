using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Core.Transport;
using Xunit;
using static HaloBattery.Tests.Golden.WLmouseAdapters;

namespace HaloBattery.Tests;

// WLmouse ids ported from BatteryHub 1.1.4 src/drivers/wlmouse.cpp (krisgfx9/Wireless-Device-
// Battery-Monitor @ 1f964ae1, GPL-3.0; protocol reference only). Layout from its header: the
// vendor collection ffff:0000 on interface 2 with a 65-byte feature report 0; reply
// [00][a1][00][02][02][00][83][charging][battery %]. A standard mouse collection on interface 0
// is added to every layout to prove only the vendor collection is opened.
public sealed class BatteryHubWLmousePortTests
{
    private static HidDeviceInfo Standard(ushort pid, string product = "") => Entry(pid, 0, 0x0001, 2, product);
    private static byte[] Reply(byte level, byte charging) => [0, 0xa1, 0, 2, 2, 0, 0x83, charging, level, ..new byte[56]];

    [Theory]
    [InlineData(0xa879, "WLmouse Sword X 8K", true)]
    [InlineData(0xa883, "WLmouse Beast X 8K", false)]
    [InlineData(0xa884, "WLmouse Beast X 8K", true)]
    [InlineData(0xa869, "WLmouse Beast X Mini Pro", true)]
    [InlineData(0xa870, "WLmouse Beast X Pro", false)]
    [InlineData(0xa871, "WLmouse Beast X Pro", true)]
    [InlineData(0xa885, "WLmouse Beast X Mini", false)]
    [InlineData(0xa886, "WLmouse Beast X Mini", true)]
    // #881's Diagnostics: the Beast Miao's receiver and cable name themselves, and its receiver on its own
    // answers not charging.
    [InlineData(0xa866, "WLmouse Beast Miao", false, "WLMOUSE MIAO 8K RECEIVER")]
    [InlineData(0xa867, "WLmouse Beast Miao", true, "WLMOUSE MIAO")]
    public async Task PortedIdGetsTheFeatureQueryOnlyOnItsVendorCollection(int pid, string name, bool cable, string product = "")
    {
        var fixture = new Fixture(); fixture.Add(Standard((ushort)pid, product));
        var puck = fixture.Add(Entry((ushort)pid, 2, 0xffff, 0, product), new() { Feature = Reply(57, cable ? (byte)1 : (byte)0), Caps = new(0, 0, 65) });
        var provider = new WLmouseProvider(fixture, fixture.Clock);
        var status = Assert.Single(await provider.PollAsync());
        Assert.Equal((name, (int?)57, cable, true), (status.Name, status.Level, status.Charging, status.Online));
        Assert.Equal(1, fixture.Opens); Assert.Equal(1, fixture.Closes); Assert.Single(puck.Sent); Assert.Equal(0, puck.InputReads);
    }

    [Fact]
    public async Task BeastX8kCableWinsAndItsReceiverIsSkippedWhileItCharges()
    {
        // wlmouse.cpp pairs the A884 cable with the A883 receiver; Halo reads the cable first
        // when the receiver id is in its receiver list and then skips the receiver.
        var fixture = new Fixture();
        var receiver = fixture.Add(Entry(0xa883, 2, 0xffff, 0, ""), new() { Feature = Reply(40, 0), Caps = new(0, 0, 65) });
        var cable = fixture.Add(Entry(0xa884, 2, 0xffff, 0, ""), new() { Feature = Reply(41, 1), Caps = new(0, 0, 65) });
        var provider = new WLmouseProvider(fixture, fixture.Clock);
        var status = Assert.Single(await provider.PollAsync());
        Assert.Equal(("WLmouse Beast X 8K", (int?)41, true), (status.Name, status.Level, status.Charging));
        Assert.Single(cable.Sent); Assert.Empty(receiver.Sent);
        Assert.Contains(provider.Diagnostics, line => line.Contains("pid=a883: mouse is on the cable, skipping the receiver", StringComparison.Ordinal));
    }

    [Fact]
    public async Task BeastMiaoOnItsCableShowsTheOwnersCapturedChargingReply()
    {
        // #881's Diagnostics with the cable in: the cable A867 ("WLMOUSE MIAO") answered
        // 00 a1 00 02 02 00 83 01 4a = 74 %, charging. The receiver A866 names itself
        // "WLMOUSE MIAO 8K RECEIVER", so the charging cable wins and the receiver is skipped.
        var fixture = new Fixture();
        fixture.Add(Entry(0xa866, 0, 0x0001, 2, "WLMOUSE MIAO 8K RECEIVER"));
        fixture.Add(Entry(0xa866, 1, 0xffff, 1, "WLMOUSE MIAO 8K RECEIVER"));
        var receiver = fixture.Add(Entry(0xa866, 2, 0xffff, 0, "WLMOUSE MIAO 8K RECEIVER"), new() { Feature = Reply(75, 0), Caps = new(0, 0, 65) });
        fixture.Add(Entry(0xa867, 0, 0x0001, 2, "WLMOUSE MIAO"));
        fixture.Add(Entry(0xa867, 1, 0xffff, 1, "WLMOUSE MIAO"));
        byte[] captured = [.. Convert.FromHexString("00a10002020083014a000000"), .. new byte[53]];
        var cable = fixture.Add(Entry(0xa867, 2, 0xffff, 0, "WLMOUSE MIAO"), new() { Feature = captured, Caps = new(0, 0, 65) });
        var provider = new WLmouseProvider(fixture, fixture.Clock);
        var status = Assert.Single(await provider.PollAsync());
        Assert.Equal(("wlmouse", "WLmouse Beast Miao", (int?)74, true, true), (status.Key, status.Name, status.Level, status.Charging, status.Online));
        Assert.Single(cable.Sent); Assert.Empty(receiver.Sent);
        Assert.Contains(provider.Diagnostics, line => line.Contains("reply: 00 a1 00 02 02 00 83 01 4a 00 00 00", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(0xa883)] [InlineData(0xa870)] [InlineData(0xa885)]
    public void PortedReceiverIdsAreReceiversWithoutAReceiverProductString(int pid)
    {
        Assert.True(WLmouseProvider.IsReceiver((ushort)pid, [Entry((ushort)pid, 2, 0xffff, 0, "")]));
        Assert.True(WLmouseProvider.IsFeatureCollection((ushort)pid, 0xffff, 0));
        Assert.False(WLmouseProvider.IsFeatureCollection((ushort)pid, 0xffff, 1));
    }

    [Theory]
    // A882 stays passive here (the golden corpus pins it as the unknown-id example); A888 is the
    // original Beast X, which BatteryHub does not read with this query.
    [InlineData(0xa882)] [InlineData(0xa888)]
    public void UnportedIdsStayOffTheFeatureQuery(int pid) => Assert.False(WLmouseProvider.IsFeatureCollection((ushort)pid, 0xffff, 0));
}
