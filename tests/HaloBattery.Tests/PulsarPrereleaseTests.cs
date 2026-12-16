using System.Text;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers.Generic;
using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Core.Providers.Vendors.Pulsar;
using HaloBattery.Core.Transport;
using Xunit;

namespace HaloBattery.Tests;

// Ports of the Python pre-release (761a1f2a) tests for providers/pulsar.py and
// providers/atk_bitmouse.py whose polls the golden corpus does not replay:
// tests/test_pulsar_660_charging.py (#660/#694), the ME5 Pro tests of test_pulsar.py
// (#607/#651), the LED 8K Dongle tests of test_pulsar_models.py (#660), the ZeroReadTest
// class of test_atk_extra.py (#575) and test_device_671_atk_nk_8k_nano.py (#671), plus
// the AGENTS.md edge cases (truncated and garbage replies, levels 0/100/out of range,
// unknown charging, a device that vanishes mid-poll).
public sealed class PulsarPrereleaseTests
{
    /// <summary>A fake USB tree: every collection answers what its fake device scripts for each
    /// frame written to it; replies are read one by one after that write.</summary>
    private sealed class Bus : IHidTransport, IGenericHidReportCaps, IClock
    {
        public readonly List<HidDeviceInfo> Infos = [];
        public readonly Dictionary<string, Func<byte[], IEnumerable<byte[]>>> Answers = new(StringComparer.Ordinal);
        public readonly List<(string Path, byte[] Frame)> Sent = [];
        public readonly HashSet<string> VanishOnOpen = new(StringComparer.Ordinal);
        public int? OutputLength;
        public double Mono = 100, Now = 1000;
        public double? Awake = 5000;
        public double UnixSeconds => Now;
        public ValueTask DelayAsync(TimeSpan delay, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
        public HidReportLengths? Get(byte[] path) => OutputLength is int length ? new(length, length, 0) : null;
        public PulsarProvider Provider() => new(this, this, this, false, () => Mono, () => Awake);
        public IReadOnlyList<HidDeviceInfo> Enumerate(ushort vendorId = 0, ushort productId = 0) => Infos.Where(d => d.VendorId == vendorId).ToArray();
        public IHidDevice OpenPath(byte[] path)
        {
            string key = Encoding.ASCII.GetString(path);
            if (VanishOnOpen.Contains(key) || !Infos.Any(d => d.Path.SequenceEqual(path))) throw new IOException("device gone");
            return new Device(this, key);
        }
        public void Replies(HidDeviceInfo info, params byte[][] replies)
        { var left = new Queue<byte[]>(replies); Answers[Encoding.ASCII.GetString(info.Path)] = _ => { var all = left.ToArray(); left.Clear(); return all; }; }
        public IEnumerable<byte[]> SentTo(HidDeviceInfo info) => Sent.Where(s => s.Path == Encoding.ASCII.GetString(info.Path)).Select(s => s.Frame);
        private sealed class Device(Bus bus, string path) : IHidDevice
        {
            private readonly Queue<byte[]> pending = new();
            public int Write(ReadOnlySpan<byte> report)
            {
                byte[] frame = report.ToArray(); bus.Sent.Add((path, frame));
                if (bus.Answers.TryGetValue(path, out var answer)) foreach (var reply in answer(frame)) if (reply.Length > 0) pending.Enqueue(reply);
                return frame.Length;
            }
            public byte[] Read(int length, int timeoutMilliseconds)
            {
                if (pending.TryDequeue(out var reply)) return reply;
                bus.Mono += timeoutMilliseconds / 1000.0; return [];
            }
            public int SendFeatureReport(ReadOnlySpan<byte> report) => throw new InvalidOperationException("no feature exchange in these scenarios");
            public byte[] GetFeatureReport(byte reportId, int length) => throw new InvalidOperationException("no feature exchange in these scenarios");
            public void SetNonBlocking(bool nonBlocking) => throw new InvalidOperationException();
            public byte[]? GetReportDescriptor(int maximumLength = 4096) => throw new InvalidOperationException();
            public HidReportLengths? GetReportLengths() => throw new InvalidOperationException();
            public void Dispose() { }
        }
    }

    private static HidDeviceInfo Info(int vid, int pid, int col = 5, int iface = 1, int page = 0xff02, int usage = 2) =>
        new(Encoding.ASCII.GetBytes($@"\\?\hid#vid_{vid:x4}&pid_{pid:x4}#col{col:00}"), (ushort)vid, (ushort)pid, null, 0, null, null, (ushort)page, (ushort)usage, iface);
    // test_pulsar_660_charging.py power()/model() and test_pulsar.py reply(): report 8, command,
    // level in byte 6, flag in byte 7, millivolts big-endian in 8-9, checksum 0x55 minus the sum.
    private static byte[] Frame(int command, int b5, int b6, int b7, int b8 = 0, int b9 = 0)
    {
        var frame = new byte[17]; frame[0] = 8; frame[1] = (byte)command; frame[5] = (byte)b5; frame[6] = (byte)b6; frame[7] = (byte)b7; frame[8] = (byte)b8; frame[9] = (byte)b9;
        frame[16] = (byte)((0x55 - frame[..16].Sum(b => b)) & 255); return frame;
    }
    private static byte[] Power(int level, bool charging = false, int mv = 3800) => Frame(4, 2, level, charging ? 1 : 0, mv >> 8, mv & 255);
    private static byte[] Reply(int level, int power = 0, int mv = 0) => Frame(4, 0, level, power, mv >> 8, mv & 255);
    private static byte[] ModelReply(int mid) => Frame(0x10, 3, 87, mid);

    // ---------------------------------------------------------------- #660 / #694

    /// <summary>test_pulsar_660_charging.py Bus: the LED 8K Dongle (3710:5502) and, when plugged,
    /// the mouse on its cable (3710:3524), each answering its script by command byte.</summary>
    private sealed class Pulsar660
    {
        public readonly Bus Bus = new() { OutputLength = 17 };
        public readonly Dictionary<int, Dictionary<byte, byte[]>> Answers = new() { [0x5502] = new() { [0x10] = ModelReply(27) }, [0x3524] = new() { [0x10] = ModelReply(27) } };
        public readonly Dictionary<int, bool> Present = new() { [0x5502] = true, [0x3524] = false };
        public readonly PulsarProvider Provider;
        public Pulsar660() => Provider = Bus.Provider();
        public double T { get => Bus.Awake!.Value; set => Bus.Awake = value; }
        public async Task<DeviceStatus> Poll()
        {
            Bus.Infos.Clear(); Bus.Answers.Clear();
            foreach (var (pid, here) in Present)
            {
                if (!here) continue;
                var info = Info(0x3710, pid); Bus.Infos.Add(info);
                Bus.Answers[Encoding.ASCII.GetString(info.Path)] = frame => Answers.GetValueOrDefault(pid)?.GetValueOrDefault(frame[1]) is { } answer ? [answer] : [];
            }
            var found = (await Provider.PollAsync()).Where(d => d.Key.StartsWith("pulsar:3710", StringComparison.Ordinal)).ToArray();
            return Assert.Single(found);
        }
        public bool Asked(int pid, byte command) => Bus.Sent.Any(s => s.Path.Contains($"pid_{pid:x4}", StringComparison.Ordinal) && s.Frame[1] == command);
    }

    [Fact]
    public async Task LedDongleOnBatteryShowsTheVoltageLevelNotTheByte()
    {
        var p = new Pulsar660(); p.Answers[0x5502][4] = Power(95, false, 4052);
        Assert.Equal(88, (await p.Poll()).Level); var again = await p.Poll(); Assert.Equal((88, false), (again.Level, again.Charging));
    }

    [Fact]
    public async Task OnBatteryTheLevelFallsOnePointPerTenSecondsAndNeverClimbs()
    {
        var p = new Pulsar660(); p.Answers[0x5502][4] = Power(95, false, 4052); Assert.Equal(88, (await p.Poll()).Level);
        p.Answers[0x5502][4] = Power(90, false, 4020); p.T += 10; Assert.Equal(87, (await p.Poll()).Level);   // voltage level 80
        p.T += 30; Assert.Equal(84, (await p.Poll()).Level);
        p.Answers[0x5502][4] = Power(95, false, 4052); p.T += 60; Assert.Equal(84, (await p.Poll()).Level);
    }

    [Fact]
    public async Task TheByteAtZeroAndAtFifteen()
    {
        var p = new Pulsar660(); p.Answers[0x5502][4] = Power(20, false, 3620); Assert.Equal(22, (await p.Poll()).Level);
        p.Answers[0x5502][4] = Power(15, false, 3620); Assert.Equal(15, (await p.Poll()).Level);   // once per discharge
        p.Answers[0x5502][4] = Power(0, false, 3400); Assert.Equal(0, (await p.Poll()).Level);
    }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task OtherPulsarDonglesKeepTheRawByte(bool charging)
    {
        var p = new Pulsar660(); p.Present[0x5502] = false; p.Present[0x5406] = true;
        p.Answers[0x5406] = new() { [4] = charging ? Power(90, true, 4060) : Power(95, false, 4052), [0x10] = ModelReply(26) };
        Assert.Equal(charging ? 90 : 95, (await p.Poll()).Level);
    }

    [Fact]
    public async Task PowerBankChargeStartsFromTheLevelOnBattery()
    {
        var p = new Pulsar660(); p.Answers[0x5502][4] = Power(65, false, 3956); var d = await p.Poll(); Assert.Equal((64, false), (d.Level, d.Charging));
        p.T += 30; p.Answers[0x5502][4] = Power(90, true, 4060); d = await p.Poll(); Assert.Equal(("pulsar:37105502", 64, true), (d.Key, d.Level.GetValueOrDefault(), d.Charging));
        p.T += 30; Assert.Equal(67, (await p.Poll()).Level);   // three 10-second ticks, voltage level far above
    }

    [Fact]
    public async Task UnpluggedItCarriesOnFromTheChargeAndFallsToTheVoltageLevel()
    {
        var p = new Pulsar660(); p.Answers[0x5502][4] = Power(65, false, 3956); await p.Poll();
        p.T += 30; p.Answers[0x5502][4] = Power(90, true, 4060); await p.Poll();
        p.T += 30; Assert.Equal(67, (await p.Poll()).Level);
        p.Answers[0x5502][4] = Power(65, false, 3952);   // voltage level 63
        Assert.Equal(67, (await p.Poll()).Level); Assert.False((await p.Poll()).Charging);
        p.T += 40; Assert.Equal(63, (await p.Poll()).Level);
    }

    [Fact]
    public async Task TheCableReadsTheMouseUnderTheDongleKey()
    {
        var p = new Pulsar660(); p.Answers[0x5502][4] = Power(65, false, 3956);
        Assert.Equal("Pulsar X2 CrazyLight Medium (2.4 GHz)", (await p.Poll()).Name);
        p.T += 40; p.Present[0x3524] = true; p.Answers[0x5502][4] = []; p.Answers[0x3524][4] = Power(88, true, 4100);
        var d = await p.Poll();
        Assert.Equal(("pulsar:37105502", "Pulsar X2 CrazyLight Medium (wired)", (int?)64, true, true), (d.Key, d.Name, d.Level, d.Charging, d.Online));
        Assert.True(p.Asked(0x3524, 4)); Assert.Equal("pulsar:37105502", p.Provider.LegacyKeyAliases["pulsar:37103524"]);
        p.T += 20; Assert.Equal(66, (await p.Poll()).Level);
        p.Present[0x3524] = false; p.Answers[0x5502][4] = Power(70, false, 3964);   // voltage level 66
        p.T += 60; d = await p.Poll(); Assert.Equal(("Pulsar X2 CrazyLight Medium (2.4 GHz)", (int?)66, false), (d.Name, d.Level, d.Charging));
    }

    [Fact]
    public async Task ALongSilentGapWithTheReceiverAttachedRestartsTheLevel()
    {
        var p = new Pulsar660(); p.Answers[0x5502][4] = Power(65, false, 3956); Assert.Equal(64, (await p.Poll()).Level);
        p.Answers[0x5502][4] = []; p.T += 60; var grey = await p.Poll(); Assert.False(grey.Online); Assert.True(grey.Asleep); Assert.Equal(64, grey.Level);
        p.T += PulsarLevels.PulsarAnchorSeconds; p.Answers[0x5502][4] = Power(95, false, 4052);
        var d = await p.Poll(); Assert.Equal((88, false, true), (d.Level.GetValueOrDefault(), d.Charging, d.Online));
        p.T += 10; p.Answers[0x5502][4] = Power(90, false, 4020); Assert.Equal(87, (await p.Poll()).Level);
    }

    [Fact]
    public async Task AShorterSilenceKeepsTheFallingLevel()
    {
        var p = new Pulsar660(); p.Answers[0x5502][4] = Power(65, false, 3956); Assert.Equal(64, (await p.Poll()).Level);
        p.Answers[0x5502][4] = []; p.T += 600; await p.Poll();
        p.Answers[0x5502][4] = Power(95, false, 4052); p.T += 10; Assert.Equal(64, (await p.Poll()).Level);   // within 30 minutes: it only falls
    }

    [Fact]
    public async Task ChargingProgressesWhenTheCableAndTheDongleBothAnswer()
    {
        var p = new Pulsar660(); p.Answers[0x5502][4] = Power(65, false, 3956); Assert.Equal(64, (await p.Poll()).Level);
        p.T += 40; p.Present[0x3524] = true; p.Answers[0x3524][4] = Power(88, true, 4100);
        var d = await p.Poll(); Assert.Equal((64, true), (d.Level.GetValueOrDefault(), d.Charging));
        Assert.Contains("    already read on its cable this poll; not used", p.Provider.Diagnostics);
        p.T += 20; Assert.Equal(66, (await p.Poll()).Level); Assert.True((await p.Poll()).Charging);
        p.T += 30; Assert.Equal(69, (await p.Poll()).Level);
    }

    [Fact]
    public async Task StartedOnTheChargerShowsChargingWithoutALevel()
    {
        var p = new Pulsar660(); p.Present[0x3524] = true; p.Answers[0x3524][4] = Power(99, true, 4150);
        var d = await p.Poll();
        Assert.Equal(("pulsar:37105502", (int?)null, true, true, "state.cable"), (d.Key, d.Level, d.Charging, d.Online, d.UiMessage));
        Assert.Equal(PulsarProvider.CableText, d.Approx);
        p.T += 600; Assert.Null((await p.Poll()).Level);   // still nothing to start from
        p.Present[0x3524] = false; p.Answers[0x5502][4] = Power(90, false, 4056); p.T += 60;
        d = await p.Poll(); Assert.Equal((89, false), (d.Level.GetValueOrDefault(), d.Charging));
        p.Present[0x3524] = true; p.T += 30; d = await p.Poll(); Assert.Equal((89, true), (d.Level.GetValueOrDefault(), d.Charging));
    }

    [Fact]
    public async Task AChargingMouseThatFallsAsleepKeepsNoLevel()
    {
        var p = new Pulsar660(); p.Answers[0x5502][4] = Power(99, true, 4150); Assert.Null((await p.Poll()).Level);
        p.Answers[0x5502][4] = [];
        var d = await p.Poll(); Assert.Equal(((int?)null, false, false), (d.Level, d.Charging, d.Online)); Assert.True(d.Asleep);
        Assert.Contains(p.Provider.Diagnostics, line => line.Contains("keeping no level", StringComparison.Ordinal));
    }

    [Fact]
    public async Task SilenceWhileChargingIsNotCountedAsCharge()
    {
        var p = new Pulsar660(); p.Answers[0x5502][4] = Power(65, false, 3956); await p.Poll();
        p.T += 30; p.Answers[0x5502][4] = Power(90, true, 4060); Assert.Equal(64, (await p.Poll()).Level);
        p.Answers[0x5502][4] = []; p.T += 600; Assert.False((await p.Poll()).Online);
        p.Answers[0x5502][4] = Power(90, true, 4060); p.T += 5; Assert.Equal(64, (await p.Poll()).Level);   // the 10 silent minutes did not add 60 points
        p.T += 10; Assert.Equal(65, (await p.Poll()).Level);
    }

    [Fact]
    public async Task FromEightyFivePercentOnePointAMinute()
    {
        var p = new Pulsar660(); p.Answers[0x5502][4] = Power(85, false, 4040); await p.Poll();
        p.T += 30; p.Answers[0x5502][4] = Power(99, true, 4100); Assert.Equal(85, (await p.Poll()).Level);   // voltage level 98
        p.T += 10; Assert.Equal(86, (await p.Poll()).Level); p.T += 59; Assert.Equal(86, (await p.Poll()).Level); p.T += 1; Assert.Equal(87, (await p.Poll()).Level);
    }

    [Fact]
    public async Task WithoutAnAwakeClockTheSmoothedIdsShowTheSingleReportEstimate()
    {
        // providers/pulsar.py _pulsar_level: me5_awake_seconds() None drops the trackers.
        var p = new Pulsar660(); p.Bus.Awake = null; p.Answers[0x5502][4] = Power(95, false, 4052); Assert.Equal(95, (await p.Poll()).Level);
        p.Answers[0x5502][4] = Power(96, true, 4201); Assert.Equal(99, (await p.Poll()).Level);
    }

    [Theory]
    [InlineData(new byte[] { 8, 4, 0 })]                                                   // truncated
    [InlineData(new byte[] { 8, 4, 0, 0, 0, 2, 101, 0, 0x0e, 0xdc, 0, 0, 0, 0, 0, 0, 0xf8 })]   // level above 100, valid checksum
    [InlineData(new byte[] { 8, 4, 0, 0, 0, 2, 40, 0, 0x0e, 0xdc, 0, 0, 0, 0, 0, 0, 0x00 })]    // wrong checksum
    [InlineData(new byte[] { 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff })]
    public async Task TruncatedOrGarbageRepliesNeverReachTheSmoothedLevel(byte[] reply)
    {
        var bus = new Bus { OutputLength = 17 }; var dongle = Info(0x3710, 0x5502); bus.Infos.Add(dongle); bus.Answers[Encoding.ASCII.GetString(dongle.Path)] = _ => [reply];
        var provider = bus.Provider(); Assert.Empty(await provider.PollAsync());
        var trackers = provider.SnapshotState().Trackers!; Assert.Empty(trackers.Anchors); Assert.Empty(trackers.Charges); Assert.Empty(trackers.Batteries);
        Assert.Contains("  no power reply (events and short frames are ignored)", provider.Diagnostics);
    }

    [Fact]
    public async Task TheCableVanishingMidPollLeavesTheDongleKeyGreyed()
    {
        var p = new Pulsar660(); p.Answers[0x5502][4] = Power(65, false, 3956); await p.Poll();
        p.T += 30; p.Present[0x3524] = true; p.Answers[0x5502][4] = []; p.Answers[0x3524][4] = Power(88, true, 4100); Assert.True((await p.Poll()).Charging);
        // the cable is still enumerated but its handle can no longer be opened
        p.Bus.VanishOnOpen.Add(@"\\?\hid#vid_3710&pid_3524#col05");
        var d = await p.Poll(); Assert.Equal(("pulsar:37105502", false, false, true), (d.Key, d.Online, d.Charging, d.Asleep));
        Assert.Contains(p.Provider.Diagnostics, line => line.StartsWith("  open: ", StringComparison.Ordinal));
    }

    [Fact]
    public void PulsarLevelHelpersFollowAppJs()
    {
        // test_pulsar_660_charging.py PulsarChargeStartTest and PulsarVoltageLevelTest.
        Assert.Null(PulsarLevels.PulsarChargeStart(null, 90, 1000));
        Assert.Equal(64, PulsarLevels.PulsarChargeStart((1000, 64), 90, 1030));
        Assert.Equal(81, PulsarLevels.PulsarChargeStart((1000, 64), 90, 1600));
        Assert.Equal(64, PulsarLevels.PulsarChargeStart((1000, 64), 70, 1600));
        Assert.Equal(56, PulsarLevels.PulsarChargeStart((1000, 64), 10, 1600));
        Assert.Null(PulsarLevels.PulsarChargeStart((1000, 64), 90, 1000 + 1801));
        Assert.Null(PulsarLevels.PulsarChargeStart((1000, 64), 90, 999));
        foreach (var (mv, expected) in new[] { (3000, 1), (3050, 1), (3480, 10), (3540, 16), (3600, 20), (3700, 28), (3956, 64), (3960, 65), (4040, 85), (4052, 88), (4056, 89), (4110, 100), (4200, 100) })
            Assert.Equal(expected, PulsarLevels.PulsarVoltageLevel(mv));
        Assert.Equal(99, PulsarLevels.PulsarVoltageLevel(4200, true));
    }

    // ---------------------------------------------------------------- #607 / #651 ME5 Pro

    // test_pulsar.py SHAPE: the R1 Pro Max family's eight collections, ff02:0002 as col05.
    private static readonly (int Iface, int Page, int Usage)[] Shape = [(0, 1, 6), (1, 0xff05, 0), (1, 0xff03, 0), (1, 12, 1), (1, 1, 0x80), (1, 0xff02, 2), (1, 0xff04, 2), (2, 1, 2)];
    private static HidDeviceInfo[] Plug(Bus bus, int vid, int pid, params byte[][] replies)
    {
        var infos = Shape.Select((s, i) => Info(vid, pid, i, s.Iface, s.Page, s.Usage)).ToArray(); bus.Infos.AddRange(infos);
        bus.Replies(infos[5], replies); return infos;
    }

    // ---------------------------------------------------------------- #526 GravaStar Mercury X Pro

    [Fact]
    public async Task TheMercuryXProReceiverIsReadOnTheControlCollection()
    {
        // #526: 3554:f54b, the 4K dongle. The owner confirmed level and charging against
        // GravaStar's software with the same report-8 query.
        var bus = new Bus { OutputLength = 17 }; var infos = Plug(bus, 0x3554, 0xf54b, Reply(64, 0, 3950));
        var d = Assert.Single(await bus.Provider().PollAsync());
        Assert.Equal(("pulsar:3554f54b", "GravaStar Mercury X Pro (4K receiver)", "mouse", (int?)64, false), (d.Key, d.Name, d.Kind, d.Level, d.Charging));
        Assert.Single(bus.Sent); Assert.Single(bus.SentTo(infos[5]));
    }

    [Fact]
    public async Task TheMercuryXProOnItsCableKeepsTheReceiversIcon()
    {
        // #526: 3554:f549 is the same mouse on its cable; it shows under the receiver's key,
        // charging, and the receiver's own reply is not shown next to it.
        var bus = new Bus { OutputLength = 17 };
        Plug(bus, 0x3554, 0xf54b, Reply(90, 0, 4100)); Plug(bus, 0x3554, 0xf549, Reply(91, 1, 4150));
        var provider = bus.Provider(); var d = Assert.Single(await provider.PollAsync());
        Assert.Equal(("pulsar:3554f54b", "GravaStar Mercury X Pro (wired)", (int?)91, true), (d.Key, d.Name, d.Level, d.Charging));
        Assert.Equal("pulsar:3554f54b", provider.LegacyKeyAliases["pulsar:3554f549"]);
    }

    // ---------------------------------------------------------------- #761 ARDOR GAMING Impact PRO

    [Fact]
    public async Task TheArdorImpactProOnItsCableKeepsTheReceiversIconLiveAndCharging()
    {
        // #761: with the cable in, the mouse is 3554:f59a ("2.4G Dual Mode Mouse") and its
        // F53C receiver stops answering. The reporter's test build 1 showed the receiver's last
        // level greyed ("asleep"); the cable's own reading now takes the receiver's icon.
        var bus = new Bus { OutputLength = 17 };
        var receiver = Plug(bus, 0x3554, 0xf53c, Reply(93, 0, 4110));
        var provider = bus.Provider();
        var first = Assert.Single(await provider.PollAsync());
        Assert.Equal(("pulsar:3554f53c", "Compx 2.4 GHz mouse", (int?)93, false), (first.Key, first.Name, first.Level, first.Charging));

        bus.Replies(receiver[5]); var cable = Plug(bus, 0x3554, 0xf59a, Reply(94, 1, 4150));
        var onCable = Assert.Single(await provider.PollAsync());
        Assert.Equal(("pulsar:3554f53c", "Compx 2.4 GHz mouse (wired)", (int?)94, true, true), (onCable.Key, onCable.Name, onCable.Level, onCable.Charging, onCable.Online));
        Assert.Equal("pulsar:3554f53c", provider.LegacyKeyAliases["pulsar:3554f59a"]);

        bus.Infos.RemoveAll(i => i.ProductId == 0xf59a); bus.Replies(receiver[5], Reply(92, 0, 4100));
        var back = Assert.Single(await provider.PollAsync());
        Assert.Equal(("pulsar:3554f53c", "Compx 2.4 GHz mouse", (int?)92, false, true), (back.Key, back.Name, back.Level, back.Charging, back.Online));
        Assert.Single(bus.SentTo(cable[5]));
    }

    // #824 review: F53C names no brand, so it may serve another mouse that answers the CompX query
    // too. The F59A cable takes its icon only on the observed handoff (the receiver answered, then
    // the cable appeared as it went silent); otherwise both keep their own rows.
    private static async Task<Dictionary<string, DeviceStatus>> Rows(PulsarProvider provider) =>
        (await provider.PollAsync()).ToDictionary(s => s.Key, StringComparer.Ordinal);
    private static (string, int?, bool, bool) Row(DeviceStatus s) => (s.Name, s.Level, s.Charging, s.Online);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AnImpactProCablePluggedInNextToAnAnsweringF53cMouseKeepsItsOwnRow(bool cableListedFirst)
    {
        var bus = new Bus { OutputLength = 17 };
        var receiver = Plug(bus, 0x3554, 0xf53c, Reply(60, 0, 3900));
        var provider = bus.Provider();
        Assert.Equal(("Compx 2.4 GHz mouse", (int?)60, false, true), Row(Assert.Single(await provider.PollAsync())));

        // The other mouse on F53C keeps answering while the Impact PRO is plugged into F59A.
        var cable = Plug(bus, 0x3554, 0xf59a, Reply(94, 1, 4150)); bus.Replies(receiver[5], Reply(61, 0, 3910));
        if (cableListedFirst) { bus.Infos.RemoveAll(i => i.ProductId == 0xf53c); bus.Infos.AddRange(receiver); }
        var both = await Rows(provider);
        Assert.Equal(2, both.Count);
        Assert.Equal(("Compx 2.4 GHz mouse", (int?)61, false, true), Row(both["pulsar:3554f53c"]));
        Assert.Equal(("Compx 2.4 GHz mouse (wired)", (int?)94, true, true), Row(both["pulsar:3554f59a"]));
        Assert.False(provider.LegacyKeyAliases.ContainsKey("pulsar:3554f59a"));

        // The next poll: the F53C row keeps updating from its own mouse.
        bus.Replies(receiver[5], Reply(58, 0, 3880)); bus.Replies(cable[5], Reply(95, 1, 4160));
        both = await Rows(provider);
        Assert.Equal(("Compx 2.4 GHz mouse", (int?)58, false, true), Row(both["pulsar:3554f53c"]));
        Assert.Equal(("Compx 2.4 GHz mouse (wired)", (int?)95, true, true), Row(both["pulsar:3554f59a"]));

        // One missed F53C reply does not fold the cable that was there while F53C answered.
        bus.Replies(receiver[5]); bus.Replies(cable[5], Reply(96, 1, 4170));
        both = await Rows(provider);
        Assert.Equal(("Compx 2.4 GHz mouse", (int?)58, false, false), Row(both["pulsar:3554f53c"]));
        Assert.Equal(("Compx 2.4 GHz mouse (wired)", (int?)96, true, true), Row(both["pulsar:3554f59a"]));
        Assert.False(provider.LegacyKeyAliases.ContainsKey("pulsar:3554f59a"));
    }

    [Fact]
    public async Task AnImpactProCableFirstThenAnF53cMouseWakingGiveTwoRows()
    {
        // The other order: the cable is in and F53C is silent when Halo starts, so there is no handoff
        // to see; the cable keeps its own row, and the F53C mouse gets its own once it answers.
        var bus = new Bus { OutputLength = 17 };
        var receiver = Plug(bus, 0x3554, 0xf53c); var cable = Plug(bus, 0x3554, 0xf59a, Reply(94, 1, 4150));
        var provider = bus.Provider();
        var first = Assert.Single(await provider.PollAsync());
        Assert.Equal(("pulsar:3554f59a", "Compx 2.4 GHz mouse (wired)", (int?)94, true), (first.Key, first.Name, first.Level, first.Charging));

        bus.Replies(receiver[5], Reply(60, 0, 3900)); bus.Replies(cable[5], Reply(95, 1, 4160));
        var both = await Rows(provider);
        Assert.Equal(("Compx 2.4 GHz mouse", (int?)60, false, true), Row(both["pulsar:3554f53c"]));
        Assert.Equal(("Compx 2.4 GHz mouse (wired)", (int?)95, true, true), Row(both["pulsar:3554f59a"]));

        bus.Replies(receiver[5], Reply(59, 0, 3890)); bus.Replies(cable[5], Reply(96, 1, 4170));
        both = await Rows(provider);
        Assert.Equal(("Compx 2.4 GHz mouse", (int?)59, false, true), Row(both["pulsar:3554f53c"]));
        Assert.Equal(("Compx 2.4 GHz mouse (wired)", (int?)96, true, true), Row(both["pulsar:3554f59a"]));
    }

    [Fact]
    public async Task AnF53cMouseAnsweringNextToAHandedOffCableSplitsTheRowsForGood()
    {
        // #761 handoff first, then F53C answers next to the cable: that receiver serves a mouse of its
        // own, so the rows split and the F53C row never shows the cable's level again.
        var bus = new Bus { OutputLength = 17 };
        var receiver = Plug(bus, 0x3554, 0xf53c, Reply(93, 0, 4110)); var provider = bus.Provider();
        Assert.Single(await provider.PollAsync());
        bus.Replies(receiver[5]); var cable = Plug(bus, 0x3554, 0xf59a, Reply(94, 1, 4150));
        var folded = Assert.Single(await provider.PollAsync());
        Assert.Equal(("pulsar:3554f53c", (int?)94, true), (folded.Key, folded.Level, folded.Charging));

        bus.Replies(receiver[5], Reply(60, 0, 3900)); bus.Replies(cable[5], Reply(95, 1, 4160));
        var both = await Rows(provider);
        Assert.Equal(("Compx 2.4 GHz mouse", (int?)60, false, true), Row(both["pulsar:3554f53c"]));
        Assert.Equal(("Compx 2.4 GHz mouse (wired)", (int?)95, true, true), Row(both["pulsar:3554f59a"]));
        Assert.False(provider.LegacyKeyAliases.ContainsKey("pulsar:3554f59a"));

        bus.Replies(receiver[5]); bus.Replies(cable[5], Reply(96, 1, 4170));
        both = await Rows(provider);
        Assert.Equal(("Compx 2.4 GHz mouse", (int?)60, false, false), Row(both["pulsar:3554f53c"]));
        Assert.Equal(("Compx 2.4 GHz mouse (wired)", (int?)96, true, true), Row(both["pulsar:3554f59a"]));
    }

    [Theory]
    [InlineData(1, true)]    // the cable appears in the poll F53C went silent (#761)
    [InlineData(2, true)]    // or in the next one
    [InlineData(3, false)]   // later: F53C's mouse was already asleep, so the cable is not known to be it
    public async Task AnImpactProCableTakesTheF53cIconOnlyRightAfterTheReceiverWentSilent(int pollsLater, bool shared)
    {
        var bus = new Bus { OutputLength = 17 };
        var receiver = Plug(bus, 0x3554, 0xf53c, Reply(93, 0, 4110)); var provider = bus.Provider();
        Assert.Single(await provider.PollAsync());
        for (int i = 1; i < pollsLater; i++) { bus.Replies(receiver[5]); Assert.False(Assert.Single(await provider.PollAsync()).Online); }
        bus.Replies(receiver[5]); Plug(bus, 0x3554, 0xf59a, Reply(94, 1, 4150));
        var rows = await Rows(provider);
        if (shared)
        {
            var one = Assert.Single(rows.Values);
            Assert.Equal(("pulsar:3554f53c", "Compx 2.4 GHz mouse (wired)", (int?)94, true, true), (one.Key, one.Name, one.Level, one.Charging, one.Online));
            Assert.Equal("pulsar:3554f53c", provider.LegacyKeyAliases["pulsar:3554f59a"]);
        }
        else
        {
            Assert.Equal(("Compx 2.4 GHz mouse", (int?)93, false, false), Row(rows["pulsar:3554f53c"]));
            Assert.Equal(("Compx 2.4 GHz mouse (wired)", (int?)94, true, true), Row(rows["pulsar:3554f59a"]));
        }
    }

    [Fact]
    public async Task TwoImpactProCablesAppearingAtOnceTakeNoReceiverIcon()
    {
        // Which of two new F59A cables left the receiver can't be told, so neither takes its icon.
        var bus = new Bus { OutputLength = 17 };
        var receiver = Plug(bus, 0x3554, 0xf53c, Reply(93, 0, 4110)); var provider = bus.Provider();
        Assert.Single(await provider.PollAsync());
        bus.Replies(receiver[5]); var cable = Plug(bus, 0x3554, 0xf59a, Reply(94, 1, 4150));
        bus.Infos.Add(Info(0x3554, 0xf59a, 15));
        var rows = await Rows(provider);
        Assert.Equal(("Compx 2.4 GHz mouse", (int?)93, false, false), Row(rows["pulsar:3554f53c"]));
        Assert.Equal(("Compx 2.4 GHz mouse (wired)", (int?)94, true, true), Row(rows["pulsar:3554f59a"]));
        Assert.Single(bus.SentTo(cable[5]));

        // Decided at the cable's first answer: the second cable leaving does not fold it later.
        bus.Infos.RemoveAll(i => i.ProductId == 0xf59a && i.Path.SequenceEqual(Info(0x3554, 0xf59a, 15).Path));
        bus.Replies(receiver[5]); bus.Replies(cable[5], Reply(95, 1, 4160));
        rows = await Rows(provider);
        Assert.Equal(("Compx 2.4 GHz mouse", (int?)93, false, false), Row(rows["pulsar:3554f53c"]));
        Assert.Equal(("Compx 2.4 GHz mouse (wired)", (int?)95, true, true), Row(rows["pulsar:3554f59a"]));
    }

    [Theory]
    [InlineData(false)]   // the second cable listed last: the one that took the icon is the one read
    [InlineData(true)]    // listed first: the second cable is the one read
    public async Task ASecondImpactProCableAfterTheHandoffTakesTheCableOffTheF53cIcon(bool secondListedFirst)
    {
        // Review round 2 on #824: the #761 handoff, then a second F59A cable is plugged in while F53C
        // stays silent. Which of the two is F53C's mouse can't be told, so no cable reading sits on the
        // F53C key any more, whichever cable is read.
        var bus = new Bus { OutputLength = 17 };
        var receiver = Plug(bus, 0x3554, 0xf53c, Reply(93, 0, 4110)); var provider = bus.Provider();
        Assert.Single(await provider.PollAsync());
        bus.Replies(receiver[5]); var cable = Plug(bus, 0x3554, 0xf59a, Reply(94, 1, 4150));
        var folded = Assert.Single(await provider.PollAsync());
        Assert.Equal(("pulsar:3554f53c", (int?)94, true), (folded.Key, folded.Level, folded.Charging));

        var second = Info(0x3554, 0xf59a, 15);
        if (secondListedFirst) bus.Infos.Insert(0, second); else bus.Infos.Add(second);
        bus.Replies(receiver[5]); bus.Replies(cable[5], Reply(95, 1, 4160)); bus.Replies(second, Reply(40, 1, 3800));
        var split = Assert.Single(await provider.PollAsync());
        Assert.Equal(("pulsar:3554f59a", "Compx 2.4 GHz mouse (wired)", secondListedFirst ? 40 : 95, true, true),
            (split.Key, split.Name, split.Level ?? -1, split.Charging, split.Online));
        Assert.False(provider.LegacyKeyAliases.ContainsKey("pulsar:3554f59a"));

        // The second cable unplugged: the first one stays off the F53C icon while it stays plugged in.
        bus.Infos.Remove(second); bus.Replies(receiver[5]); bus.Replies(cable[5], Reply(96, 1, 4170));
        var alone = Assert.Single(await provider.PollAsync());
        Assert.Equal(("pulsar:3554f59a", (int?)96, true, true), (alone.Key, alone.Level, alone.Charging, alone.Online));
        Assert.False(provider.LegacyKeyAliases.ContainsKey("pulsar:3554f59a"));

        // F53C's own mouse answering gets the F53C row; the cable keeps its own.
        bus.Replies(receiver[5], Reply(60, 0, 3900)); bus.Replies(cable[5], Reply(97, 1, 4180));
        var both = await Rows(provider);
        Assert.Equal(2, both.Count);
        Assert.Equal(("Compx 2.4 GHz mouse", (int?)60, false, true), Row(both["pulsar:3554f53c"]));
        Assert.Equal(("Compx 2.4 GHz mouse (wired)", (int?)97, true, true), Row(both["pulsar:3554f59a"]));
    }

    [Fact]
    public async Task TheOtherOfTwoImpactProCablesStaysOffTheF53cIconWhenTheReadOneLeaves()
    {
        // Two F59A cables appear as F53C goes silent; only the first listed is read. When it is unplugged
        // in the next poll, the other one is still one of the two, not a new cable inside the window.
        var bus = new Bus { OutputLength = 17 };
        var receiver = Plug(bus, 0x3554, 0xf53c, Reply(93, 0, 4110)); var provider = bus.Provider();
        Assert.Single(await provider.PollAsync());
        bus.Replies(receiver[5]); var cable = Plug(bus, 0x3554, 0xf59a, Reply(94, 1, 4150));
        var second = Info(0x3554, 0xf59a, 15); bus.Infos.Add(second);
        var rows = await Rows(provider);
        Assert.Equal(("Compx 2.4 GHz mouse (wired)", (int?)94, true, true), Row(rows["pulsar:3554f59a"]));
        Assert.Empty(bus.SentTo(second));

        bus.Infos.RemoveAll(i => i.ProductId == 0xf59a && !i.Path.SequenceEqual(second.Path));
        bus.Replies(receiver[5]); bus.Replies(second, Reply(40, 1, 3800));
        rows = await Rows(provider);
        Assert.Equal(2, rows.Count);
        Assert.Equal(("Compx 2.4 GHz mouse", (int?)93, false, false), Row(rows["pulsar:3554f53c"]));
        Assert.Equal(("Compx 2.4 GHz mouse (wired)", (int?)40, true, true), Row(rows["pulsar:3554f59a"]));
        Assert.False(provider.LegacyKeyAliases.ContainsKey("pulsar:3554f59a"));
    }

    [Fact]
    public async Task AnF53cReceiverOnAnotherPathIsNotTheOneTheCableLeft()
    {
        // The receiver's last answer counts only on the same HID path. Moved to another port and
        // silent, it gives no handoff, and it ends a handoff already made.
        var bus = new Bus { OutputLength = 17 };
        var receiver = Plug(bus, 0x3554, 0xf53c, Reply(93, 0, 4110)); var provider = bus.Provider();
        Assert.Single(await provider.PollAsync());
        bus.Infos.RemoveAll(i => i.ProductId == 0xf53c); bus.Infos.Add(Info(0x3554, 0xf53c, 25));
        var cable = Plug(bus, 0x3554, 0xf59a, Reply(94, 1, 4150));
        var rows = await Rows(provider);
        Assert.Equal(("Compx 2.4 GHz mouse", (int?)93, false, false), Row(rows["pulsar:3554f53c"]));
        Assert.Equal(("Compx 2.4 GHz mouse (wired)", (int?)94, true, true), Row(rows["pulsar:3554f59a"]));

        // A fresh provider: the #761 handoff, then the receiver moves while the cable is in.
        bus = new Bus { OutputLength = 17 };
        receiver = Plug(bus, 0x3554, 0xf53c, Reply(93, 0, 4110)); provider = bus.Provider();
        Assert.Single(await provider.PollAsync());
        bus.Replies(receiver[5]); cable = Plug(bus, 0x3554, 0xf59a, Reply(94, 1, 4150));
        Assert.Equal("pulsar:3554f53c", Assert.Single(await provider.PollAsync()).Key);
        bus.Infos.RemoveAll(i => i.ProductId == 0xf53c); bus.Infos.Add(Info(0x3554, 0xf53c, 25)); bus.Replies(cable[5], Reply(95, 1, 4160));
        var moved = Assert.Single(await provider.PollAsync());
        Assert.Equal(("pulsar:3554f59a", "Compx 2.4 GHz mouse (wired)", (int?)95, true, true), (moved.Key, moved.Name, moved.Level, moved.Charging, moved.Online));
    }


    [Fact]
    public async Task Me5ReceiverSkipsTheEchoAndANonBooleanFlag()
    {
        // ferloom/Wireless-Device-Battery-Monitor PR #703 capture, after the echoed request.
        var captured = Convert.FromHexString("08 04 00 00 00 02 1e 00 0e 88 00 00 00 00 00 00 93".Replace(" ", "", StringComparison.Ordinal));
        var echo = Convert.FromHexString("0804000000000000000000000000000049");
        var bus = new Bus { OutputLength = 17 }; var infos = Plug(bus, 0x3554, 0xf5bc, echo, Reply(70, 2, 3900), captured);
        var provider = bus.Provider(); var d = Assert.Single(await provider.PollAsync());
        Assert.Equal(("pulsar:3554f5bc", "Dark Project ME5 Pro (8K receiver)", "mouse", (int?)30, false), (d.Key, d.Name, d.Kind, d.Level, d.Charging));
        Assert.Contains("  HID 30%, 3720 mV, displayed 30%", provider.Diagnostics); Assert.Single(bus.Sent); Assert.Single(bus.SentTo(infos[5]));
    }

    [Fact]
    public async Task Me5AcceptsARealEmptyBattery()
    {
        var bus = new Bus { OutputLength = 17 }; Plug(bus, 0x3554, 0xf5bc, Reply(0, 0, 3500));
        var d = Assert.Single(await bus.Provider().PollAsync()); Assert.Equal((0, false, true), (d.Level.GetValueOrDefault(-1), d.Charging, d.Online));
    }

    [Fact]
    public async Task Me5UsesTheVoltageWhileCharging()
    {
        var bus = new Bus(); Plug(bus, 0x3554, 0xfb2d, Convert.FromHexString("08 04 00 00 00 02 5f 01 10 69 00 00 00 00 00 00 6e".Replace(" ", "", StringComparison.Ordinal)));
        var provider = bus.Provider(); var d = Assert.Single(await provider.PollAsync());
        Assert.Equal(("pulsar:3554f5bc", (int?)99, true), (d.Key, d.Level, d.Charging)); Assert.Contains("  HID 95%, 4201 mV, displayed 99%", provider.Diagnostics);
        Assert.Equal("pulsar:3554f5bc", provider.LegacyKeyAliases["pulsar:3554fb2d"]);
    }

    [Theory]
    [InlineData(10, false, null, 10)] [InlineData(45, false, 0, 45)] [InlineData(70, true, 65535, 70)]
    [InlineData(40, false, 2499, 40)] [InlineData(40, false, 4501, 40)]
    [InlineData(5, false, 3000, 5)] [InlineData(30, false, 3720, 30)] [InlineData(94, false, 4020, 94)]
    [InlineData(95, false, 4110, 95)] [InlineData(100, false, 4200, 100)]
    [InlineData(40, true, 4000, 40)] [InlineData(94, true, 4110, 94)]
    [InlineData(95, true, 3900, 95)] [InlineData(95, true, 4088, 96)] [InlineData(95, true, 4201, 99)]
    [InlineData(100, true, 0, 99)] [InlineData(100, true, 4109, 99)] [InlineData(100, true, 4110, 100)]
    public void Me5VoltageBoundaries(int raw, bool charging, int? mv, int expected) => Assert.Equal(expected, PulsarLevels.Me5DisplayLevel(raw, charging, mv));

    [Theory]
    [InlineData(1, 0xff06, 17)] [InlineData(2, 0xff02, 17)] [InlineData(1, 0xff02, 49)]
    public async Task Me5UsesOnlyItsControlCollection(int iface, int page, int size)
    {
        var bus = new Bus { OutputLength = size }; var info = Info(0x3554, 0xf5bc, 0, iface, page, 2); bus.Infos.Add(info); bus.Replies(info, Reply(50, 0, 3900));
        Assert.Empty(await bus.Provider().PollAsync()); Assert.Empty(bus.Sent);
    }

    [Fact]
    public async Task Me5CableAndReceiverShareOneIcon()
    {
        // USB capture on the owner's ME5 Pro: 95 %, charging, 4088 mV.
        var wired = Convert.FromHexString("08 04 00 00 00 02 5f 01 0f f8 00 00 00 00 00 00 e0".Replace(" ", "", StringComparison.Ordinal));
        var bus = new Bus(); var receiver = Plug(bus, 0x3554, 0xf5bc, Reply(25, 0, 3658)); var cable = Plug(bus, 0x3554, 0xfb2d, wired);
        var provider = bus.Provider(); const string key = "pulsar:3554f5bc";
        var d = Assert.Single(await provider.PollAsync());
        Assert.Equal((key, "Dark Project ME5 Pro (wired)", (int?)96, true, true), (d.Key, d.Name, d.Level, d.Charging, d.Online));
        Assert.Contains("  HID 95%, 4088 mV, displayed 96%", provider.Diagnostics); Assert.Single(bus.SentTo(cable[5]));
        bus.Infos.RemoveAll(i => receiver.Contains(i));   // a silent cable poll keeps the last sample offline
        d = Assert.Single(await provider.PollAsync()); Assert.Equal((key, (int?)96, false, false), (d.Key, d.Level, d.Charging, d.Online));
        bus.Infos.Clear(); bus.Infos.AddRange(receiver);   // cable unplugged, receiver still asleep
        d = Assert.Single(await provider.PollAsync()); Assert.Equal((key, "Dark Project ME5 Pro (8K receiver)", (int?)96, false, false), (d.Key, d.Name, d.Level, d.Charging, d.Online));
        bus.Infos.AddRange(cable);   // replugged, but charging has not been reported again
        d = Assert.Single(await provider.PollAsync()); Assert.Equal((key, "Dark Project ME5 Pro (8K receiver)", (int?)96, false, false), (d.Key, d.Name, d.Level, d.Charging, d.Online));
        bus.Infos.Clear(); Plug(bus, 0x3554, 0xf5bc, Reply(94, 0, 4020));
        d = Assert.Single(await provider.PollAsync()); Assert.Equal((key, (int?)94, false, true), (d.Key, d.Level, d.Charging, d.Online));   // on battery, as it is
        bus.Infos.Clear(); Assert.Empty(await provider.PollAsync());
    }

    [Fact]
    public void Me5ChargeAndPulsarBatteryTrackersResumeAfterLongGaps()
    {
        var charge = new Me5Charge(50, 0); Assert.Equal(50, charge.Update(60, 3900, 5));   // no tick yet
        Assert.Equal(51, charge.Update(80, 4000, 10));                                       // target 75 > 50 + 10
        Assert.Equal(51, charge.Update(80, 4000, 20 + 7201));                                // a gap over 2 h restarts the tick
        Assert.Equal(100, charge.Update(100, 4110, 7300));                                   // full needs the top voltage
        var battery = new PulsarBattery(40, 0); Assert.Equal(40, battery.Update(40, 3804, 5));
        Assert.Equal(40, battery.Update(40, 3804, 10));                                      // voltage level 41: never climbs
        Assert.Equal(15, battery.Update(15, null, 11)); Assert.Equal(14, battery.Update(14, null, 20)); Assert.Equal(13, battery.Update(10, null, 30));
        Assert.Equal(0, battery.Update(0, 3500, 31));
    }

    // ---------------------------------------------------------------- #660 model names

    [Theory]
    [InlineData(true, "Pulsar X2 CrazyLight Medium (2.4 GHz)")] [InlineData(false, "Pulsar mouse (LED 8K Dongle)")]
    public async Task TheLedDongleIsNamedByItsModelReplyAndShowsTheVoltageLevel(bool model, string name)
    {
        var power = Convert.FromHexString("08040000000228000edc00000000000035"); var bus = new Bus(); var dongle = Info(0x3710, 0x5502); bus.Infos.Add(dongle);
        bus.Answers[Encoding.ASCII.GetString(dongle.Path)] = frame => frame[1] == 4 ? [power] : model && frame[1] == 0x10 ? [ModelReply(27)] : [];
        var d = Assert.Single(await bus.Provider().PollAsync());
        Assert.Equal(("pulsar:37105502", name, (int?)41, false), (d.Key, d.Name, d.Level, d.Charging));   // the voltage level, not the byte (40)
        Assert.Equal(new byte[][] { PulsarTestWire.PowerRequest(), PulsarTestWire.ModelRequest() }, bus.Sent.Select(s => s.Frame));
    }

    // ---------------------------------------------------------------- #575 ATK Zero, #671 NK 8K NANO

    private static byte[] BitReply(int command, params byte[] payload)
    { var frame = new byte[64]; frame[0] = 8; frame[1] = 0x72; frame[3] = 5; frame[4] = 1; frame[5] = (byte)command; frame[6] = (byte)payload.Length; payload.CopyTo(frame, 7); return frame; }
    private static byte[] ZeroReply(int command, int value, int status = 0)
    { var frame = new byte[64]; frame[0] = 8; frame[1] = 0x72; frame[2] = (byte)status; frame[3] = 1; frame[5] = (byte)command; frame[6] = 1; frame[7] = (byte)value; return frame; }
    // test_device_671_atk_nk_8k_nano.py SHAPE: the BITMOUSE channel is ff05:0001 on interface 2.
    private static readonly (int Iface, int Page, int Usage)[] NanoShape = [(0, 1, 2), (1, 0xffb3, 1), (2, 12, 1), (2, 0xffb1, 1), (2, 0xff05, 1), (2, 1, 6)];
    private static HidDeviceInfo Bitmouse(Bus bus, int pid, Func<byte[], byte[]?> answer)
    {
        var infos = NanoShape.Select((s, i) => Info(0x373b, pid, i, s.Iface, s.Page, s.Usage)).ToArray(); bus.Infos.AddRange(infos);
        var channel = infos[4]; bus.Answers[Encoding.ASCII.GetString(channel.Path)] = frame => answer(frame) is { } reply ? [reply] : [];
        return channel;
    }

    [Fact]
    public async Task Nk8kNanoIsReadOnItsConfigurationChannelWithTheBitMouseFrames()
    {
        var bus = new Bus(); var channel = Bitmouse(bus, 0x11dc, frame => frame[6] switch { 7 => BitReply(7, 0x5a), 15 => BitReply(15, 0), _ => null });
        var d = Assert.Single(await bus.Provider().PollAsync());
        Assert.Equal(("pulsar:373b11dc", "ATK VXE NK mouse (8K receiver)", (int?)90, false, "mouse"), (d.Key, d.Name, d.Level, d.Charging, d.Kind));
        Assert.Equal(new[] { BitMouseProtocol.MakeRequest(7), BitMouseProtocol.MakeRequest(15) }, bus.Sent.Select(s => s.Frame));
        Assert.All(bus.Sent, s => Assert.Equal(Encoding.ASCII.GetString(channel.Path), s.Path));
        Assert.Equal(new byte[] { 0x08, 0x7d, 0x72, 0x02, 0x00, 0x01, 0x07, 0x01 }, bus.Sent[0].Frame[..8]);
    }

    [Fact]
    public async Task Nk8kNanoOwnersRepliesRead45Charging()
    {
        // #671 test build 1 (A9 Pro Max 3.0 NK, cable in): the first ten bytes of each reply.
        byte[] battery = [0x08, 0x72, 0x00, 0x05, 0x00, 0x07, 0x01, 0x2d, 0xfa, 0x0e, ..new byte[54]], charging = [0x08, 0x72, 0x00, 0x05, 0x00, 0x0f, 0x01, 0x01, 0xfa, 0x0e, ..new byte[54]];
        var bus = new Bus(); Bitmouse(bus, 0x11dc, frame => frame[6] == 7 ? battery : charging);
        var d = Assert.Single(await bus.Provider().PollAsync()); Assert.Equal(((int?)45, true), (d.Level, d.Charging));
    }

    [Fact]
    public async Task Nk8kNanoWithoutAnAnswerShowsNoLevelAndAsksOnlyForTheBattery()
    {
        var bus = new Bus(); Bitmouse(bus, 0x11dc, _ => null);
        Assert.Empty(await bus.Provider().PollAsync()); Assert.Equal(new[] { BitMouseProtocol.MakeRequest(7) }, bus.Sent.Select(s => s.Frame));
    }

    [Fact]
    public async Task AtkZeroCableReadsLevelAndChargingWithTargetZero()
    {
        // test_atk_extra.py ZeroReadTest.test_cable_reads_level_and_charging: 0x02 is charging.
        var bus = new Bus(); var log = new List<string>(); var channel = Bitmouse(bus, 0x1154, frame => frame[6] == 7 ? ZeroReply(7, 77) : ZeroReply(15, 2));
        var protocol = new BitMouseProtocol(bus, bus, false, () => bus.Mono);
        Assert.Equal((77, true), await protocol.ReadZeroPowerAsync(channel.Path, true, log));
        Assert.Equal(new[] { BitMouseProtocol.MakeRequest(7, 0, 0x7d), BitMouseProtocol.MakeRequest(15, 0, 0x7d) }, bus.Sent.Select(s => s.Frame));
        Assert.Equal(0, bus.Sent[0].Frame[5]);
    }

    [Fact]
    public async Task AtkZeroReceiverHasNoChargingQuery()
    {
        var bus = new Bus(); var channel = Bitmouse(bus, 0x124f, frame => ZeroReply(7, 55));
        var protocol = new BitMouseProtocol(bus, bus, false, () => bus.Mono);
        Assert.Equal((55, false), await protocol.ReadZeroPowerAsync(channel.Path, false));
        Assert.Equal(new[] { BitMouseProtocol.MakeRequest(7, 1, 0x7d) }, bus.Sent.Select(s => s.Frame));
    }

    [Theory]
    [InlineData(0, 0)] [InlineData(101, 0)] [InlineData(255, 0)] [InlineData(77, 0xff)] [InlineData(77, 1)]
    public async Task AtkZeroRefusesLevelZeroOutOfRangeAndStaleStatus(int level, int status)
    {
        var bus = new Bus(); var log = new List<string>(); var channel = Bitmouse(bus, 0x1155, frame => ZeroReply(7, level, status));
        Assert.Null(await new BitMouseProtocol(bus, bus, false, () => bus.Mono).ReadZeroPowerAsync(channel.Path, false, log));
        Assert.Contains(log, line => line.StartsWith("  no level (got ", StringComparison.Ordinal));
    }

    [Fact]
    public async Task AtkZeroOnItsCableSkipsItsReceiversAndAReceiverAloneHasUnknownCharging()
    {
        var bus = new Bus(); Bitmouse(bus, 0x1154, frame => frame[6] == 7 ? ZeroReply(7, 80) : ZeroReply(15, 0)); Bitmouse(bus, 0x124f, frame => ZeroReply(7, 79));
        var provider = bus.Provider(); var d = Assert.Single(await provider.PollAsync());
        Assert.Equal(("pulsar:373b1154", "ATK Zero (wired)", (int?)80, false, true), (d.Key, d.Name, d.Level, d.Charging, d.ChargingKnown));
        Assert.Contains("[Pulsar] pid=373b:124f: ATK Zero is on the cable; receiver skipped", provider.Diagnostics);
        bus.Infos.RemoveAll(i => i.ProductId == 0x1154); bus.Sent.Clear();
        var receiver = Assert.Single(await provider.PollAsync(), s => s.Online);
        Assert.Equal(("pulsar:373b124f", (int?)79, false, false), (receiver.Key, receiver.Level, receiver.Charging, receiver.ChargingKnown));
        Assert.Equal(new[] { BitMouseProtocol.MakeRequest(7, 1, 0x7d) }, bus.Sent.Select(s => s.Frame));
    }

    [Fact]
    public void ZeroRequestAndReplyFollowTheSource()
    {
        // test_atk_extra.py ZeroTest.
        byte[] reply = [0x08, 0x72, 0x00, 0x01, 0x00, 7, 0x01, 0x5a];
        Assert.Equal(0x5a, BitMouseProtocol.ParseZeroReply(reply, 7)); Assert.Null(BitMouseProtocol.ParseZeroReply(reply, 15));
        reply[2] = 0xff; Assert.Null(BitMouseProtocol.ParseZeroReply(reply, 7)); Assert.Null(BitMouseProtocol.ParseZeroReply(reply[..7], 7));
        var cable = BitMouseProtocol.MakeRequest(7, 0, 0x7d); var receiver = BitMouseProtocol.MakeRequest(7, 1, 0x7d);
        Assert.Equal((0x7d, 0), (cable[1], cable[5])); Assert.Equal((0x7d, 1), (receiver[1], receiver[5]));
        Assert.Equal(BitMouseProtocol.MakeRequest(7), BitMouseProtocol.MakeRequest(7, 1, null));
    }
}
