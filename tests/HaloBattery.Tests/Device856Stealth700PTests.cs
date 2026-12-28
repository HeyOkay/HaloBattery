using System.Text;
using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Core.Transport;
using Xunit;
using static HaloBattery.Tests.TurtleBeachTestWire;

namespace HaloBattery.Tests;

/// <summary>#856: the Turtle Beach Stealth 700 Gen 3 PlayStation transmitter 10F5:226B ("Stealth 700P Gen 3").
/// It takes the same two CoAP writes as 2251/2262, but, like #935's 223C, only on the FF13:0001 control
/// collection on interface 3 (where Windows exposes one): no fallback to another FF13 usage or vendor page.</summary>
public sealed class Device856Stealth700PTests
{
    // The reporter's Diagnostics for the 226B, in this order:
    //   VID=10f5 PID=226b if=3 usage=000c:0001 'Turtle Beach Corp' 'Stealth 700P Gen 3'
    //   VID=10f5 PID=226b if=3 usage=ff13:0001 'Turtle Beach Corp' 'Stealth 700P Gen 3'
    private static HidDeviceInfo Collection(string path, int page, int pid = 0x226b, int usage = 1, int iface = 3) =>
        new(Encoding.UTF8.GetBytes(path), 0x10f5, (ushort)pid, "SN", 0, "Turtle Beach Corp", "Stealth 700P Gen 3", (ushort)page, (ushort)usage, iface);

    [Fact]
    public async Task ReporterLayoutStillTakesTheCoapReadOnTheControlCollection()
    {
        // The consumer collection comes FIRST, as in the reporter's file.
        var consumer = Collection("226b-consumer", 0x000c); var vendor = Collection("226b-vendor", 0xff13);
        var steps = new List<TurtleBeachTestStep> { Enum(consumer, vendor) }; CoapSuccess(steps, vendor, 69);
        var f = new TurtleBeachTestFixture(steps); var p = f.Provider(); var r = Assert.Single(await p.PollAsync());
        Assert.Equal(("turtlebeach:stealth700", "Stealth 700P Gen 3", (int?)69, true, false), (r.Key, r.Name, r.Level, r.Online, r.ChargingKnown));
        Assert.DoesNotContain(p.Diagnostics, line => line.Contains("no FF13:0001 control collection", StringComparison.Ordinal));
        f.Complete();
    }

    // #939 review: enabling 226B must not inherit the older ids' fallback from FF13:0001 to any FF13 usage and then
    // to any vendor page >= FF00. The fixture's script has no Open step, so any session at all fails Complete().
    private static async Task AssertNothingOpened(params HidDeviceInfo[] offered)
    {
        var f = new TurtleBeachTestFixture([Enum(offered)]); var p = f.Provider(); var r = Assert.Single(await p.PollAsync());
        Assert.Equal(("turtlebeach:stealth700", (int?)null, true, false), (r.Key, r.Level, r.Online, r.ChargingKnown));
        Assert.Contains("    no FF13:0001 control collection on interface 3 (not writing to any other collection)", p.Diagnostics);
        Assert.Empty(p.SnapshotLast()); f.Complete();
    }

    [Fact]
    public async Task ConsumerAndUnrelatedVendorCollectionsOnlyOpenNoSession() =>
        await AssertNothingOpened(Collection("226b-consumer", 0x000c), Collection("226b-ff00", 0xff00), Collection("226b-ffff", 0xffff));

    [Theory]
    [InlineData(0xff13, 2, 3)]   // same page, other usage (the older ids' first fallback)
    [InlineData(0xff00, 1, 3)]   // another vendor page (the older ids' second fallback)
    [InlineData(0xffff, 1, 3)]
    [InlineData(0xff13, 1, 2)]   // the right usage on the wrong interface
    [InlineData(0xff13, 1, 0)]
    public async Task NearMissCollectionAloneOpensNoSession(int page, int usage, int iface) =>
        await AssertNothingOpened(Collection("226b-consumer", 0x000c), Collection("226b-near-miss", page, usage: usage, iface: iface));

    [Fact]
    public async Task ControlCollectionOnInterface3IsPickedPastNearMissesListedBeforeIt()
    {
        // Every near miss comes first: a pick that ignored the interface, the usage or the page would open one of
        // them instead (the script then fails on the Open path).
        var offered = new[] { Collection("226b-consumer", 0x000c), Collection("226b-if2", 0xff13, iface: 2), Collection("226b-usage2", 0xff13, usage: 2),
            Collection("226b-ff00", 0xff00), Collection("226b-vendor", 0xff13) };
        var steps = new List<TurtleBeachTestStep> { Enum(offered) }; CoapSuccess(steps, offered[^1], 64);
        var f = new TurtleBeachTestFixture(steps); var r = Assert.Single(await f.Provider().PollAsync());
        Assert.Equal(("turtlebeach:stealth700", (int?)64, true), (r.Key, r.Level, r.Online)); f.Complete();
    }

    [Fact]
    public async Task ControlCollectionWithoutAnExposedInterfaceNumberIsStillRead()
    {
        // hidapi reports -1 when Windows exposes no interface number; FF13:0001 alone then qualifies.
        var vendor = Collection("226b-vendor", 0xff13, iface: -1);
        var steps = new List<TurtleBeachTestStep> { Enum(Collection("226b-consumer", 0x000c, iface: -1), vendor) }; CoapSuccess(steps, vendor, 58);
        var f = new TurtleBeachTestFixture(steps); var r = Assert.Single(await f.Provider().PollAsync());
        Assert.Equal(("turtlebeach:stealth700", (int?)58), (r.Key, r.Level)); f.Complete();
    }

    [Fact]
    public async Task OlderPcTransmitterStillFallsBackToAnotherVendorCollection()
    {
        // The gate is per id: the 2262 PC transmitter (same CoAP read, enabled before #856) keeps its fallback and is
        // still read on an FF00 collection when no FF13:0001 one is listed.
        var pc = Collection("2262-ff00", 0xff00, pid: 0x2262);
        var steps = new List<TurtleBeachTestStep> { Enum(Collection("2262-consumer", 0x000c, pid: 0x2262), pc) }; CoapSuccess(steps, pc, 41);
        var f = new TurtleBeachTestFixture(steps); var r = Assert.Single(await f.Provider().PollAsync());
        Assert.Equal(("turtlebeach:stealth700", (int?)41, true), (r.Key, r.Level, r.Online)); f.Complete();
    }
}
