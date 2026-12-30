using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Core.Transport;
using HaloBattery.Tests.Golden;
using Xunit;
using static HaloBattery.Tests.KeyboardTransactionsWire;

namespace HaloBattery.Tests;

// #970: Rapoo VT1 Pro on its 2.4 GHz receiver (24AE:1230, 'Rapoo Gaming Device'). The reporter's
// HID list, in its order: if0 0001:0002, then on if1 FF00:000E, FF00:0002 twice, 0001:0006,
// FF0B:0104, 000C:0001, 0001:0080. youmikk/X-Battery rapoo_vt3pro.rs @ a6396a81 (GPL-3.0, facts
// only) gives the lengths of that layout (FF00:0002 7/7/0 for the BB status, a second FF00:0002
// 10/10/0, FF00:000E 32/32/0, FF0B:0104 61/61/61) and a live passive capture on 1230:
// bb b0 51 d6 06 01 5b = 91 %, on battery. Halo only listens; it sends nothing to this receiver.
public sealed class Device970RapooVt1ProTests
{
    private static byte[] Hex(string text) => Convert.FromHexString(text.Replace(" ", ""));
    private const string Captured = "bb b0 51 d6 06 01 5b";

    private static HidDeviceInfo Rapoo(string path, int iface, int page, int usage, int pid = 0x1230) =>
        Info(0x24ae, pid, path, page, usage, iface, "Rapoo Gaming Device");
    private static readonly HidDeviceInfo Mouse = Rapoo("mouse", 0, 0x0001, 0x0002);
    private static readonly HidDeviceInfo Command = Rapoo("command", 1, 0xff00, 0x000e);
    // The near miss is listed before the status collection on purpose.
    private static readonly HidDeviceInfo Transition = Rapoo("transition", 1, 0xff00, 0x0002);
    private static readonly HidDeviceInfo Status = Rapoo("status", 1, 0xff00, 0x0002);
    private static readonly HidDeviceInfo Keyboard = Rapoo("keyboard", 1, 0x0001, 0x0006);
    private static readonly HidDeviceInfo Firmware = Rapoo("firmware", 1, 0xff0b, 0x0104);
    private static readonly HidDeviceInfo Consumer = Rapoo("consumer", 1, 0x000c, 0x0001);
    private static readonly HidDeviceInfo SystemControl = Rapoo("system", 1, 0x0001, 0x0080);
    private static HidReplayStep ReporterList() => Enum(0x24ae, Mouse, Command, Transition, Status, Keyboard, Firmware, Consumer, SystemControl);

    private static void SetReporterLengths(KeyboardTransactionsTransport t)
    {
        t.Caps.Set(Command, 32, 32, 0); t.Caps.Set(Transition, 10, 10, 0); t.Caps.Set(Status, 7, 7, 0); t.Caps.Set(Firmware, 61, 61, 61);
    }

    private static void Window(List<HidReplayStep> s, HidDeviceInfo d, int reads, string? frame = null)
    {
        s.Add(Open(d));
        for (int i = 0; i < reads; i++) s.Add(Read(64, 250, frame is not null && i == 0 ? Hex(frame) : []));
        s.Add(Close());
    }

    // Only listening: no Write, SendFeatureReport or GetFeatureReport step anywhere in the script,
    // and the strict replay fails on any call the script doesn't hold.
    private static void ListenOnly(List<HidReplayStep> s) =>
        Assert.All(s, step => Assert.Contains(step.Operation, new[] { HidReplayOperation.Enumerate, HidReplayOperation.OpenPath, HidReplayOperation.Read, HidReplayOperation.Close }));

    [Fact]
    public async Task ReporterLayoutReadsTheCapturedStatusOnlyFromTheSevenByteCollection()
    {
        var s = new List<HidReplayStep> { ReporterList() };
        Window(s, Status, 1, Captured);
        ListenOnly(s);
        var t = new KeyboardTransactionsTransport(s); SetReporterLengths(t);
        var p = new RapooProvider(t, t.Clock, t.Caps);
        var r = Assert.Single(await p.PollAsync());
        Assert.Equal(("rapoo:1230", "Rapoo VT1 Pro", (int?)91, false, true, "mouse"), (r.Key, r.Name, r.Level, r.Charging, r.Online, r.Kind));
        t.Complete();
        // FF00:000E and FF0B:0104 are not even looked up, let alone opened
        Assert.Equal(["transition", "status"], t.Caps.Calls.Select(System.Text.Encoding.UTF8.GetString).Distinct());
        Assert.Contains("[Rapoo] pid=1230 'Rapoo VT1 Pro' 'Rapoo Gaming Device'", p.Diagnostics);
        Assert.Contains("  listening on iface=1 ff00:0002 input=7", p.Diagnostics);
    }

    [Theory]
    [InlineData("bb b0 51 d6 06 02 5b", 91, true)]    // the capture with state 2: charging
    [InlineData("bb b0 51 d6 06 01 64", 100, false)]
    public async Task StateByteGivesCharging(string frame, int level, bool charging)
    {
        var s = new List<HidReplayStep> { ReporterList() };
        Window(s, Status, 1, frame);
        var t = new KeyboardTransactionsTransport(s); SetReporterLengths(t);
        var r = Assert.Single(await new RapooProvider(t, t.Clock, t.Caps).PollAsync());
        Assert.Equal(("rapoo:1230", (int?)level, charging, true), (r.Key, r.Level, r.Charging, r.Online));
        t.Complete();
    }

    [Theory]
    [InlineData("bb b0 51 d6 06 02 7f")]   // 7F while charging: not a level
    [InlineData("bb b0 51 d6 06 00 5b")]   // state 0 (transition)
    [InlineData("bb b0 51 d6 06 01 65")]   // 101
    public async Task FrameThatIsNotAReadingShowsNothing(string frame)
    {
        var s = new List<HidReplayStep> { ReporterList(), Open(Status) };
        for (int i = 0; i < 12; i++) s.Add(Read(64, 250, Hex(frame)));
        s.Add(Close());
        ListenOnly(s);
        var t = new KeyboardTransactionsTransport(s); SetReporterLengths(t);
        Assert.Empty(await new RapooProvider(t, t.Clock, t.Caps).PollAsync());
        t.Complete();
    }

    // Lengths unknown (Windows' metadata lookup failed): both FF00:0002 paths are listened every
    // poll, so the 10-byte one enumerated first can't keep the status collection out of a quiet poll.
    [Fact]
    public async Task UnknownLengthsListenOnBothFf000002PathsInEveryPoll()
    {
        var s = new List<HidReplayStep> { ReporterList() };
        Window(s, Transition, 12); Window(s, Status, 4);
        s.Add(ReporterList());
        Window(s, Transition, 12); Window(s, Status, 1, Captured);
        ListenOnly(s);
        var t = new KeyboardTransactionsTransport(s);
        var p = new RapooProvider(t, t.Clock, t.Caps);
        Assert.Empty(await p.PollAsync());
        var r = Assert.Single(await p.PollAsync());
        Assert.Equal(("rapoo:1230", "Rapoo VT1 Pro", (int?)91, false, true), (r.Key, r.Name, r.Level, r.Charging, r.Online));
        Assert.Contains("  listening on iface=1 ff00:0002 input=unknown", p.Diagnostics);
        t.Complete();
    }

    [Fact]
    public async Task ChosenStatusPathIsListenedFirstInTheNextPoll()
    {
        var s = new List<HidReplayStep> { ReporterList() };
        Window(s, Transition, 12); Window(s, Status, 1, Captured);
        s.Add(ReporterList());
        Window(s, Status, 1, "bb b0 51 d6 06 01 5a");
        var t = new KeyboardTransactionsTransport(s);
        var p = new RapooProvider(t, t.Clock, t.Caps);
        Assert.Equal(91, Assert.Single(await p.PollAsync()).Level);
        Assert.Equal(90, Assert.Single(await p.PollAsync()).Level);
        t.Complete();
    }

    // WinLand lists 4430 as the VT1 Pro's cable, with no capture: it is not read.
    [Fact]
    public async Task CableIdWithoutACaptureIsNotListened()
    {
        var t = new KeyboardTransactionsTransport([Enum(0x24ae, Rapoo("cable", 1, 0xff00, 0x0002, pid: 0x4430))]);
        Assert.Empty(await new RapooProvider(t, t.Clock, t.Caps).PollAsync());
        Assert.False(RapooProvider.Pids.ContainsKey(0x4430));
        t.Complete();
    }

    [Fact]
    public void LegacyCandidatesKeepOnlyFf000002AndPreferTheSevenByteInput()
    {
        HidDeviceInfo[] all = [Mouse, Command, Transition, Status, Keyboard, Firmware, Consumer, SystemControl];
        int? Known(HidDeviceInfo d) => d.Path.SequenceEqual(Status.Path) ? 7 : d.Path.SequenceEqual(Transition.Path) ? 10 : null;
        Assert.Equal([Status], RapooProvider.LegacyBbCandidates(all, Known));
        Assert.Equal([Transition, Status], RapooProvider.LegacyBbCandidates(all));
        Assert.Equal([Transition, Status], RapooProvider.LegacyBbCandidates(all, _ => null));
        Assert.Equal([Transition, Status], RapooProvider.LegacyBbCandidates(all, d => d.Path.SequenceEqual(Transition.Path) ? 10 : 32));
    }
}
