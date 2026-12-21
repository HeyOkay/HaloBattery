using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Tests.Golden;
using static HaloBattery.Tests.SteelSeriesTestWire;

namespace HaloBattery.Tests;

/// <summary>SteelSeries mouse ids from qu1ncky/BatteryTray src/providers/steelseries.rs @0d0cb99 (MIT, facts
/// only, after flozz/rivalcfg): Prime / Prime Mini Wireless, Rival 650 Wireless, the Aerox and Prime cable ids
/// (92 without the wireless flag) and the Aerox 3 Wireless Gen 2. All Unverified.</summary>
public sealed class BatteryTraySteelSeriesPortTests
{
    [Theory]
    [InlineData(0x1840, 3, new byte[] { 0, 0xd2 }, new byte[] { 0xd2, 0x0b }, "SteelSeries Prime Wireless", 50, false)]
    [InlineData(0x1848, 3, new byte[] { 0, 0xd2 }, new byte[] { 0xd2, 0x95 }, "SteelSeries Prime Mini Wireless", 100, true)]
    [InlineData(0x1842, 3, new byte[] { 0, 0x92 }, new byte[] { 0x92, 0x8b }, "SteelSeries Prime Wireless (wired)", 50, true)]
    [InlineData(0x184a, 3, new byte[] { 0, 0x92 }, new byte[] { 0x92, 0x0b }, "SteelSeries Prime Mini Wireless (wired)", 50, false)]
    [InlineData(0x183a, 3, new byte[] { 0, 0x92 }, new byte[] { 0x92, 0x95 }, "SteelSeries Aerox 3 Wireless (wired)", 100, true)]
    [InlineData(0x187a, 3, new byte[] { 0, 0x92 }, new byte[] { 0, 0x92, 0x95 }, "SteelSeries Aerox 3 Wireless (wired)", 100, true)]
    [InlineData(0x1854, 3, new byte[] { 0, 0x92 }, new byte[] { 0x92, 0x8b }, "SteelSeries Aerox 5 Wireless (wired)", 50, true)]
    [InlineData(0x185e, 3, new byte[] { 0, 0x92 }, new byte[] { 0x92, 0x8b }, "SteelSeries Aerox 5 Wireless (wired)", 50, true)]
    [InlineData(0x1862, 3, new byte[] { 0, 0x92 }, new byte[] { 0x92, 0x8b }, "SteelSeries Aerox 5 Wireless (wired)", 50, true)]
    [InlineData(0x185a, 3, new byte[] { 0, 0x92 }, new byte[] { 0x92, 0x8b }, "SteelSeries Aerox 9 Wireless (wired)", 50, true)]
    [InlineData(0x1876, 3, new byte[] { 0, 0x92 }, new byte[] { 0x92, 0x8b }, "SteelSeries Aerox 9 Wireless (wired)", 50, true)]
    [InlineData(0x1726, 0, new byte[] { 0, 0xaa, 1 }, new byte[] { 0xaa, 66, 0, 1 }, "SteelSeries Rival 650 Wireless", 66, true)]
    [InlineData(0x172b, 0, new byte[] { 0, 0xaa, 1 }, new byte[] { 0xaa, 70, 0, 0 }, "SteelSeries Rival 650 Wireless (wired)", 70, false)]
    // Aerox 3 Wireless Gen 2: [echo, status, level %] as an owner logged them (rivalcfg issue 276)
    [InlineData(0x1890, 3, new byte[] { 0, 0xd2 }, new byte[] { 0xd2, 0, 0x62, 0 }, "SteelSeries Aerox 3 Wireless Gen 2", 98, false)]
    [InlineData(0x1892, 3, new byte[] { 0, 0x92 }, new byte[] { 0x92, 1, 0x23, 0 }, "SteelSeries Aerox 3 Wireless Gen 2 (wired)", 35, true)]
    [InlineData(0x1892, 3, new byte[] { 0, 0x92 }, new byte[] { 0x92, 2, 0x64, 0 }, "SteelSeries Aerox 3 Wireless Gen 2 (wired)", 100, true)]
    public async Task MouseIsAskedWithItsConnectionsCommandOnTheFfc0Collection(int pid, int iface, byte[] request, byte[] reply, string name, int level, bool charging)
    {
        var other = Info(pid, page: 0x0001, iface: iface, path: "pointer", usage: 2); var vendor = Info(pid, iface: iface, path: "vendor");
        var t = new SteelSeriesTestTransport([Enum(other, vendor), Open(vendor), Write(Packet(64, request)), Read(reply, timeout: 100), Close()]);
        var r = Assert.Single(await new SteelSeriesProvider(t, t.Clock).PollAsync());
        Assert.Equal(($"steelseries:{pid:x4}", name, (int?)level, charging, "mouse"), (r.Key, r.Name, r.Level, r.Charging, r.Kind));
        t.Complete();
    }

    [Fact]
    public async Task CableAndReceiverOfOnePrimeKeepTheirOwnIconsAndBothAreAsked()
    {
        var receiver = Info(0x1840, path: "rx"); var cable = Info(0x1842, path: "cable");
        var t = new SteelSeriesTestTransport([Enum(cable, receiver),
            Open(receiver, "rx"), Write(Packet(64, 0, 0xd2), id: "rx"), Read([0xd2, 0x0b], "rx", 100), Close("rx"),
            Open(cable, "cable"), Write(Packet(64, 0, 0x92), id: "cable"), Read([0x92, 0x8c], "cable", 100), Close("cable")]);
        var result = (await new SteelSeriesProvider(t, t.Clock).PollAsync()).ToDictionary(s => s.Key);
        Assert.Equal((50, false), (result["steelseries:1840"].Level, result["steelseries:1840"].Charging));
        Assert.Equal((55, true), (result["steelseries:1842"].Level, result["steelseries:1842"].Charging));
        t.Complete();
    }

    [Fact]
    public async Task AsleepGen2AnswersWithoutTheEchoAndGivesNoIconAfterThreeAttempts()
    {
        var a = Info(0x1890); var steps = new List<HidReplayStep> { Enum(a), Open(a) };
        for (int i = 0; i < 3; i++) { steps.Add(Write(Packet(64, 0, 0xd2))); steps.Add(Read([0x40, 0xff, 0, 0], timeout: 100)); }
        steps.Add(Close()); var t = new SteelSeriesTestTransport(steps);
        Assert.Empty(await new SteelSeriesProvider(t, t.Clock).PollAsync()); t.Complete();
    }

    [Theory]
    [InlineData(SteelSeriesParser.AeroxGen2, new byte[] { 0xd2, 0, 0xff, 0 }, null, false)]   // level not known yet
    [InlineData(SteelSeriesParser.AeroxGen2Wired, new byte[] { 0x92, 1, 0xff, 0 }, null, false)]
    [InlineData(SteelSeriesParser.AeroxGen2, new byte[] { 0x40, 0xff, 0, 0 }, null, false)]  // asleep or off
    [InlineData(SteelSeriesParser.AeroxGen2, new byte[] { 0xd2, 0, 0 }, 0, false)]
    [InlineData(SteelSeriesParser.AeroxGen2, new byte[] { 0, 0xd2, 0, 0x36, 0 }, 54, false)]
    [InlineData(SteelSeriesParser.AeroxGen2, new byte[] { 0xd2, 3, 0x36, 0 }, null, false)]  // no such status
    [InlineData(SteelSeriesParser.AeroxGen2, new byte[] { 0xd2, 0, 0x65, 0 }, null, false)]
    [InlineData(SteelSeriesParser.AeroxGen2, new byte[] { 0x92, 1, 0x23, 0 }, null, false)]  // the cable's echo on the receiver
    [InlineData(SteelSeriesParser.AeroxGen2Wired, new byte[] { 0xd2, 1, 0x23, 0 }, null, false)]
    [InlineData(SteelSeriesParser.AeroxGen2, new byte[] { 0xd2, 0 }, null, false)]
    [InlineData(SteelSeriesParser.Aerox3Wired, new byte[] { 0xd2, 0x95 }, null, false)]     // the receiver's echo on the cable
    [InlineData(SteelSeriesParser.Aerox3Wired, new byte[] { 0x92, 0x01 }, 0, false)]
    [InlineData(SteelSeriesParser.Aerox3Wired, new byte[] { 0x92, 0x00 }, null, false)]
    [InlineData(SteelSeriesParser.Aerox3, new byte[] { 0x92, 0x95 }, null, false)]          // receivers keep D2 only
    public void Gen2AndCableRepliesNeedTheirOwnEcho(SteelSeriesParser parser, byte[] reply, int? level, bool charging)
    {
        var r = SteelSeriesProvider.Parse(parser, reply);
        Assert.Equal((level, charging, level is not null), (r.Level, r.Charging, r.Online));
    }

    [Fact]
    public void EachNewMouseHasItsOwnExchange()
    {
        foreach (ushort pid in new ushort[] { 0x1840, 0x1848, 0x1890 })
        { Assert.Equal(new byte[] { 0, 0xd2 }, SteelSeriesProvider.MouseExchanges[pid].Request); Assert.Equal(0xd2, SteelSeriesProvider.MouseExchanges[pid].Echo); }
        foreach (ushort pid in new ushort[] { 0x183a, 0x187a, 0x1854, 0x185e, 0x1862, 0x185a, 0x1876, 0x1842, 0x184a, 0x1892 })
        { Assert.Equal(new byte[] { 0, 0x92 }, SteelSeriesProvider.MouseExchanges[pid].Request); Assert.Equal(0x92, SteelSeriesProvider.MouseExchanges[pid].Echo); }
        Assert.False(SteelSeriesProvider.MouseExchanges.ContainsKey(0x1726));
        Assert.False(SteelSeriesProvider.MouseExchanges.ContainsKey(0x172b));
        // the Apex Pro TKL Wireless Gen 3 keyboard ids belong to another change and are not read here
        Assert.False(SteelSeriesProvider.MouseModels.ContainsKey(0x1644));
        Assert.False(SteelSeriesProvider.MouseModels.ContainsKey(0x1646));
    }
}
