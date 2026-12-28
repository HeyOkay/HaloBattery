using System.Text;
using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Core.Transport;
using Xunit;
using static HaloBattery.Tests.TurtleBeachTestWire;

namespace HaloBattery.Tests;

/// <summary>#935: the Turtle Beach Stealth 600X Gen 3 transmitter 10F5:223C. It gets only the GSI record ask
/// (and its fresh-token retry), the request an owner captured from Swarm II reading the sibling 2232
/// (krisgfx9/Wireless-Device-Battery-Monitor issue #243); never the SInf opener or the RACE 0x9942 CoAP tunnel.
/// The 2232 itself stays release-held.</summary>
public sealed class Device935Stealth600XTests
{
    // The reporter's Diagnostics (Halo 2.1.1), in this order:
    //   VID=10f5 PID=223c if=3 usage=000c:0001 'Turtle Beach Corp' 'Stealth 600X Gen 3'
    //   VID=10f5 PID=223c if=3 usage=ff13:0001 'Turtle Beach Corp' 'Stealth 600X Gen 3'
    private static HidDeviceInfo Collection(string path, int page, int pid = 0x223c, int usage = 1, int iface = 3) =>
        new(Encoding.UTF8.GetBytes(path), 0x10f5, (ushort)pid, "SN", 0, "Turtle Beach Corp", "Stealth 600X Gen 3", (ushort)page, (ushort)usage, iface);

    // The GSI record text from the owner's capture on the 2232 (71 % in Swarm II, "250" 1 with the cable in).
    // Only the JSON was published, not the reports' RACE/CoAP header bytes, so the frames carry the JSON alone.
    private static string Record(string level, string charging) =>
        "{\"OR\":\"GSI\",\"KVP\":{\"200\":\"1\",\"210\":\"0\",\"220\":\"My Headset\",\"230\":\"1\",\"240\":\"" + level +
        "\",\"250\":\"" + charging + "\",\"260\":\"50\",\"270\":\"0\",\"280\":\"4\",\"290\":\"1\",\"2a0\":\"100\",\"2b0\":\"86\",\"2c0\":\"50\"}}";

    // GET /GSI with Observe, as Swarm II sends it, then the same ask with the fresh token.
    private static readonly byte[] GsiAsk = Convert.FromHexString(
        "061800055a140002994801441404000000000000006100534753490000000000000000000000000000000000000000000000000000000000000000000000");
    private static readonly byte[] GsiFreshAsk = Convert.FromHexString(
        "061800055a140002994801441101000000000000006100534753490000000000000000000000000000000000000000000000000000000000000000000000");

    [Theory]
    [InlineData("71", "0", 71, false)]
    [InlineData("82", "1", 82, true)]
    public async Task ReporterLayoutGetsOnlyTheGsiAskOnTheVendorCollectionAndReadsLevelAndCharging(string level, string charging, int expected, bool expectedCharging)
    {
        // The consumer collection comes FIRST, so a looser collection pick would open it instead.
        var consumer = Collection("223c-consumer", 0x000c); var vendor = Collection("223c-vendor", 0xff13);
        var steps = new List<TurtleBeachTestStep> { Enum(consumer, vendor), Open(vendor), Write(GsiAsk), Input() };
        steps.AddRange(Frames(Record(level, charging)).Select(frame => Input(frame))); steps.Add(Close());
        var f = new TurtleBeachTestFixture(steps); var p = f.Provider(); var r = Assert.Single(await p.PollAsync());
        Assert.Equal(("turtlebeach:stealth600x", "Turtle Beach Stealth 600X Gen 3", (int?)expected, expectedCharging, true, true),
            (r.Key, r.Name, r.Level, r.Charging, r.ChargingKnown, r.Online));
        Assert.Contains("    (asking GSI only, the request Swarm II sends this model)", p.Diagnostics);
        Assert.Contains("    GSI: 3 replies", p.Diagnostics);
        Assert.DoesNotContain(p.Diagnostics, line => line.Contains("not a known model", StringComparison.Ordinal) || line.Contains("release hold", StringComparison.Ordinal));
        Assert.Equal(new double[] { 60, 60, 60, 60 }, f.Clock.Delays); f.Complete();
    }

    [Fact]
    public async Task SilentTransmitterGetsGsiThenTheShortFreshRetryAndNoCoapTunnel()
    {
        // Headset switched off: the owner saw no fragment at all. After the 16 GSI reads only the 5-read fresh
        // ask follows; no SInf before it and no RACE 0x9942 enable after it.
        var vendor = Collection("223c-vendor", 0xff13); var steps = new List<TurtleBeachTestStep> { Enum(vendor), Open(vendor), Write(GsiAsk) };
        for (int i = 0; i < 16; i++) steps.Add(Input());
        steps.Add(Write(GsiFreshAsk)); for (int i = 0; i < 5; i++) steps.Add(Input()); steps.Add(Close());
        var f = new TurtleBeachTestFixture(steps); var r = Assert.Single(await f.Provider().PollAsync());
        Assert.Equal(("turtlebeach:stealth600x", (int?)null, true, false), (r.Key, r.Level, r.Online, r.ChargingKnown));
        Assert.Equal(21, f.Clock.Delays.Count); f.Complete();
    }

    // Review on 8f80b64a: the older ids fall back from FF13:0001 to any FF13 collection, then to any vendor page
    // >= FF00. The 223C must not: without the documented FF13:0001 control collection (interface 3 where exposed)
    // it opens nothing. The fixture's script has no Open step, so any session at all fails Complete().
    private static async Task AssertNothingOpened(params HidDeviceInfo[] offered)
    {
        var f = new TurtleBeachTestFixture([Enum(offered)]); var p = f.Provider(); var r = Assert.Single(await p.PollAsync());
        Assert.Equal(("turtlebeach:stealth600x", (int?)null, true, false), (r.Key, r.Level, r.Online, r.ChargingKnown));
        Assert.Contains("    no FF13:0001 control collection on interface 3 (not writing to any other collection)", p.Diagnostics);
        Assert.DoesNotContain(p.Diagnostics, line => line.Contains("asking GSI only", StringComparison.Ordinal));
        Assert.Empty(p.SnapshotLast()); f.Complete();
    }

    [Fact]
    public async Task ConsumerAndUnrelatedVendorCollectionOnlyOpenNoSession() =>
        await AssertNothingOpened(Collection("223c-consumer", 0x000c), Collection("223c-unrelated", 0xff00));

    [Theory]
    [InlineData(0xff13, 2, 3)]   // same page, other usage (the older ids' first fallback)
    [InlineData(0xff00, 1, 3)]   // another vendor page (the older ids' second fallback)
    [InlineData(0xffff, 1, 3)]
    [InlineData(0xff13, 1, 2)]   // the right usage on the wrong interface
    [InlineData(0xff13, 1, 0)]
    public async Task NearMissCollectionAloneOpensNoSession(int page, int usage, int iface) =>
        await AssertNothingOpened(Collection("223c-consumer", 0x000c), Collection("223c-near-miss", page, usage: usage, iface: iface));

    [Fact]
    public async Task ControlCollectionOnInterface3IsPickedPastNearMissesListedBeforeIt()
    {
        // Every near miss comes first: a pick that ignored the interface, the usage or the page would open one of
        // them instead (the script then fails on the Open path).
        var offered = new[] { Collection("223c-consumer", 0x000c), Collection("223c-if2", 0xff13, iface: 2), Collection("223c-usage2", 0xff13, usage: 2),
            Collection("223c-ff00", 0xff00), Collection("223c-vendor", 0xff13) };
        var steps = new List<TurtleBeachTestStep> { Enum(offered), Open(offered[^1]), Write(GsiAsk) };
        steps.AddRange(Frames(Record("64", "0")).Select(frame => Input(frame))); steps.Add(Close());
        var f = new TurtleBeachTestFixture(steps); var r = Assert.Single(await f.Provider().PollAsync());
        Assert.Equal(("turtlebeach:stealth600x", (int?)64, false, true), (r.Key, r.Level, r.Charging, r.Online)); f.Complete();
    }

    [Fact]
    public async Task ControlCollectionWithoutAnExposedInterfaceNumberIsStillRead()
    {
        // hidapi reports -1 when Windows exposes no interface number; FF13:0001 alone then qualifies.
        var vendor = Collection("223c-vendor", 0xff13, iface: -1);
        var steps = new List<TurtleBeachTestStep> { Enum(Collection("223c-consumer", 0x000c, iface: -1), vendor), Open(vendor), Write(GsiAsk) };
        steps.AddRange(Frames(Record("58", "1")).Select(frame => Input(frame))); steps.Add(Close());
        var f = new TurtleBeachTestFixture(steps); var r = Assert.Single(await f.Provider().PollAsync());
        Assert.Equal(("turtlebeach:stealth600x", (int?)58, true), (r.Key, r.Level, r.Charging)); f.Complete();
    }

    [Fact]
    public async Task OlderDualIdStillFallsBackToAnotherVendorCollection()
    {
        // Existing models are unchanged: Atlas Air (225E) with only an FF00 collection is still read there.
        var atlas = Info(0x225e, path: "atlas-ff00", page: 0xff00); var steps = new List<TurtleBeachTestStep> { Enum(Info(0x225e, path: "atlas-consumer", page: 0x000c), atlas) };
        SinfSuccess(steps, atlas, 41);
        var f = new TurtleBeachTestFixture(steps); var r = Assert.Single(await f.Provider().PollAsync());
        Assert.Equal(((int?)41, true), (r.Level, r.Online)); f.Complete();
    }

    [Fact]
    public async Task ReleaseHeld2232NextToThe223cIsStillNeverOpened()
    {
        var held = Collection("2232-vendor", 0xff13, 0x2232); var vendor = Collection("223c-vendor", 0xff13);
        var steps = new List<TurtleBeachTestStep> { Enum(held, vendor), Open(vendor), Write(GsiAsk) };
        steps.AddRange(Frames(Record("47", "0")).Select(frame => Input(frame))); steps.Add(Close());
        var f = new TurtleBeachTestFixture(steps); var p = f.Provider(); var r = Assert.Single(await p.PollAsync());
        Assert.Equal(("turtlebeach:stealth600x", (int?)47), (r.Key, r.Level));
        Assert.Contains("[TurtleBeach] pid=2232: release hold; not opening", p.Diagnostics); f.Complete();
    }
}
