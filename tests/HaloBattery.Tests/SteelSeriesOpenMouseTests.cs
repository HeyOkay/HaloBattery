using HaloBattery.Core.Providers.Vendors;
using Xunit;
using static HaloBattery.Tests.SteelSeriesTestWire;

namespace HaloBattery.Tests;

/// <summary>SteelSeries mouse reader changes from OpenMouse-Project/mouse-protocol @fbb6b751 (AGPL-3.0,
/// facts only): the Aerox 5 / 9 Wireless full-charge answer and the Rival 3 Wireless Gen 2's missing
/// charging flag. Each test replays a full poll and names the old result it replaces.</summary>
public sealed class SteelSeriesOpenMouseTests
{
    // aerox5-wireless.ts / aerox9-wireless.ts: a full battery answers with 0x7F in the level bits.
    // Before: the step formula made that 630 %, so the poll refused it and the icon disappeared.
    [Theory]
    [InlineData(0x1852, 0xff, true)]
    [InlineData(0x185c, 0x7f, false)]
    [InlineData(0x1860, 0xff, true)]
    [InlineData(0x1858, 0x7f, false)]
    [InlineData(0x1874, 0xff, true)]
    public async Task AeroxFiveAndNineFullChargeAnswerReadsAsOneHundred(int pid, int levelByte, bool charging)
    {
        var a = Info(pid);
        var t = new SteelSeriesTestTransport([Enum(a), Open(a), Write(Packet(64, 0, 0xd2)), Read([0xd2, (byte)levelByte], timeout: 100), Close()]);
        var p = new SteelSeriesProvider(t, t.Clock);
        var r = Assert.Single(await p.PollAsync());
        Assert.Equal(($"steelseries:{pid:x4}", (int?)100, charging, true, "mouse"), (r.Key, r.Level, r.Charging, r.ChargingKnown, r.Kind));
        Assert.Contains(p.Diagnostics, line => line.Contains("full-charge answer", StringComparison.Ordinal));
        t.Complete();
    }

    [Fact]
    public async Task FullChargeAnswerAfterAReportIdZeroIsReadToo()
    {
        var a = Info(0x1858);
        var t = new SteelSeriesTestTransport([Enum(a), Open(a), Write(Packet(64, 0, 0xd2)), Read([0, 0xd2, 0xff], timeout: 100), Close()]);
        var r = Assert.Single(await new SteelSeriesProvider(t, t.Clock).PollAsync());
        Assert.Equal(((int?)100, true), (r.Level, r.Charging)); t.Complete();
    }

    // Only 0x7F is the documented full value: 0x7E, 0x65 (101) and 0xE5 stay refused, and the Aerox 3
    // Wireless (full = 0x15 on hardware in OpenMouse's capture) gets no full-charge reading from d2 ff.
    [Theory]
    [InlineData(0x1858, 0xfe)]
    [InlineData(0x1858, 0x7e)]
    [InlineData(0x1852, 0x65)]
    [InlineData(0x1874, 0xe5)]
    [InlineData(0x1838, 0xff)]
    [InlineData(0x1878, 0x7f)]
    [InlineData(0x1830, 0x7f)]
    public async Task OtherLevelsAboveOneHundredAndOtherModelsStayRefused(int pid, int levelByte)
    {
        var a = Info(pid); bool aerox = pid != 0x1830;
        var t = new SteelSeriesTestTransport(aerox
            ? [Enum(a), Open(a), Write(Packet(64, 0, 0xd2)), Read([0xd2, (byte)levelByte], timeout: 100), Close()]
            : [Enum(a), Open(a), Write(Packet(64, 0, 0xaa, 1)), Read([0xaa, (byte)levelByte, 0, 1], timeout: 100), Close()]);
        Assert.Empty(await new SteelSeriesProvider(t, t.Clock).PollAsync()); t.Complete();
    }

    [Fact]
    public void FullChargeParserNeedsTheD2Echo()
    {
        Assert.Equal(((int?)100, true, true), SteelSeriesProvider.ParseAeroxFullCharge([0xd2, 0xff]));
        Assert.Equal(((int?)null, false, false), SteelSeriesProvider.ParseAeroxFullCharge([0x92, 0xff]));
        Assert.Equal(((int?)null, false, false), SteelSeriesProvider.ParseAeroxFullCharge([0xd2]));
        Assert.Equal(((int?)null, false, false), SteelSeriesProvider.ParseAeroxFullCharge([]));
    }

    // rival-3-wireless-v2.ts: the Gen 2 answers AA 01 with a two-byte level and no charging flag.
    // Before: the Gen 1 parser took byte 2 as the flag, so 2c 00 01 showed 44 % charging.
    [Theory]
    [InlineData(0x1872, false)]
    [InlineData(0x1830, true)]
    public async Task RivalThreeGenTwoReportsChargingAsUnknown(int pid, bool gen1)
    {
        var a = Info(pid, iface: 0);
        var t = new SteelSeriesTestTransport([Enum(a), Open(a), Write(Packet(64, 0, 0xaa, 1)), Read([44, 0, 1], timeout: 100), Close()]);
        var p = new SteelSeriesProvider(t, t.Clock);
        var r = Assert.Single(await p.PollAsync());
        Assert.Equal(((int?)44, gen1, gen1), (r.Level, r.Charging, r.ChargingKnown));
        Assert.Equal(!gen1, p.Diagnostics.Any(line => line.Contains("no charging flag", StringComparison.Ordinal)));
        t.Complete();
    }
}
