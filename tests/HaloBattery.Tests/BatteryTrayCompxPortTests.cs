using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Core.Transport;
using HaloBattery.Tests.Golden;
using Xunit;
using static HaloBattery.Tests.PulsarTestWire;

namespace HaloBattery.Tests;

// CompX ids from qu1ncky/BatteryTray src/providers/oem_mouse.rs @0d0cb99 (MIT; facts only, none
// of them hardware-tested there). Every id is polled through the full provider with the CompX
// layout (FF02:0002 on interface 1) next to a standard mouse collection on interface 0, so the
// tests also prove only the vendor collection is opened.
public sealed class BatteryTrayCompxPortTests
{
    private static HidDeviceInfo Mouse(int vid, int pid) => Info(vid, pid, "mouse", page: 1, usage: 2, iface: 0);

    /// <summary>08 03 00 .. 00 4a: BatteryTray's link question (command 03) with the 0x55 checksum.</summary>
    private static byte[] LinkRequest() { var r = Packet(17, 8, 3); r[16] = 0x4a; return r; }
    /// <summary>A command 03 answer: status 0, one data byte, 1 = the mouse is linked.</summary>
    private static byte[] LinkReply(bool linked, byte status = 0)
    { var r = Packet(17, 8, 3, status, 0, 0, 1, (byte)(linked ? 1 : 0)); r[16] = (byte)((0x55 - r[..16].Sum(b => b)) & 255); return r; }

    private static void LinkedQuery(List<HidReplayStep> steps, HidDeviceInfo info, byte[]? link, byte[]? power)
    {
        steps.Add(Open(info)); steps.Add(Read(timeout: 30)); steps.Add(Write(LinkRequest())); steps.Add(Read(reply: link));
        if (link is null || MakesPowerRequest(link)) { steps.Add(Write(PowerRequest())); steps.Add(Read(reply: power)); }
        steps.Add(Close());
    }
    private static bool MakesPowerRequest(byte[] link) => PulsarProvider.ParseLink(link) != false;

    [Theory]
    // Cables (and the A9 Ultra Max 2.0's NANO dongle, which BatteryTray asks for the level alone):
    // only the power frame is sent.
    [InlineData(0x3554, 0xf57d, "Kysona M600 (wired)")]
    [InlineData(0x3554, 0xf511, "Compx mouse (wired)")]
    [InlineData(0x373b, 0x103f, "VXE MAD R (wired)")]
    [InlineData(0x373b, 0x11fe, "ATK A9 Ultra Max 2.0 (8K NANO dongle)")]
    [InlineData(0x373b, 0x1017, "ATK X1 Pro Max (wired)")]
    [InlineData(0x373b, 0x1115, "ATK A9 Plus (wired)")]
    [InlineData(0x373b, 0x11e4, "ATK F1 Ultimate 2.0 (wired)")]
    [InlineData(0x373b, 0x128e, "ATK A9 Mini+ (wired)")]
    [InlineData(0x1b1c, 0x2b28, "Corsair Sabre v2 Pro Ultralight (wired)")]
    [InlineData(0x1b1c, 0x2b29, "Corsair Sabre v2 Pro MG (wired)")]
    [InlineData(0x1b1c, 0x2b25, "Corsair Sabre v2 Pro CF (wired)")]
    public async Task CableIdIsReadWithThePowerFrameAloneUnderItsOwnIcon(int vid, int pid, string name)
    {
        var control = Info(vid, pid); var steps = new List<HidReplayStep>();
        Poll(steps, [Mouse(vid, pid), control], (v, sonix) => { if (v == vid && !sonix) Query(steps, control, Power(64, 1, 4100)); });
        var t = new PulsarTestTransport(steps); var r = Assert.Single(await t.Provider().PollAsync()); t.Complete();
        Assert.Equal(($"pulsar:{vid:x4}{pid:x4}", name, (int?)64, true, true, "mouse"), (r.Key, r.Name, r.Level, r.Charging, r.Online, r.Kind));
        Assert.Equal(PulsarQueryKind.Power, PulsarProvider.PowerKind((ushort)vid, (ushort)pid));
    }

    [Theory]
    // Receivers: asked whether the mouse is linked (command 03), then for the level.
    [InlineData(0x3554, 0xf509, "Pulsar X2 V2 (2.4 GHz)")]
    [InlineData(0x3554, 0xf57c, "Kysona M600 (2.4 GHz)")]
    [InlineData(0x3554, 0xf524, "Compx 2.4 GHz mouse")]
    [InlineData(0x3554, 0xf52d, "Compx 2.4 GHz mouse")]
    [InlineData(0x3554, 0xfb5a, "Red Square Kiro (1K receiver)")]
    [InlineData(0x3554, 0xf575, "GravaStar mouse (2.4 GHz)")]
    [InlineData(0x3554, 0xf577, "GravaStar mouse (2.4 GHz)")]
    [InlineData(0x373b, 0x104d, "VXE MAD R (1K dongle)")]
    [InlineData(0x1b1c, 0x2b34, "Corsair Sabre v2 Pro MG")]
    [InlineData(0x1b1c, 0x2b35, "Corsair Sabre v2 Pro CF")]
    [InlineData(0x046a, 0x0330, "CHERRY XTRFY mouse (1K receiver)")]
    public async Task ReceiverIsAskedWhetherItsMouseIsLinkedThenForTheLevel(int vid, int pid, string name)
    {
        var control = Info(vid, pid); var steps = new List<HidReplayStep>();
        Poll(steps, [Mouse(vid, pid), control], (v, sonix) => { if (v == vid && !sonix) LinkedQuery(steps, control, LinkReply(true), Power(95, 0, 4084)); });
        var t = new PulsarTestTransport(steps); var p = t.Provider(); var r = Assert.Single(await p.PollAsync()); t.Complete();
        Assert.Equal(($"pulsar:{vid:x4}{pid:x4}", name, (int?)95, false, true, "mouse"), (r.Key, r.Name, r.Level, r.Charging, r.Online, r.Kind));
        Assert.Contains(p.Diagnostics, line => line.StartsWith("  link reply 1: 08 03 00 00 00 01 01", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ReceiverThatSaysItsMouseIsNotLinkedGreysTheKeptReadingWithoutAskingTheLevel()
    {
        // Without the link question the receiver would be asked 08 04 and could repeat the level of a
        // mouse that is off. With it, "not linked" ends the exchange (no power frame is written; the
        // strict script would fail on one) and the last reading is kept greyed as asleep.
        var control = Info(0x3554, 0xfb5a); var steps = new List<HidReplayStep>();
        Poll(steps, [control], (v, sonix) => { if (v == 0x3554 && !sonix) LinkedQuery(steps, control, LinkReply(true), Power(80, 0, 3990)); });
        Poll(steps, [control], (v, sonix) => { if (v == 0x3554 && !sonix) LinkedQuery(steps, control, LinkReply(false), null); });
        var t = new PulsarTestTransport(steps); var p = t.Provider();
        var live = Assert.Single(await p.PollAsync()); Assert.Equal((80, true, false), (live.Level ?? -1, live.Online, live.Asleep));
        var kept = Assert.Single(await p.PollAsync()); t.Complete();
        Assert.Equal(("pulsar:3554fb5a", 80, false, false, true), (kept.Key, kept.Level ?? -1, kept.Online, kept.Charging, kept.Asleep));
        Assert.Contains(p.Diagnostics, line => line.Contains("not linked; the level is not asked", StringComparison.Ordinal));
    }

    [Fact]
    public async Task UnansweredLinkQuestionStillAsksForTheLevel()
    {
        var control = Info(0x046a, 0x0330); var steps = new List<HidReplayStep>();
        Poll(steps, [control], (v, sonix) => { if (v == 0x046a && !sonix) LinkedQuery(steps, control, null, Power(57, 1, 4010)); });
        var t = new PulsarTestTransport(steps); var p = t.Provider(); var r = Assert.Single(await p.PollAsync()); t.Complete();
        Assert.Equal(("pulsar:046a0330", 57, true, true), (r.Key, r.Level ?? -1, r.Charging, r.Online));
        Assert.Contains(p.Diagnostics, line => line.Contains("no link reply; asking for the level anyway", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ARefusedLinkAnswerSaysNothingAndTheLevelIsAsked()
    {
        // Status 01 (refused) is not "not linked": the next read is empty and the level is asked.
        var control = Info(0x1b1c, 0x2b34); var steps = new List<HidReplayStep>();
        Poll(steps, [control], (v, sonix) =>
        {
            if (v != 0x1b1c || sonix) return;
            steps.AddRange([Open(control), Read(timeout: 30), Write(LinkRequest()), Read(reply: LinkReply(false, status: 1)), Read(), Write(PowerRequest()), Read(reply: Power(41)), Close()]);
        });
        var t = new PulsarTestTransport(steps); var r = Assert.Single(await t.Provider().PollAsync()); t.Complete();
        Assert.Equal(("pulsar:1b1c2b34", 41, true), (r.Key, r.Level ?? -1, r.Online));
    }

    [Theory]
    // Shipped receivers keep their exchange: no link question (the strict script has none).
    [InlineData(0x3554, 0xf527)]
    [InlineData(0x3554, 0xf58a)]
    [InlineData(0x1b1c, 0x2b2a)]
    [InlineData(0x373b, 0x1040)]
    public async Task ShippedReceiverIsNeverAskedTheLinkQuestion(int vid, int pid)
    {
        var control = Info(vid, pid); var steps = new List<HidReplayStep>();
        Poll(steps, [control], (v, sonix) => { if (v == vid && !sonix) Query(steps, control, Power(70)); });
        var t = new PulsarTestTransport(steps); Assert.Equal(70, Assert.Single(await t.Provider().PollAsync()).Level); t.Complete();
        Assert.Equal(PulsarQueryKind.Power, PulsarProvider.PowerKind((ushort)vid, (ushort)pid));
    }

    [Fact]
    public void LinkFrameAndAnswersMatchBatteryTraysCapturedBytes()
    {
        Assert.Equal(Convert.FromHexString("080300000000000000000000000000004A"), PulsarProvider.MakeLinkRequest());
        // oem_mouse.rs test frames for a VXE MAD R's 1K dongle: there, and switched off or on its cable.
        Assert.True(PulsarProvider.ParseLink(Convert.FromHexString("08030000000101A57C2D000000000000FA")));
        Assert.False(PulsarProvider.ParseLink(Convert.FromHexString("08030000000100A57C2D000000000000FB")));
        Assert.Null(PulsarProvider.ParseLink(LinkReply(true, status: 1)));
        Assert.Null(PulsarProvider.ParseLink(Packet(17, 8, 3, 0, 0, 0, 0, 1)));
        var badSum = LinkReply(true); badSum[16]++; Assert.Null(PulsarProvider.ParseLink(badSum));
        Assert.Null(PulsarProvider.ParseLink(Power(95)));
        Assert.Null(PulsarProvider.ParseLink(LinkReply(true).AsSpan(0, 16)));
    }

    [Theory]
    // Ids BatteryTray lists that stay out: the VGN F2 cable (VGN's notes say these mice report
    // nothing on the cable). The G-Wolves HTX Ultra cable 33E4:5618 used to be pinned here too
    // (gwolves.json reads it with the 8K page exchange); #842 reads it on its ff02:0002 control
    // collection only (PulsarProvider.ControlOnlyPids), pinned in OpenMouseCompxPortTests.
    [InlineData(0x3554, 0xfb57)]
    public async Task IdsLeftOutOnPurposeAreNeverOpened(int vid, int pid)
    {
        var steps = new List<HidReplayStep>(); Poll(steps, [Mouse(vid, pid), Info(vid, pid)]);
        var t = new PulsarTestTransport(steps); Assert.Empty(await t.Provider().PollAsync()); t.Complete();
    }
}
