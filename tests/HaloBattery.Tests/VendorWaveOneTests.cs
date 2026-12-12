using System.Text.Json;
using System.Text;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Core.Transport;
using HaloBattery.Tests.Golden;
using Xunit.Abstractions;

namespace HaloBattery.Tests;

public sealed class VendorWaveOneTests(ITestOutputHelper output)
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AllFrozenVendorObservationsReplayThroughActualCore(bool reverseOrder)
    {
        List<GoldenObservation> observations = [];
        foreach (var provider in new[] { "eightbitdo", "nintendo", "playstation" })
        {
            using var document = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "golden", provider + ".json")));
            observations.AddRange(document.RootElement.GetProperty("vectors").EnumerateArray().Select(record => new GoldenObservation(record.Clone())));
        }
        if (reverseOrder) observations.Reverse();
        var grouped = await VendorWaveOneAdapters.ReplayGroupsAsync(observations);
        var coverage = await new GoldenReplayRunner(new(VendorWaveOneAdapters.Create())).ReplayAsync(observations.Except(grouped));
        output.WriteLine(coverage.ToString());
        Assert.Equal(2, grouped.Count);
        Assert.Equal(1388, coverage.Total + grouped.Count);
        Assert.Equal(1388, coverage.Replayed + grouped.Count);
        Assert.Equal(0, coverage.Pending);
    }

    [Fact]
    public void LiteralBatteryCodesKeepZeroAndRejectFaults()
    {
        Assert.Null(EightBitDoProvider.ParseBattery(0));
        Assert.Null(EightBitDoProvider.ParseBattery(128));
        Assert.Null(EightBitDoProvider.ParseBattery(127));
        Assert.Equal((100, false), EightBitDoProvider.ParseBattery(100));
        Assert.Equal((0, false), PlayStationProvider.ParseDs4(0));
        Assert.Equal((100, true), PlayStationProvider.ParseDs4(0x1b));
        Assert.Null(PlayStationProvider.ParseDs4(0x1e));
        Assert.Null(PlayStationProvider.ParseDualSense(0xaf));
        Assert.Null(PlayStationProvider.ParseDualSense(0x1b));
        Assert.Equal((100, true), PlayStationProvider.ParseDualSense(0x2f));
        Assert.Null(PlayStationProvider.ParseDualSense(true));
        Assert.Null(PlayStationProvider.ParseDs4(10.0));
        Assert.Equal((0, false, "about 0% (empty)"), NintendoProvider.ParseBattery(0));
        Assert.Null(NintendoProvider.ParseBattery(0xf0));
    }

    [Fact]
    public void ConstructorsAndAliasesDoNoIo()
    {
        var rig = new Rig();
        _ = new EightBitDoProvider(rig, rig.Clock);
        _ = new NintendoProvider(rig, rig.Clock);
        var playstation = new PlayStationProvider(rig, rig.Clock);
        Assert.Empty(playstation.LegacyKeyAliases);
        Assert.Equal(0, rig.Enumerations);
        Assert.Equal(0, rig.Opens);
    }

    [Fact]
    public async Task EightBitDoRejectsPaddingShortReportsAndNeverSwitchesMode()
    {
        var rig = new Rig();
        var info = Descriptor(BtPath("2dc8", "6006"), 0x2dc8, 0x6006, "pad");
        var pad = rig.Add(info);
        pad.Reports.Enqueue([1, 0, 0]);
        pad.Reports.Enqueue(BatteryReport(1, 34, 14, 0));
        pad.Reports.Enqueue(BatteryReport(3, 34, 14, 75));
        pad.RepeatedReport = BatteryReport(1, 34, 14, 128);
        var provider = new EightBitDoProvider(rig, rig.Clock);
        var status = Assert.Single(await provider.PollAsync());
        Assert.Null(status.Level);
        Assert.Equal("state.8bitdo_basic", status.UiMessage);
        Assert.Equal(16, pad.Reads);
        Assert.Empty(pad.Features);
        Assert.Empty(pad.Writes);
        Assert.Equal(1, pad.Closed);
        Assert.Contains(provider.Diagnostics, line => line.Contains("no level in byte 14", StringComparison.Ordinal));
    }

    [Fact]
    public async Task NintendoListensThenUsesOnlyNeutralDeviceInfoAndWrapsCounter()
    {
        var rig = new Rig();
        var pad = rig.Add(Descriptor(BtPath("057e", "2009"), 0x057e, 0x2009));
        pad.OnWrite = report => pad.Reports.Enqueue([0x21, 0x5a, 0x60]);
        var provider = new NintendoProvider(rig, rig.Clock);
        for (var index = 0; index < 17; index++)
        {
            var start = rig.Clock.Now;
            var status = Assert.Single(await provider.PollAsync());
            Assert.Equal(75, status.Level);
            Assert.True(pad.WriteTimes[^1] - start >= .1);
        }
        Assert.Equal(Enumerable.Range(0, 16).Append(0), pad.Writes.Select(packet => (int)packet[1]));
        Assert.All(pad.Writes, packet =>
        {
            Assert.Equal(49, packet.Length);
            Assert.Equal(new byte[] { 1, packet[1], 0, 1, 0x40, 0x40, 0, 1, 0x40, 0x40, 2 }, packet[..11]);
            Assert.All(packet[11..], value => Assert.Equal(0, value));
        });
        Assert.Empty(pad.Features);
    }

    [Fact]
    public async Task NintendoFullModeIsPassiveAndLastValueExpiresAtFiveMinutes()
    {
        var rig = new Rig();
        var pad = rig.Add(Descriptor(BtPath("057e", "2009"), 0x057e, 0x2009));
        pad.RepeatedReport = [0x30, 0x5a, 0x70];
        var provider = new NintendoProvider(rig, rig.Clock);
        var start = rig.Clock.Now;
        Assert.True(Assert.Single(await provider.PollAsync()).Charging);
        Assert.Empty(pad.Writes);
        pad.RepeatedReport = null;
        var stale = Assert.Single(await provider.PollAsync());
        Assert.Equal(75, stale.Level); Assert.False(stale.Online); Assert.False(stale.Charging);
        Assert.Equal("about 75% (medium) (last known value)", stale.Approx);
        Assert.Equal(true, stale.UiParams!["last_known"]);
        Assert.Equal(2, pad.Writes.Count);
        rig.Clock.Now = start + 300;
        Assert.Empty(await provider.PollAsync());
        Assert.Equal(4, pad.Writes.Count);
    }

    [Fact]
    public async Task NintendoNeverOpensUsbOrUnsupportedModels()
    {
        var rig = new Rig();
        rig.Add(Descriptor(UsbPath("057e", "2009"), 0x057e, 0x2009));
        rig.Add(Descriptor(BtPath("057e", "2069"), 0x057e, 0x2069));
        Assert.Empty(await new NintendoProvider(rig, rig.Clock).PollAsync());
        Assert.Equal(0, rig.Opens);
    }

    [Fact]
    public async Task PlayStationBluetoothFullModeRequiresExplicitOptIn()
    {
        var rig = new Rig();
        var pad = rig.Add(Descriptor(BtPath("054c", "0ce6"), 0x054c, 0x0ce6));
        pad.RepeatedReport = [1, 0x80, 0x80, 0x80, 0x80, 8, 0, 0, 0, 0];
        var provider = new PlayStationProvider(rig, rig.Clock);
        var basic = Assert.Single(await provider.PollAsync());
        Assert.Null(basic.Level); Assert.False(provider.Pending); Assert.Empty(pad.Features);
        pad.OnFeature = (reportId, _) =>
        {
            Assert.Equal(5, reportId);
            pad.RepeatedReport = BatteryReport(0x31, 78, 54, 0x15);
            return [5];
        };
        provider.SwitchBluetooth = true;
        var full = Assert.Single(await provider.PollAsync());
        Assert.Equal(50, full.Level); Assert.True(full.Charging);
        Assert.Equal(new[] { ((byte)5, 64) }, pad.Features);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PlayStationRevokingFullModeStopsFutureBluetoothFeatureRequests(bool dualSense)
    {
        var rig = new Rig();
        var pid = dualSense ? (ushort)0x0ce6 : (ushort)0x09cc;
        var pad = rig.Add(Descriptor(BtPath("054c", pid.ToString("x4")), 0x054c, pid));
        var basicReport = new byte[] { 1, 0x80, 0x80, 0x80, 0x80, 8, 0, 0, 0, 0 };
        pad.RepeatedReport = basicReport;
        pad.OnFeature = (reportId, length) =>
        {
            Assert.Equal(dualSense ? 5 : 2, reportId);
            Assert.Equal(64, length);
            pad.RepeatedReport = BatteryReport(dualSense ? (byte)0x31 : (byte)0x11, 78, dualSense ? 54 : 32, 5);
            return [reportId];
        };
        var provider = new PlayStationProvider(rig, rig.Clock, switchBluetooth: true);
        Assert.Equal(50, Assert.Single(await Task.Run(() => provider.PollAsync())).Level);
        Assert.Single(pad.Features);

        // The same provider survives the preference change. A freshly powered pad
        // is basic again; revocation must neither switch it nor require a new host.
        provider.SwitchBluetooth = false;
        pad.Features.Clear(); pad.RepeatedReport = basicReport;
        var passive = Assert.Single(await Task.Run(() => provider.PollAsync()));
        Assert.Null(passive.Level);
        Assert.Equal("state.playstation_basic", passive.UiMessage);
        Assert.False(provider.Pending);
        Assert.Empty(pad.Features);

        // Reports switched by Steam remain readable after revocation, with no request.
        pad.RepeatedReport = BatteryReport(dualSense ? (byte)0x31 : (byte)0x11, 78, dualSense ? 54 : 32, 7);
        Assert.Equal(70, Assert.Single(await Task.Run(() => provider.PollAsync())).Level);
        Assert.Empty(pad.Features);
    }

    [Fact]
    public async Task PlayStationUsbIdentityIsRequeriedAndAliasAccessorIsCached()
    {
        var rig = new Rig();
        var info = Descriptor(UsbPath("054c", "0ce6"), 0x054c, 0x0ce6, "A0AB51123456");
        var pad = rig.Add(info);
        pad.RepeatedReport = BatteryReport(1, 64, 53, 8);
        var address = "a0ab51123456";
        pad.OnFeature = (rid, length) => rid == 9 ? Pairing(address) : [];
        var provider = new PlayStationProvider(rig, rig.Clock);
        var first = Assert.Single(await provider.PollAsync());
        Assert.Equal("ps:0ce6:a0ab51123456", first.Key);
        Assert.Equal(new[] { ((byte)9, 128), ((byte)5, 64) }, pad.Features);
        Assert.Equal(first.Key, provider.LegacyKeyAliases["ps:0ce6:A0AB51123456"]);
        var before = (rig.Enumerations, rig.Opens, pad.Reads, pad.Features.Count);
        var copy = Assert.IsType<Dictionary<string, string>>(provider.LegacyKeyAliases); copy.Clear();
        Assert.Single(provider.LegacyKeyAliases);
        Assert.Equal(before, (rig.Enumerations, rig.Opens, pad.Reads, pad.Features.Count));
        // Same port replacement: no identity may survive a poll. Remove stale
        // serial metadata in the source enumeration before reading the new pad.
        rig.Infos[0] = info with { SerialNumber = "" };
        address = "102030405060";
        Assert.Equal("ps:0ce6:102030405060", Assert.Single(await provider.PollAsync()).Key);
        pad.OnFeature = (_, _) => throw new IOException("disappeared");
        var unknown = Assert.Single(await provider.PollAsync());
        Assert.StartsWith("ps:0ce6:usb-", unknown.Key);
        Assert.Equal(80, unknown.Level);
        Assert.Empty(provider.LegacyKeyAliases);
    }

    [Fact]
    public async Task PlayStationFaultStreamStopsAfterEightAndFollowingValidClearsFault()
    {
        var rig = new Rig();
        var info = Descriptor(BtPath("054c", "0ce6"), 0x054c, 0x0ce6);
        var pad = rig.Add(info);
        pad.RepeatedReport = BatteryReport(0x31, 78, 54, 0xaf);
        var provider = new PlayStationProvider(rig, rig.Clock);
        var invalid = Assert.Single(await provider.PollAsync());
        Assert.Null(invalid.Level); Assert.False(invalid.ChargingKnown); Assert.False(provider.Pending);
        Assert.Equal("state.poll_unavailable", invalid.UiMessage);
        Assert.Equal(8, pad.Reads);
        pad.Reports.Enqueue(BatteryReport(0x31, 78, 54, 0xaf));
        pad.Reports.Enqueue(BatteryReport(0x31, 78, 54, 5));
        var valid = Assert.Single(await provider.PollAsync());
        Assert.Equal(50, valid.Level); Assert.True(valid.ChargingKnown);
        Assert.Empty(pad.Features);
    }

    [Fact]
    public async Task PlayStationFullReportsRejectTruncationAndUnpairedAdapter()
    {
        var rig = new Rig();
        var info = Descriptor(UsbPath("054c", "0ba0"), 0x054c, 0x0ba0);
        var pad = rig.Add(info);
        var provider = new PlayStationProvider(rig, rig.Clock);
        var truncated = BatteryReport(1, 63, 30, 10);
        pad.Reports.Enqueue(truncated);
        var shortResult = await provider.ReadAsync(info.Path, false, .03);
        Assert.Null(shortResult.Reading);
        pad.RepeatedReport = BatteryReport(1, 64, 30, 0);
        pad.RepeatedReport[31] = 4;
        var absent = await provider.ReadAsync(info.Path, false, adapter: true);
        Assert.Null(absent.Reading); Assert.False(absent.Fault);
    }

    [Fact]
    public async Task PlayStationPendingExpiresOnceAndDisconnectRestartsWindow()
    {
        var rig = new Rig();
        var info = Descriptor(BtPath("054c", "0ce6"), 0x054c, 0x0ce6);
        rig.Infos.Add(info); // deliberately no openable pad
        var provider = new PlayStationProvider(rig, rig.Clock);
        Assert.Equal("state.pending", Assert.Single(await provider.PollAsync()).UiMessage);
        Assert.True(provider.Pending);
        rig.Clock.Now += 120;
        Assert.Equal("state.unreadable", Assert.Single(await provider.PollAsync()).UiMessage);
        Assert.False(provider.Pending);
        Assert.Single(provider.Diagnostics, line => line.Contains("no battery report for", StringComparison.Ordinal));
        await provider.PollAsync();
        Assert.DoesNotContain(provider.Diagnostics, line => line.Contains("no battery report for", StringComparison.Ordinal));
        rig.Infos.Clear(); Assert.Empty(await provider.PollAsync());
        rig.Infos.Add(info);
        Assert.Equal("state.pending", Assert.Single(await provider.PollAsync()).UiMessage);
        Assert.True(provider.Pending);
    }

    [Fact]
    public async Task PerControllerBudgetsSkipRemainingCollections()
    {
        var rig = new Rig();
        for (var index = 0; index < 8; index++) rig.Add(Descriptor(UsbPath("054c", "0ce6").Replace("mi_03#", "mi_03&col0" + index + "#", StringComparison.Ordinal).Replace("&0&0000#", "&0&000" + index + "#", StringComparison.Ordinal), 0x054c, 0x0ce6) with { UsagePage = 0xff00, Usage = 1 });
        var start = rig.Clock.Now;
        var status = Assert.Single(await new PlayStationProvider(rig, rig.Clock).PollAsync());
        Assert.Null(status.Level);
        Assert.InRange(rig.Clock.Now - start, 2.5, 2.52);
        Assert.Equal(2, rig.Opens);
    }

    [Theory]
    [InlineData("8bitdo")]
    [InlineData("nintendo")]
    [InlineData("playstation")]
    public async Task CancellationDisposesOpenedHandleAndReleasesPollGate(string vendor)
    {
        var rig = new Rig();
        var (vid, pid) = vendor switch { "8bitdo" => (0x2dc8, 0x6006), "nintendo" => (0x057e, 0x2009), _ => (0x054c, 0x0ce6) };
        var pad = rig.Add(Descriptor(BtPath(vid.ToString("x4"), pid.ToString("x4")), (ushort)vid, (ushort)pid));
        using var cancellation = new CancellationTokenSource();
        pad.OnRead = () => cancellation.Cancel();
        IDeviceProvider provider = vendor switch { "8bitdo" => new EightBitDoProvider(rig, rig.Clock), "nintendo" => new NintendoProvider(rig, rig.Clock), _ => new PlayStationProvider(rig, rig.Clock) };
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => provider.PollAsync(cancellation.Token));
        Assert.Equal(1, pad.Closed);
        pad.OnRead = null;
        rig.Infos.Clear();
        Assert.Empty(await provider.PollAsync());
    }

    private static string BtPath(string vid, string pid) => @"\\?\hid#{00001124-0000-1000-8000-00805f9b34fb}_vid&0002" + vid + "_pid&" + pid + @"#9&2b0f7c5a&0&0000#{4d1e55b2-f16f-11cf-88cb-001111000030}";
    private static string UsbPath(string vid, string pid) => @"\\?\hid#vid_" + vid + "&pid_" + pid + @"&mi_03#8&1234abcd&0&0000#{4d1e55b2-f16f-11cf-88cb-001111000030}";
    private static HidDeviceInfo Descriptor(string path, ushort vendorId, ushort productId, string serial = "a0ab51123456") => new(Encoding.ASCII.GetBytes(path), vendorId, productId, serial, 0, null, "Wireless Controller", 1, 5, -1);
    private static byte[] BatteryReport(byte reportId, int length, int offset, byte status)
    {
        var report = new byte[length]; report[0] = reportId; report[offset] = status; return report;
    }
    private static byte[] Pairing(string mac) => [9, ..Convert.FromHexString(mac).Reverse(), ..new byte[13]];
    private sealed class Rig : IHidTransport
    {
        public readonly VendorWaveOneAdapters.ReplayClock Clock = new();
        public readonly List<HidDeviceInfo> Infos = [];
        private readonly Dictionary<string, Pad> pads = [];
        public int Enumerations;
        public int Opens;
        public Pad Add(HidDeviceInfo info)
        {
            Infos.Add(info);
            var pad = new Pad(Clock);
            pads[Convert.ToHexString(info.Path)] = pad;
            return pad;
        }
        public IReadOnlyList<HidDeviceInfo> Enumerate(ushort vendorId = 0, ushort productId = 0) { Enumerations++; return Infos.Where(info => vendorId == 0 || info.VendorId == vendorId).ToArray(); }
        public IHidDevice OpenPath(byte[] path) { Opens++; return pads.TryGetValue(Convert.ToHexString(path), out var pad) ? pad : throw new IOException("cannot open"); }
    }
    private sealed class Pad(VendorWaveOneAdapters.ReplayClock clock) : IHidDevice
    {
        public readonly Queue<byte[]> Reports = [];
        public readonly List<byte[]> Writes = [];
        public readonly List<double> WriteTimes = [];
        public readonly List<(byte, int)> Features = [];
        public byte[]? RepeatedReport;
        public Action<byte[]>? OnWrite;
        public Action? OnRead;
        public Func<byte, int, byte[]>? OnFeature;
        public int Reads;
        public int Closed;
        public int Write(ReadOnlySpan<byte> report) { var bytes = report.ToArray(); Writes.Add(bytes); WriteTimes.Add(clock.Now); OnWrite?.Invoke(bytes); return report.Length; }
        public int SendFeatureReport(ReadOnlySpan<byte> report) => throw new InvalidOperationException("No provider may send a feature report");
        public byte[] GetFeatureReport(byte reportId, int length) { Features.Add((reportId, length)); return OnFeature?.Invoke(reportId, length) ?? []; }
        public byte[] Read(int length, int timeoutMilliseconds) { Assert.Equal(0, timeoutMilliseconds); Reads++; clock.Now += .001; OnRead?.Invoke(); return Reports.TryDequeue(out var report) ? report : RepeatedReport ?? []; }
        public void SetNonBlocking(bool nonBlocking) => Assert.True(nonBlocking);
        public byte[]? GetReportDescriptor(int maximumLength = 4096) => throw new InvalidOperationException("Unexpected descriptor read");
        public HidReportLengths? GetReportLengths() => throw new InvalidOperationException("Unexpected report length read");
        public void Dispose() => Closed++;
    }
}
