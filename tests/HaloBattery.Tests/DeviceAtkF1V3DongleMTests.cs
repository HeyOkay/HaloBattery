using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Core.Providers.Vendors.Pulsar;
using HaloBattery.Core.Providers.Vendors.Shared;
using HaloBattery.Core.Transport;
using HaloBattery.Tests.Golden;
using Xunit;
using static HaloBattery.Tests.PulsarTestWire;

namespace HaloBattery.Tests;

// ATK F1 V3 Ultimate+ on its "Wireless mouse 8k dongle-M" receiver, 373B:1303 (reported on Discord; the
// cable 373B:12A9 already reads through the ATK HUB table). Protocol facts from evren-oct/vigil-watt
// @ c97adc38 (MIT) docs/hardware/brands/atk.md and src/VigilWatt.Core/Plugins/Atk/AtkPlugin.cs: the
// battery channel is MI_01 ff02:0002 (17/17 output/input, no feature report), asked with the CompX 08 04
// power query; the two replies below are that source's own hardware captures (75 %, not charging).
public sealed class DeviceAtkF1V3DongleMTests
{
    private const string Product = "Wireless mouse 8k dongle-M";
    private const string Name = "ATK F1 V3 Ultimate+ (8K receiver)";
    private static byte[] Hex(string text) => Convert.FromHexString(text.Replace(" ", "", StringComparison.Ordinal));

    // vigil-watt atk.md section 2.1: replies 1-3 and 4-5 (level 0x4B, flag 0, 4154 / 4149 mV).
    private static readonly byte[] ReplyA = Hex("08 04 00 00 00 02 4B 00 10 3A 00 00 00 00 00 00 B2");
    private static readonly byte[] ReplyB = Hex("08 04 00 00 00 02 4B 00 10 35 00 00 00 00 00 00 B7");
    // The same mouse on its cable, 373B:12A9 (95 %, charging); its layout here is assumed (one ff02:0002).
    private static readonly byte[] CableReply = Hex("08 04 00 00 00 02 5F 01 10 E2 00 00 00 00 00 00 F5");

    // Every collection of the receiver in the reporter's HID list order: ff06:0002 and the other
    // interface-1 collections come before ff02:0002.
    private static HidDeviceInfo[] Reporter(int pid = 0x1303) =>
    [
        Info(0x373b, pid, "mouse0", page: 0x0001, usage: 2, iface: 0, product: Product),
        Info(0x373b, pid, "ff06", page: 0xff06, usage: 2, iface: 1, product: Product),
        Info(0x373b, pid, "mouse1", page: 0x0001, usage: 2, iface: 1, product: Product),
        Info(0x373b, pid, "ff05", page: 0xff05, usage: 0, iface: 1, product: Product),
        Info(0x373b, pid, "ff03", page: 0xff03, usage: 0, iface: 1, product: Product),
        Info(0x373b, pid, "cons", page: 0x000c, usage: 1, iface: 1, product: Product),
        Info(0x373b, pid, "sys", page: 0x0001, usage: 0x80, iface: 1, product: Product),
        Info(0x373b, pid, "ff02", page: 0xff02, usage: 2, iface: 1, product: Product),
        Info(0x373b, pid, "ff04", page: 0xff04, usage: 2, iface: 1, product: Product),
        Info(0x373b, pid, "kbd", page: 0x0001, usage: 6, iface: 2, product: Product),
    ];
    private static HidDeviceInfo Control(HidDeviceInfo[] infos) => infos.Single(d => d.UsagePage == 0xff02);

    private static PulsarTestTransport Transport(List<HidReplayStep> steps, params HidDeviceInfo[] seventeen)
    {
        var t = new PulsarTestTransport(steps);
        foreach (var info in seventeen) t.Caps.Answers[Convert.ToHexString(info.Path)] = 17;
        return t;
    }

    [Fact]
    public void TheMeasuredRepliesAreTheFamilyPowerFrame()
    {
        Assert.Equal(Power(75, 0, 4154), ReplyA);
        Assert.Equal(Power(75, 0, 4149), ReplyB);
        Assert.Equal(Power(95, 1, 4322), CableReply);
        Assert.Equal<(int, bool)?>((75, false), CompXProtocol.ParsePower(ReplyA));
    }

    [Theory]
    [InlineData("A")]
    [InlineData("B")]
    public async Task TheMeasuredReplyReadsSeventyFivePercentNotCharging(string which)
    {
        var infos = Reporter(); var control = Control(infos); var steps = new List<HidReplayStep>();
        Poll(steps, infos, (vid, sonix) => { if (vid == 0x373b && !sonix) Query(steps, control, which == "A" ? ReplyA : ReplyB); });
        var t = Transport(steps, control); var p = t.Provider();
        var d = Assert.Single(await p.PollAsync()); t.Complete();
        Assert.Equal(("pulsar:373b1303", Name, (int?)75, false, true, true, "mouse"),
            (d.Key, d.Name, d.Level, d.Charging, d.ChargingKnown, d.Online, d.Kind));
        Assert.Contains($"  {(which == "A" ? 4154 : 4149)} mV", p.Diagnostics);
        // the normal interrupt-OUT write answered: no SET_REPORT, and only the ff02:0002 path was opened
        Assert.DoesNotContain(steps, s => s.Operation is HidReplayOperation.OpenOutputReportChannel or HidReplayOperation.SetOutputReport);
        Assert.All(steps.Where(s => s.Operation == HidReplayOperation.OpenPath), s => Assert.Equal(control.Path, s.Request));
        Assert.Equal(new[] { PowerRequest() }, steps.Where(s => s.Operation == HidReplayOperation.Write).Select(s => s.Request).ToArray());
    }

    // vigil-watt AtkPlugin.cs WriteQuery: the normal write first, HidD_SetOutputReport when it fails.
    [Fact]
    public async Task NoReplyToTheWriteFallsBackToSetReport()
    {
        var infos = Reporter(); var control = Control(infos); var steps = new List<HidReplayStep>();
        Poll(steps, infos, (vid, sonix) =>
        {
            if (vid != 0x373b || sonix) return;
            Query(steps, control, null); SetReportQuery(steps, control, ReplyA);
        });
        var t = Transport(steps, control); var p = t.Provider();
        var d = Assert.Single(await p.PollAsync()); t.Complete();
        Assert.Equal(("pulsar:373b1303", Name, (int?)75, false), (d.Key, d.Name, d.Level, d.Charging));
        Assert.Contains("    no interrupt-OUT reply; trying HID SET_REPORT", p.Diagnostics);
    }

    // No reply while the mouse is asleep or off (vigil-watt atk.md 2.1): nothing is invented on a first silent
    // poll; after a live reading the receiver keeps it greyed (asleep, not charging) only while it is plugged in.
    [Fact]
    public async Task ASilentReceiverInventsNoLevel()
    {
        var infos = Reporter(); var control = Control(infos); var steps = new List<HidReplayStep>();
        void Silent() => Poll(steps, infos, (vid, sonix) =>
        {
            if (vid != 0x373b || sonix) return;
            Query(steps, control, null); steps.Add(OpenChannel(control)); steps.Add(SetReport(accepted: false)); steps.Add(Close("s"));
        });
        Silent();
        Poll(steps, infos, (vid, sonix) => { if (vid == 0x373b && !sonix) Query(steps, control, ReplyB); });
        Silent();
        Poll(steps, [], null);
        var t = Transport(steps, control); var p = t.Provider();
        Assert.Empty(await p.PollAsync());
        Assert.Contains("    no reply (asleep, or the mouse is idle)", p.Diagnostics);
        Assert.Equal(75, Assert.Single(await p.PollAsync()).Level);
        var asleep = Assert.Single(await p.PollAsync());
        Assert.Equal(("pulsar:373b1303", (int?)75, false, false, true), (asleep.Key, asleep.Level, asleep.Online, asleep.Charging, asleep.Asleep));
        Assert.Empty(await p.PollAsync());
        t.Complete();
    }

    // Readers take the first match: ff04:0002 and ff06:0002 (same usage, other page), ff05 and ff03 all come
    // before ff02:0002 here and report no output length, so only the page-and-usage gate keeps them out.
    [Fact]
    public async Task NearMissCollectionsListedFirstAreNeverAsked()
    {
        var reporter = Reporter(); var control = Control(reporter);
        HidDeviceInfo[] infos = [.. reporter.Where(d => d.UsagePage is 0xff04 or 0xff06 or 0xff05 or 0xff03), .. reporter.Where(d => d.UsagePage is not (0xff04 or 0xff06 or 0xff05 or 0xff03))];
        Assert.True(Array.IndexOf(infos, control) > 3);
        var steps = new List<HidReplayStep>();
        Poll(steps, infos, (vid, sonix) => { if (vid == 0x373b && !sonix) Query(steps, control, ReplyA); });
        var t = new PulsarTestTransport(steps);   // every length unknown, ff02:0002 included
        Assert.Equal(75, Assert.Single(await t.Provider().PollAsync()).Level);
        t.Complete();
    }

    // Only the interface-1 ff02:0002 control was measured. Without it (missing, on another interface, or with an
    // output report that can't take the 17-byte frame) the receiver is skipped: no other collection is opened.
    [Theory]
    [InlineData("missing")]
    [InlineData("other-interface")]
    [InlineData("wrong-length")]
    public async Task WithoutItsInterfaceOneControlNothingIsOpened(string layout)
    {
        var infos = Reporter().ToList(); int i = infos.FindIndex(d => d.UsagePage == 0xff02);
        if (layout == "missing") infos.RemoveAt(i);
        if (layout == "other-interface") infos[i] = infos[i] with { InterfaceNumber = 2 };
        var steps = new List<HidReplayStep>(); Poll(steps, [.. infos]);
        var t = new PulsarTestTransport(steps);
        if (layout == "wrong-length") t.Caps.Answers[Convert.ToHexString(infos[i].Path)] = 65;
        var p = t.Provider();
        Assert.Empty(await p.PollAsync()); t.Complete();
        Assert.Contains($"[Pulsar] pid=373b:1303: no collection to read among {infos.Count}", p.Diagnostics);
    }

    // A 373B id in no table is never asked, even with the same layout and product string. (0x1304, the next id
    // up, is a BITMOUSE cable; 0x1309 is claimed nowhere.)
    [Fact]
    public async Task AnUnlistedSiblingIdIsNeverAsked()
    {
        Assert.False(PulsarProvider.Pids[0x373b].ContainsKey(0x1309));
        Assert.False(PulsarProvider.AtkHubPids.ContainsKey(0x1309));
        Assert.False(BitMouseProtocol.Pids.ContainsKey((0x373b, 0x1309)));
        var infos = Reporter(0x1309); var steps = new List<HidReplayStep>(); Poll(steps, infos);
        var t = Transport(steps, Control(infos));
        Assert.Empty(await t.Provider().PollAsync()); t.Complete();
    }

    // Separate keys and icons: the 12A9 cable is never folded into this receiver (no handoff was observed),
    // and both are asked when both are plugged in.
    [Fact]
    public async Task ReceiverAndCableKeepTheirOwnIcons()
    {
        var infos = Reporter(); var control = Control(infos);
        var cable = Info(0x373b, 0x12a9, "cable", product: "ATK F1 V3 ULTIMATE +");
        var steps = new List<HidReplayStep>();
        Poll(steps, [.. infos, cable], (vid, sonix) =>
        {
            if (vid != 0x373b || sonix) return;
            Query(steps, control, ReplyA); Query(steps, cable, CableReply);
        });
        var t = Transport(steps, control, cable);
        var found = await t.Provider().PollAsync(); t.Complete();
        Assert.Equal(2, found.Count);
        Assert.Contains(found, d => (d.Key, d.Name, d.Level, d.Charging) == ("pulsar:373b1303", Name, 75, false));
        Assert.Contains(found, d => (d.Key, d.Level, d.Charging) == ("pulsar:373b12a9", 95, true));
        Assert.False(PulsarProvider.ReceiverOf.ContainsKey("pulsar:373b12a9"));
        Assert.DoesNotContain("pulsar:373b1303", PulsarProvider.ReceiverOf.Values);
    }

    [Fact]
    public void TheReceiverIsClaimedOnceWithTheFallbackTransport()
    {
        Assert.Equal(Name, PulsarProvider.Pids[0x373b][0x1303]);
        Assert.False(PulsarProvider.AtkHubPids.ContainsKey(0x1303));
        Assert.False(BitMouseProtocol.Pids.ContainsKey((0x373b, 0x1303)));
        Assert.Contains(((ushort)0x373b, (ushort)0x1303), PulsarProvider.SetReportFallbackPids);
        Assert.DoesNotContain(((ushort)0x373b, (ushort)0x1303), PulsarProvider.SetReportPids);
    }
}
