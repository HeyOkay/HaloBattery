using System.Text;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers;
using HaloBattery.Core.Providers.Generic;
using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Core.Transport;
using Xunit;

namespace HaloBattery.Tests;

// #856: the ROCCAT Kone XP Air on its 2.4 GHz dongle 1E7D:2CB6. The collection layout is the reporter's
// own Diagnostics list (2CB6 if1 0001:0006, if2 FF03:FF00 / 0001:0080 / 000C:0001, and the docking
// station 2CB8 if0 FF01:0001 / if1 FF00:0001 / if2 FF02:0001). Replies are built from the field positions
// in konexp docs/PROTOCOL-XP-AIR.md (facts only), not captured bytes: the reporter's file has no reply.
public sealed class Device856RoccatKoneXpAirTests
{
    private const ushort Vid = 0x1e7d, Dongle = 0x2cb6, Dock = 0x2cb8;
    private const string Vendor = "2cb6-if2-ff03-ff00";
    // The mouse's serial number in the op-05 answer (bytes 5-12): never printed in Diagnostics.
    private static readonly byte[] Serial = Encoding.ASCII.GetBytes("SERIAL12");

    private sealed class Clock : IClock
    {
        public double Now { get; set; } = 1000;
        public List<double> Delays { get; } = [];
        /// <summary>False: delays are recorded but time stands still, so hold-bound tests use exact whole seconds.</summary>
        public bool Advance { get; set; } = true;
        public double UnixSeconds => Now;
        public ValueTask DelayAsync(TimeSpan delay, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested(); Delays.Add(Math.Round(delay.TotalMilliseconds));
            if (Advance) Now += delay.TotalSeconds;
            return ValueTask.CompletedTask;
        }
    }

    private sealed class Caps : IGenericHidReportCaps
    {
        public Dictionary<string, HidReportLengths> Lengths { get; } = new(StringComparer.Ordinal);
        public HidReportLengths? Get(byte[] path) => Lengths.GetValueOrDefault(Encoding.Latin1.GetString(path));
    }

    /// <summary>A feature-only collection: every SET_FEATURE is recorded; GET_FEATURE answers from a queue per
    /// (target, command, op) of the request it follows (empty once the queue is used up). Input/output I/O fails.</summary>
    private sealed class Device : IHidDevice
    {
        public Dictionary<(byte Target, byte Cmd, byte Op), Queue<byte[]>> Answers { get; } = [];
        public List<byte[]> Sent { get; } = [];
        public List<(byte ReportId, int Length)> Gets { get; } = [];
        public int Disposals { get; private set; }
        /// <summary>Runs on every GET_FEATURE (e.g. a slow device that moves the clock).</summary>
        public Action? OnGet { get; set; }
        public Device On(byte target, byte cmd, byte op, params byte[][] replies)
        {
            if (!Answers.TryGetValue((target, cmd, op), out var queue)) Answers[(target, cmd, op)] = queue = new();
            foreach (var reply in replies) queue.Enqueue(reply);
            return this;
        }
        public int SendFeatureReport(ReadOnlySpan<byte> report) { Sent.Add(report.ToArray()); return report.Length; }
        public byte[] GetFeatureReport(byte reportId, int length)
        {
            Gets.Add((reportId, length)); OnGet?.Invoke();
            if (Sent.Count == 0) return [];
            var last = Sent[^1];
            return Answers.TryGetValue((last[1], last[2], last[3]), out var queue) && queue.Count > 0 ? queue.Dequeue() : [];
        }
        public int Write(ReadOnlySpan<byte> report) => throw new InvalidOperationException("output report written");
        public byte[] Read(int length, int timeoutMilliseconds) => throw new InvalidOperationException("input report read");
        public void SetNonBlocking(bool nonBlocking) { }
        public byte[]? GetReportDescriptor(int maximumLength = 4096) => null;
        public HidReportLengths? GetReportLengths() => null;
        public void Dispose() => Disposals++;
    }

    private sealed class Hid : IHidTransport
    {
        public List<HidDeviceInfo> Infos { get; } = [];
        public Dictionary<string, Device> Devices { get; } = new(StringComparer.Ordinal);
        public List<string> Opened { get; } = [];
        public bool OpenFails { get; set; }
        public IReadOnlyList<HidDeviceInfo> Enumerate(ushort vendorId = 0, ushort productId = 0)
        { Assert.Equal(Vid, vendorId); return Infos.ToArray(); }
        public IHidDevice OpenPath(byte[] path)
        {
            string key = Encoding.Latin1.GetString(path); Opened.Add(key);
            if (OpenFails) throw new IOException("gone");
            return Devices.TryGetValue(key, out var device) ? device : throw new IOException("no fake device at " + key);
        }
    }

    private static HidDeviceInfo Info(string path, ushort pid, ushort page, ushort usage, int iface, string product) =>
        new(Encoding.Latin1.GetBytes(path), Vid, pid, null, 0, "ROCCAT", product, page, usage, iface);

    /// <summary>The reporter's full 2CB6 + 2CB8 layout, in their order.</summary>
    private static IEnumerable<HidDeviceInfo> ReporterLayout(string vendorPath = Vendor) =>
    [
        Info("2cb6-if1-0001-0006", Dongle, 0x0001, 0x0006, 1, "ROCCAT Kone XP Air Dongle"),
        Info(vendorPath, Dongle, 0xff03, 0xff00, 2, "ROCCAT Kone XP Air Dongle"),
        Info("2cb6-if2-0001-0080", Dongle, 0x0001, 0x0080, 2, "ROCCAT Kone XP Air Dongle"),
        Info("2cb6-if2-000c-0001", Dongle, 0x000c, 0x0001, 2, "ROCCAT Kone XP Air Dongle"),
        Info("2cb8-if0-ff01-0001", Dock, 0xff01, 0x0001, 0, "ROCCAT Kone XP Air Docking"),
        Info("2cb8-if1-ff00-0001", Dock, 0xff00, 0x0001, 1, "ROCCAT Kone XP Air Docking"),
        Info("2cb8-if2-ff02-0001", Dock, 0xff02, 0x0001, 2, "ROCCAT Kone XP Air Docking"),
    ];

    private static byte[] Frame(params byte[] head) { var r = new byte[30]; head.CopyTo(r, 0); return r; }
    private static byte[] Request(byte target, byte cmd, byte op) => Frame(0x06, target, cmd, op, 0x00);
    private static byte[] LinkStart(byte status = 0x08) => Frame(0x06, 0x00, 0x00, status, 0x00);
    private static byte[] LinkState(byte status = 0x08, byte linked = 0x01) =>
        Frame([0x06, 0x00, 0x00, status, 0x09, .. Serial, linked]);
    private static byte[] Battery(byte link, byte level, byte status = 0x08) =>
        Frame(0x06, 0x01, 0x44, status, 0x0f, 0x01, link, level);

    private static readonly byte[] AskLinkStart = Request(0, 0x00, 0x04), AskLinkState = Request(0, 0x00, 0x05), AskBattery = Request(1, 0x44, 0x07);

    /// <summary>A dongle whose link check answers busy once, then ok, then linked; the battery read answers once.</summary>
    private static Device Linked(byte[] battery) =>
        new Device().On(0, 0, 4, LinkStart(0x00), LinkStart()).On(0, 0, 5, LinkState()).On(1, 0x44, 7, battery);

    private static (Hid Hid, Clock Clock, RoccatKoneXpAirProvider Provider) Setup(Device? device = null, Caps? caps = null)
    {
        var hid = new Hid(); hid.Infos.AddRange(ReporterLayout());
        if (device is not null) hid.Devices[Vendor] = device;
        var clock = new Clock();
        return (hid, clock, new RoccatKoneXpAirProvider(hid, clock, caps));
    }

    [Fact]
    public async Task ReporterLayoutReadsEightyPercentWithTheLinkCheckFirstAndOnlyTheseFourReads()
    {
        var device = Linked(Battery(0x01, 80)); var (hid, clock, p) = Setup(device);
        var status = Assert.Single(await p.PollAsync());
        Assert.Equal(("roccat:kone-xp-air", "ROCCAT Kone XP Air", (int?)80, false, true, true), (status.Key, status.Name, status.Level, status.Charging, status.ChargingKnown, status.Online));
        Assert.Equal(("mouse", "2.4 GHz receiver", "roccat", false), (status.Kind, status.Via, status.Source, status.Asleep));
        // exactly: op 04 (busy), op 04 again, op 05, then the 44 read to the mouse; nothing else, never 4E
        Assert.Equal(new[] { AskLinkStart, AskLinkStart, AskLinkState, AskBattery }.Select(b => Convert.ToHexString(b)), device.Sent.Select(b => Convert.ToHexString(b)));
        Assert.Equal("060000040000000000000000000000000000000000000000000000000000", Convert.ToHexString(device.Sent[0]));
        Assert.Equal("060144070000000000000000000000000000000000000000000000000000", Convert.ToHexString(device.Sent[3]));
        Assert.DoesNotContain(device.Sent, s => s[2] == 0x4e);
        Assert.All(device.Gets, g => Assert.Equal(((byte)0x06, 30), g));
        Assert.Equal(new double[] { 90, 90, 50, 90, 90, 90, 90, 90 }, clock.Delays);
        // only the FF03:FF00 collection of the dongle is ever opened, once, and closed again
        Assert.Equal(new[] { Vendor }, hid.Opened); Assert.Equal(1, device.Disposals);
        Assert.Contains(p.Diagnostics, l => l.Contains("(busy)", StringComparison.Ordinal));
        Assert.Contains(p.Diagnostics, l => l.Contains("link op 05 #1: 06 00 00 08 09 (serial hidden) 01", StringComparison.Ordinal));
        Assert.Contains(p.Diagnostics, l => l.Contains("battery #1: 06 01 44 08 0f 01 01 50", StringComparison.Ordinal));
        Assert.DoesNotContain(p.Diagnostics, l => l.Contains("53 45 52", StringComparison.Ordinal) || l.Contains("SERIAL", StringComparison.Ordinal));
    }

    [Fact]
    public async Task OnTheCableTheMouseIsCharging()
    {
        var (_, _, p) = Setup(Linked(Battery(0x00, 90)));
        var status = Assert.Single(await p.PollAsync());
        Assert.Equal(((int?)90, true, true, true), (status.Level, status.Charging, status.ChargingKnown, status.Online));
    }

    [Theory]
    [InlineData(40)] [InlineData(10)] [InlineData(100)]
    public async Task TenPercentStepsAreShownAsTheyCome(int level)
    {
        var (_, _, p) = Setup(Linked(Battery(0x01, (byte)level)));
        Assert.Equal(level, Assert.Single(await p.PollAsync()).Level);
    }

    [Theory]
    [InlineData(0x08, 0x00)] [InlineData(0x0c, 0x01)] [InlineData(0x01, 0x01)]
    public async Task ADongleWhoseMouseIsNotLinkedGetsNothingSentToTheMouseAndShowsNoIcon(int status, int linked)
    {
        var device = new Device().On(0, 0, 4, LinkStart()).On(0, 0, 5, LinkState((byte)status, (byte)linked)).On(1, 0x44, 7, Battery(0x01, 80));
        var (_, _, p) = Setup(device);
        Assert.Empty(await p.PollAsync());
        Assert.Equal(new[] { AskLinkStart, AskLinkState }.Select(b => Convert.ToHexString(b)), device.Sent.Select(b => Convert.ToHexString(b)));
        Assert.DoesNotContain(device.Sent, s => s[1] == 0x01);
        Assert.Contains(p.Diagnostics, l => l.Contains(status == 0x0c ? "status 0c: the dongle refused (not linked yet)" : "not linked", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ALinkCheckThatStaysBusyIsAskedTwentyTimesAndNeverReachesTheMouse()
    {
        var device = new Device().On(0, 0, 4, Enumerable.Repeat(LinkStart(0x00), 30).ToArray());
        var (_, _, p) = Setup(device);
        Assert.Empty(await p.PollAsync());
        Assert.Equal(20, device.Sent.Count); Assert.All(device.Sent, s => Assert.Equal(AskLinkStart, s));
        Assert.Contains(p.Diagnostics, l => l.Contains("still busy after 20 tries", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ASlowBusyDongleStopsAtTheThreeSecondDeadline()
    {
        var device = new Device().On(0, 0, 4, Enumerable.Repeat(LinkStart(0x00), 30).ToArray());
        var (_, clock, p) = Setup(device); device.OnGet = () => clock.Now += 1;   // each GET takes a second
        Assert.Empty(await p.PollAsync());
        // 1.18 s, 2.32 s, then 3.46 s is past the 3 s deadline: three requests, not twenty
        Assert.Equal(3, device.Sent.Count);
        Assert.Contains(p.Diagnostics, l => l.Contains("link op 04: still busy after 3 s", StringComparison.Ordinal));
    }

    [Fact]
    public async Task StatusOcToTheBatteryReadKeepsTheLastLevelGreyed()
    {
        var device = Linked(Battery(0x01, 80)); var (_, _, p) = Setup(device);
        Assert.Equal(80, Assert.Single(await p.PollAsync()).Level);
        device.On(0, 0, 4, LinkStart()).On(0, 0, 5, LinkState()).On(1, 0x44, 7, Battery(0x00, 0x00, status: 0x0c));
        var held = Assert.Single(await p.PollAsync());
        Assert.Equal(("roccat:kone-xp-air", (int?)80, false, false, true, false), (held.Key, held.Level, held.Online, held.ChargingKnown, held.Asleep, held.Charging));
        Assert.Contains(p.Diagnostics, l => l.Contains("battery: status 0c: the dongle refused (not linked yet)", StringComparison.Ordinal));
    }

    [Fact]
    public async Task TheHeldLevelLastsThreeHundredSecondsThenTheIconGoes()
    {
        var (hid, clock, p) = Setup(Linked(Battery(0x01, 70))); clock.Advance = false;
        Assert.Equal(70, Assert.Single(await p.PollAsync()).Level);
        double readAt = clock.Now; hid.OpenFails = true;   // silent from now on, no delays
        clock.Now = readAt + 299; Assert.True(Assert.Single(await p.PollAsync()).Asleep);
        clock.Now = readAt + 300; Assert.Equal(70, Assert.Single(await p.PollAsync()).Level);
        clock.Now = readAt + 301; Assert.Empty(await p.PollAsync());
        clock.Now = readAt + 100; Assert.Empty(await p.PollAsync());   // dropped for good, not hidden
    }

    [Fact]
    public async Task UnpluggingTheDongleDropsTheHeldLevelAtOnce()
    {
        var (hid, _, p) = Setup(Linked(Battery(0x01, 60)));
        Assert.Equal(60, Assert.Single(await p.PollAsync()).Level);
        hid.Infos.RemoveAll(d => d.ProductId == Dongle);
        Assert.Empty(await p.PollAsync());
        hid.Infos.InsertRange(0, ReporterLayout().Where(d => d.ProductId == Dongle)); hid.OpenFails = true;
        Assert.Empty(await p.PollAsync());
    }

    [Fact]
    public async Task AnotherDonglePathDoesNotShowTheHeldLevel()
    {
        var (hid, _, p) = Setup(Linked(Battery(0x01, 60)));
        Assert.Equal(60, Assert.Single(await p.PollAsync()).Level);
        hid.Infos.Clear(); hid.Infos.AddRange(ReporterLayout("other-port-2cb6-if2-ff03-ff00")); hid.OpenFails = true;
        Assert.Empty(await p.PollAsync());
        Assert.Contains(p.Diagnostics, l => l.Contains("another dongle", StringComparison.Ordinal));
        Assert.Equal("other-port-2cb6-if2-ff03-ff00", hid.Opened[^1]);
    }

    // PR #939 review: byte 4 is the declared data length of a fixed 30-byte frame; bytes past it are the
    // dongle's leftovers. The reviewer's frame: an op-05 answer that declares no data but still has a
    // leftover 01 at byte 13 must not pass the link gate, and nothing may then go to the mouse.
    [Theory]
    [InlineData(0x00, 30, "op 05 declares 0 data bytes, 25 came back (needs 9): malformed")]
    [InlineData(0x08, 30, "op 05 declares 8 data bytes, 25 came back (needs 9): malformed")]
    [InlineData(0x0a, 14, "op 05 declares 10 data bytes, 9 came back (needs 9): malformed")]
    public async Task ALinkStateAnswerWhoseDeclaredDataDoesNotCoverByteThirteenIsNotLinkedAndTheMouseIsNeverAsked(int declared, int length, string line)
    {
        var state = Frame([0x06, 0x00, 0x00, 0x08, (byte)declared, .. Serial, 0x01])[..length];
        var device = new Device().On(0, 0, 4, LinkStart()).On(0, 0, 5, state).On(1, 0x44, 7, Battery(0x01, 80));
        var (_, _, p) = Setup(device);
        Assert.Empty(await p.PollAsync());
        Assert.Equal(new[] { AskLinkStart, AskLinkState }.Select(b => Convert.ToHexString(b)), device.Sent.Select(b => Convert.ToHexString(b)));
        Assert.Contains(p.Diagnostics, l => l.Contains(line, StringComparison.Ordinal));
    }

    [Fact]
    public void IsLinkedNeedsNineDeclaredDataBytesThatFitInTheReply()
    {
        Assert.True(RoccatKoneXpAirProvider.IsLinked(LinkState()));
        Assert.True(RoccatKoneXpAirProvider.IsLinked(LinkState()[..14]));                          // 9 declared, exactly 9 came back
        Assert.False(RoccatKoneXpAirProvider.IsLinked(Frame([0x06, 0x00, 0x00, 0x08, 0x00, .. Serial, 0x01])));   // the reviewer's frame
        Assert.False(RoccatKoneXpAirProvider.IsLinked(Frame([0x06, 0x00, 0x00, 0x08, 0x08, .. Serial, 0x01])));   // byte 13 just outside
        Assert.False(RoccatKoneXpAirProvider.IsLinked(Frame([0x06, 0x00, 0x00, 0x08, 0x0a, .. Serial, 0x01])[..14])); // declares more than came back
        Assert.False(RoccatKoneXpAirProvider.IsLinked(Frame([0x06, 0x00, 0x00, 0x08, 0x09, .. Serial, 0x00])));   // linked byte 00
    }

    // The reviewer's battery frame: 06 01 44 08 00 01 01 50 declares no data, so the 80 behind it is a
    // leftover. It is no fresh reading: the last real level stays greyed instead of a fresh 80 %.
    [Fact]
    public async Task ABatteryAnswerThatDeclaresNoDataIsNoFreshReadingAndKeepsTheLastLevelGreyed()
    {
        var device = Linked(Battery(0x01, 70)); var (_, _, p) = Setup(device);
        Assert.Equal(70, Assert.Single(await p.PollAsync()).Level);
        device.On(0, 0, 4, LinkStart()).On(0, 0, 5, LinkState()).On(1, 0x44, 7, Frame(0x06, 0x01, 0x44, 0x08, 0x00, 0x01, 0x01, 0x50));
        var held = Assert.Single(await p.PollAsync());
        Assert.Equal(((int?)70, false, true), (held.Level, held.Online, held.Asleep));
        Assert.Contains(p.Diagnostics, l => l.Contains("battery: declares 0 data bytes, 25 came back (needs 3): not a reading", StringComparison.Ordinal));
        Assert.Contains(p.Diagnostics, l => l.Contains("keeping 70 % greyed", StringComparison.Ordinal));
    }

    [Fact]
    public void ParseBatteryNeedsThreeDeclaredDataBytesThatFitInTheReply()
    {
        Assert.Equal((80, false), RoccatKoneXpAirProvider.ParseBattery(Frame(0x06, 0x01, 0x44, 0x08, 0x03, 0x01, 0x01, 0x50)));
        // a short GET that still holds the 3 bytes it declares is a reading
        Assert.Equal((80, false), RoccatKoneXpAirProvider.ParseBattery(new byte[] { 0x06, 0x01, 0x44, 0x08, 0x03, 0x01, 0x01, 0x50 }));
        Assert.Null(RoccatKoneXpAirProvider.ParseBattery(Frame(0x06, 0x01, 0x44, 0x08, 0x02, 0x01, 0x01, 0x50)));
        Assert.Null(RoccatKoneXpAirProvider.ParseBattery(Frame(0x06, 0x01, 0x44, 0x08, 0x00, 0x01, 0x01, 0x50)));
        Assert.Null(RoccatKoneXpAirProvider.ParseBattery(new byte[] { 0x06, 0x01, 0x44, 0x08, 0x11, 0x01, 0x01, 0x50 }));
    }

    // The owner's own replies from the #856 Diagnostics (test build 2, dongle and cable plugged in): the first
    // 16 bytes as printed there, the rest zero. Their declared lengths (op 04: 00, op 05: 09, 44: 11) cover
    // every field the reader takes, so the declared-length check keeps both readings at 60 %, charging.
    private static readonly byte[] OwnerBatteryTail = [0x11, 0x01, 0x00, 0x3c, 0x00, 0x00, 0x00, 0x00, 0x14, 0x32, 0x50, 0x14];

    [Fact]
    public async Task TheOwnersRepliesStillReadSixtyPercentChargingOnTheDongleAndTheCable()
    {
        var device = new Device().On(0, 0, 4, Frame(0x06, 0x00, 0x00, 0x08, 0x00))
            .On(0, 0, 5, Frame([0x06, 0x00, 0x00, 0x08, 0x09, .. Serial, 0x01, 0x00, 0x00]))
            .On(1, 0x44, 7, Frame([0x06, 0x01, 0x44, 0x08, .. OwnerBatteryTail]));
        var (hid, _, p) = Setup(device);
        hid.Infos.AddRange(CableLayout());
        hid.Devices[CableVendor] = new Device().On(0, 0x44, 7, Frame([0x06, 0x00, 0x44, 0x08, .. OwnerBatteryTail]));
        var statuses = await p.PollAsync();
        Assert.Equal(new[] { ("roccat:kone-xp-air", 60, true, true), ("roccat:kone-xp-air:cable", 60, true, true) },
            statuses.Select(s => (s.Key, s.Level.GetValueOrDefault(), s.Charging, s.Online)));
        Assert.Contains(p.Diagnostics, l => l.Contains("link op 04 #1: 06 00 00 08 00 (serial hidden) 00 00 00", StringComparison.Ordinal));
        Assert.Contains(p.Diagnostics, l => l.Contains("link op 05 #1: 06 00 00 08 09 (serial hidden) 01 00 00", StringComparison.Ordinal));
        Assert.Equal(2, p.Diagnostics.Count(l => l.Contains("battery #1: 06 0", StringComparison.Ordinal) && l.EndsWith("44 08 11 01 00 3c 00 00 00 00 14 32 50 14", StringComparison.Ordinal)));
    }

    // A stale or unexpected op-05-shaped answer (serial in bytes 5-12) to op 04: Diagnostics hide bytes 5-12 on
    // both link-check answers, so the serial is never printed.
    [Fact]
    public async Task AnOpFiveShapedAnswerToOpFourNeverPrintsTheSerial()
    {
        var device = new Device().On(0, 0, 4, LinkState()).On(0, 0, 5, LinkState()).On(1, 0x44, 7, Battery(0x01, 80));
        var (_, _, p) = Setup(device);
        Assert.Equal(80, Assert.Single(await p.PollAsync()).Level);
        Assert.Contains(p.Diagnostics, l => l.Contains("link op 04 #1: 06 00 00 08 09 (serial hidden) 01", StringComparison.Ordinal));
        Assert.DoesNotContain(p.Diagnostics, l => l.Contains("53 45 52", StringComparison.Ordinal) || l.Contains("SERIAL", StringComparison.Ordinal));
    }

    // #939 review: masking followed the request, so while the battery read was asked an op-05-shaped answer
    // (serial in bytes 5-12) was printed in full before Query rejected the wrong command/target. Now it follows the
    // reply: link check succeeds, the battery read is answered with a link-state frame, and no serial byte is logged.
    [Fact]
    public async Task ALinkStateAnswerToTheBatteryReadIsRejectedAndNeverPrintsTheSerial()
    {
        var device = new Device().On(0, 0, 4, LinkStart()).On(0, 0, 5, LinkState()).On(1, 0x44, 7, LinkState());
        var (_, _, p) = Setup(device);
        Assert.Empty(await p.PollAsync());
        Assert.Equal(new[] { AskLinkStart, AskLinkState, AskBattery }.Select(b => Convert.ToHexString(b)), device.Sent.Select(b => Convert.ToHexString(b)));
        Assert.Contains("  battery #1: 06 00 00 08 09 (serial hidden) 01 00 00", p.Diagnostics);
        Assert.Contains("  battery: not an answer to the battery read", p.Diagnostics);
        Assert.DoesNotContain(p.Diagnostics, l => l.Contains("53 45 52", StringComparison.Ordinal) || l.Contains("SERIAL", StringComparison.Ordinal));
    }

    // The same frame answering the cable's battery read (target 0, no link check before it).
    [Fact]
    public async Task ALinkStateAnswerToTheCablesBatteryReadNeverPrintsTheSerial()
    {
        var hid = new Hid(); hid.Infos.AddRange(CableLayout());
        hid.Devices[CableVendor] = new Device().On(0, 0x44, 7, LinkState());
        var p = new RoccatKoneXpAirProvider(hid, new Clock());
        Assert.Empty(await p.PollAsync());
        Assert.Contains("  battery #1: 06 00 00 08 09 (serial hidden) 01 00 00", p.Diagnostics);
        Assert.DoesNotContain(p.Diagnostics, l => l.Contains("53 45 52", StringComparison.Ordinal) || l.Contains("SERIAL", StringComparison.Ordinal));
    }

    // A real battery answer that declares only its 3 data bytes, with an earlier op-05 answer's serial still in the
    // buffer behind them (bytes 8-15): the reading counts, Diagnostics print only the declared bytes.
    [Fact]
    public async Task ABatteryAnswerPrintsOnlyItsDeclaredBytesAndHidesLeftoversBehindThem()
    {
        var device = Linked(Frame([0x06, 0x01, 0x44, 0x08, 0x03, 0x01, 0x01, 0x50, .. Serial]));
        var (_, _, p) = Setup(device);
        Assert.Equal(80, Assert.Single(await p.PollAsync()).Level);
        Assert.Contains("  battery #1: 06 01 44 08 03 01 01 50 (rest hidden)", p.Diagnostics);
        Assert.DoesNotContain(p.Diagnostics, l => l.Contains("53 45 52", StringComparison.Ordinal) || l.Contains("SERIAL", StringComparison.Ordinal));
    }

    [Fact]
    public void DiagnosticsMaskingFollowsTheReplyShape()
    {
        // battery-shaped: header + the declared data (here all 16 printed bytes), nothing hidden
        Assert.Equal("06 01 44 08 0f 01 01 50 00 00 00 00 00 00 00 00", RoccatKoneXpAirProvider.Shown(Battery(0x01, 80)));
        // battery-shaped, declares nothing: only the header
        Assert.Equal("06 01 44 08 00 (rest hidden)", RoccatKoneXpAirProvider.Shown(Frame(0x06, 0x01, 0x44, 0x08, 0x00, 0x53, 0x45, 0x52)));
        // link-state shaped (whatever was asked): bytes 5-12 hidden, byte 13 on shown
        Assert.Equal("06 00 00 08 09 (serial hidden) 01 00 00", RoccatKoneXpAirProvider.Shown(LinkState()));
        // another command with data: hidden too
        Assert.Equal("06 01 45 08 0f (serial hidden) 00 00 00", RoccatKoneXpAirProvider.Shown(Frame([0x06, 0x01, 0x45, 0x08, 0x0f, .. Serial])));
        // another report id with 44 at byte 2: not battery-shaped
        Assert.Equal("07 01 44 08 0f (serial hidden) 00 00 00", RoccatKoneXpAirProvider.Shown(Frame([0x07, 0x01, 0x44, 0x08, 0x0f, .. Serial])));
        Assert.Equal("06 00 00 08 09", RoccatKoneXpAirProvider.Shown([0x06, 0x00, 0x00, 0x08, 0x09]));
        Assert.Equal("(empty)", RoccatKoneXpAirProvider.Shown([]));
    }

    [Fact]
    public async Task AnOpFourAnswerThatDeclaresMoreDataThanCameBackStopsBeforeOpFive()
    {
        var device = new Device().On(0, 0, 4, Frame(0x06, 0x00, 0x00, 0x08, 0x1a)).On(0, 0, 5, LinkState()).On(1, 0x44, 7, Battery(0x01, 80));
        var (_, _, p) = Setup(device);
        Assert.Empty(await p.PollAsync());
        Assert.Equal(new[] { Convert.ToHexString(AskLinkStart) }, device.Sent.Select(b => Convert.ToHexString(b)));
        Assert.Contains(p.Diagnostics, l => l.Contains("link check: op 04 declares 26 data bytes, 25 came back: malformed", StringComparison.Ordinal));
    }

    // konexp (PROTOCOL-XP-AIR.md, battery section, from the mouse firmware): under 3100 mV the table gives 0 %,
    // before the rounding to 10 % steps. A declared, well-formed 0 is the near-empty step: shown as 0 %.
    [Fact]
    public async Task ZeroPercentIsTheNearEmptyStepAndIsShownOnTheDongleAndTheCable()
    {
        Assert.Equal((0, false), RoccatKoneXpAirProvider.ParseBattery(Battery(0x01, 0)));
        var (hid, _, p) = Setup(Linked(Battery(0x01, 0)));
        hid.Infos.AddRange(CableLayout());
        hid.Devices[CableVendor] = new Device().On(0, 0x44, 7, CableBattery(0x00, 0));
        var statuses = await p.PollAsync();
        Assert.Equal(new[] { ("roccat:kone-xp-air", (int?)0, false, true), ("roccat:kone-xp-air:cable", (int?)0, true, true) },
            statuses.Select(s => (s.Key, s.Level, s.Charging, s.Online)));
    }

    public static TheoryData<string, byte[]> Rejected => new()
    {
        { "level above 100", Battery(0x01, 101) },
        { "link byte 2", Battery(0x02, 80) },
        { "status 01", Battery(0x01, 80, status: 0x01) },
        { "status 0a", Battery(0x01, 80, status: 0x0a) },
        { "wrong command", Frame(0x06, 0x01, 0x45, 0x08, 0x0f, 0x01, 0x01, 80) },
        { "wrong target", Frame(0x06, 0x00, 0x44, 0x08, 0x0f, 0x01, 0x01, 80) },
        { "short reply", Battery(0x01, 80)[..7] },
        { "empty reply", [] },
        { "declares no data (reviewer's frame)", Frame(0x06, 0x01, 0x44, 0x08, 0x00, 0x01, 0x01, 0x50) },
        { "declares 2 data bytes", Frame(0x06, 0x01, 0x44, 0x08, 0x02, 0x01, 0x01, 0x50) },
        { "declares 17 data bytes, 3 came back", new byte[] { 0x06, 0x01, 0x44, 0x08, 0x11, 0x01, 0x01, 0x50 } },
    };

    [Theory]
    [MemberData(nameof(Rejected))]
    public async Task BatteryAnswersThatAreNotReadingsShowNoIcon(string why, byte[] reply)
    {
        var (_, _, p) = Setup(Linked(reply));
        Assert.True((await p.PollAsync()).Count == 0, why);
    }

    [Fact]
    public async Task WithoutTheVendorCollectionNothingIsOpened()
    {
        var hid = new Hid(); hid.Infos.AddRange(ReporterLayout().Where(d => d.UsagePage != 0xff03));
        var p = new RoccatKoneXpAirProvider(hid, new Clock());
        Assert.Empty(await p.PollAsync()); Assert.Empty(hid.Opened);
    }

    [Fact]
    public async Task TheVendorUsageOnInterfaceOneListedFirstIsNeverOpened()
    {
        var device = Linked(Battery(0x01, 80)); var (hid, _, p) = Setup(device);
        hid.Infos.Insert(0, Info("2cb6-if1-ff03-ff00", Dongle, 0xff03, 0xff00, 1, "ROCCAT Kone XP Air Dongle"));
        hid.Devices["2cb6-if1-ff03-ff00"] = Linked(Battery(0x01, 30));
        Assert.Equal(80, Assert.Single(await p.PollAsync()).Level);
        Assert.Equal(new[] { Vendor }, hid.Opened);
    }

    [Fact]
    public async Task AnotherUsageOnTheVendorPageListedFirstIsNeverOpened()
    {
        var device = Linked(Battery(0x01, 80)); var (hid, _, p) = Setup(device);
        hid.Infos.Insert(0, Info("2cb6-if2-ff03-0001", Dongle, 0xff03, 0x0001, 2, "ROCCAT Kone XP Air Dongle"));
        hid.Devices["2cb6-if2-ff03-0001"] = Linked(Battery(0x01, 30));
        Assert.Equal(80, Assert.Single(await p.PollAsync()).Level);
        Assert.Equal(new[] { Vendor }, hid.Opened);
    }

    [Theory]
    [InlineData(30, true)] [InlineData(64, false)] [InlineData(0, false)]
    public async Task TheFeatureReportMustBeThirtyBytesWhenWindowsKnowsIt(int feature, bool opened)
    {
        var caps = new Caps(); caps.Lengths[Vendor] = new HidReportLengths(64, 30, feature);
        var (hid, _, p) = Setup(Linked(Battery(0x01, 80)), caps);
        Assert.Equal(opened ? 1 : 0, (await p.PollAsync()).Count);
        Assert.Equal(opened ? new[] { Vendor } : [], hid.Opened);
    }

    [Fact]
    public async Task OpenAndIoFailuresGiveNoIconAndNoException()
    {
        var (hid, _, p) = Setup(); hid.OpenFails = true;
        Assert.Empty(await p.PollAsync());
        Assert.Contains(p.Diagnostics, l => l.Contains("open: gone", StringComparison.Ordinal));
    }

    // #856 second Diagnostics: the mouse on its cable 1E7D:2CB2, with no dongle or dock plugged in. The layout
    // is the reporter's (if1 0001:0006, if2 0001:0080 / 000C:0001 / FF03:FF00); the reply is built from
    // konexp's field positions: target 0 on the cable, byte 6 = 0 on the cable, byte 7 the level.
    private const ushort Cable = 0x2cb2;
    private const string CableVendor = "2cb2-if2-ff03-ff00";
    private static IEnumerable<HidDeviceInfo> CableLayout() =>
    [
        Info("2cb2-if1-0001-0006", Cable, 0x0001, 0x0006, 1, "Kone XP Air"),
        Info("2cb2-if2-0001-0080", Cable, 0x0001, 0x0080, 2, "Kone XP Air"),
        Info("2cb2-if2-000c-0001", Cable, 0x000c, 0x0001, 2, "Kone XP Air"),
        Info(CableVendor, Cable, 0xff03, 0xff00, 2, "Kone XP Air"),
    ];
    private static byte[] CableBattery(byte link, byte level, byte status = 0x08, byte target = 0x00) =>
        Frame(0x06, target, 0x44, status, 0x0f, 0x01, link, level);
    private static readonly byte[] AskCableBattery = Request(0, 0x44, 0x07);

    [Fact]
    public async Task OnItsCableTheMouseIsAskedOnceAtTargetZeroWithoutALinkCheckAndShowsChargingOnItsOwnIcon()
    {
        var hid = new Hid(); hid.Infos.AddRange(CableLayout());
        var cable = new Device().On(0, 0x44, 7, CableBattery(0x00, 90)); hid.Devices[CableVendor] = cable;
        var p = new RoccatKoneXpAirProvider(hid, new Clock());
        var status = Assert.Single(await p.PollAsync());
        Assert.Equal(("roccat:kone-xp-air:cable", "ROCCAT Kone XP Air (wired)", (int?)90, true, true, true),
            (status.Key, status.Name, status.Level, status.Charging, status.ChargingKnown, status.Online));
        Assert.Equal(("mouse", "USB cable", "roccat"), (status.Kind, status.Via, status.Source));
        Assert.Equal(new[] { Convert.ToHexString(AskCableBattery) }, cable.Sent.Select(b => Convert.ToHexString(b)));
        Assert.Equal(new[] { CableVendor }, hid.Opened); Assert.Equal(1, cable.Disposals);
        Assert.Contains(p.Diagnostics, l => l.Contains("battery #1: 06 00 44 08 0f 01 00 5a", StringComparison.Ordinal));
    }

    [Fact]
    public void TheCableReadingMustEchoTargetZero()
    {
        Assert.Equal((90, true), RoccatKoneXpAirProvider.ParseBattery(CableBattery(0x00, 90), 0x00));
        Assert.Null(RoccatKoneXpAirProvider.ParseBattery(CableBattery(0x00, 90, target: 0x01), 0x00));
        Assert.Null(RoccatKoneXpAirProvider.ParseBattery(CableBattery(0x00, 90), 0x01));
    }

    [Fact]
    public async Task CableAndDongleTogetherKeepTheirOwnIcons()
    {
        var (hid, _, p) = Setup(Linked(Battery(0x01, 80)));
        hid.Infos.AddRange(CableLayout());
        hid.Devices[CableVendor] = new Device().On(0, 0x44, 7, CableBattery(0x00, 90));
        var statuses = await p.PollAsync();
        Assert.Equal(new[] { ("roccat:kone-xp-air", 80, false), ("roccat:kone-xp-air:cable", 90, true) },
            statuses.Select(s => (s.Key, s.Level.GetValueOrDefault(), s.Charging)));
    }

    [Theory]
    [InlineData("refused", 0x00, 90, 0x0c, 0x00)]
    [InlineData("another target", 0x00, 90, 0x08, 0x01)]
    [InlineData("link byte 2", 0x02, 90, 0x08, 0x00)]
    public async Task ACableAnswerThatIsNotAReadingShowsNoIcon(string why, byte link, byte level, byte status, byte target)
    {
        var hid = new Hid(); hid.Infos.AddRange(CableLayout());
        hid.Devices[CableVendor] = new Device().On(0, 0x44, 7, CableBattery(link, level, status, target));
        var p = new RoccatKoneXpAirProvider(hid, new Clock());
        Assert.True((await p.PollAsync()).Count == 0, why);
    }

    [Fact]
    public void TheReaderSharesTheRoccatToggleAndIsAdmittedRightAfterTheSynMaxAirReader()
    {
        var providers = ProviderRegistry.Create(hid: new Hid());
        int first = providers.ToList().FindIndex(x => x is RoccatProvider);
        Assert.IsType<RoccatKoneXpAirProvider>(providers[first + 1]);
        Assert.Equal("roccat", providers[first + 1].Name);
        Assert.Equal(new[] { "roccat", "roccat", "roccat" }, providers.Select(x => x.Name).Where(n => n == "roccat"));
    }
}
