using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers.Generic;
using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Core.Transport;

namespace HaloBattery.Tests;

// Port of tests/test_device_g321.py (Logitech G321 LIGHTSPEED, 046D:0B39; #654, PR #717).
// No hardware: the frame follows G321 Studio's LightspeedConnection.cs (MIT) and the
// recorded reply in the BatteryHub-family Rust reader (logitech_g321.rs). Python's
// enumeration report lengths come from Windows' read-only caps here.
public sealed class DeviceG321Tests
{
    private const string PathText = @"\\?\hid#vid_046d&pid_0b39&mi_03&col02#test";
    private static readonly byte[] PathBytes = System.Text.Encoding.ASCII.GetBytes(PathText);
    private static readonly byte[] Recorded = [0x27, 0x2B, 0x00, 0x0B, 0, 0, 0, 0, 0, 0, 1, 1, 1, 0, 0x4D];

    private static byte[] Reply(int level)
    {
        var frame = new byte[61];
        Recorded.CopyTo(frame, 0);
        frame[LogitechG321Provider.PercentAt] = (byte)level;
        return frame;
    }

    private static HidDeviceInfo Entry(ushort pid = LogitechG321Provider.ProductId, int iface = LogitechG321Provider.Interface,
        ushort page = LogitechG321Provider.Page, ushort usage = LogitechG321Provider.UsageId, byte[]? path = null) =>
        new(path ?? PathBytes, LogitechG321Provider.VendorId, pid, null, 0, null, "G321 LIGHTSPEED", page, usage, iface);

    private sealed class Clock : IClock
    {
        public double Now = 1000;
        public double UnixSeconds => Now;
    }

    // Windows' read-only caps for every collection (input 61, feature 67 by default).
    private sealed class Caps : IGenericHidReportCaps
    {
        public HidReportLengths? Lengths = new(61, 0, 67);
        public HidReportLengths? Get(byte[] path) => Lengths;
    }

    private sealed class FakeDevice(Clock clock, IEnumerable<byte[]> reports, IReadOnlyList<HidDeviceInfo>? infos = null) : IHidTransport, IHidDevice
    {
        public readonly Queue<byte[]> Reports = new(reports);
        public readonly List<byte[]> Sent = [];
        public readonly List<string> Opened = [];
        public readonly List<int> ReadLengths = [];
        public bool Closed;
        public Exception? SendError;
        public IReadOnlyList<HidDeviceInfo> Infos = infos ?? [Entry()];

        public IReadOnlyList<HidDeviceInfo> Enumerate(ushort vendorId = 0, ushort productId = 0) => Infos.Where(info => info.VendorId == vendorId).ToArray();
        public IHidDevice OpenPath(byte[] path) { Opened.Add(System.Text.Encoding.ASCII.GetString(path)); return this; }
        public int SendFeatureReport(ReadOnlySpan<byte> report)
        {
            if (SendError is not null) throw SendError;
            Sent.Add(report.ToArray());
            return report.Length;
        }
        public byte[] Read(int length, int timeoutMilliseconds)
        {
            ReadLengths.Add(length);
            if (Reports.Count > 0) return Reports.Dequeue();
            clock.Now += timeoutMilliseconds / 1000.0;
            return [];
        }
        public int Write(ReadOnlySpan<byte> report) => throw new InvalidOperationException("nothing is written to an output report");
        public byte[] GetFeatureReport(byte reportId, int length) => throw new InvalidOperationException();
        public void SetNonBlocking(bool nonBlocking) { }
        public byte[]? GetReportDescriptor(int maximumLength = 4096) => null;
        public HidReportLengths? GetReportLengths() => null;
        public void Dispose() => Closed = true;
    }

    // One provider over several polls, with a fresh fake receiver per poll.
    private sealed class Switchable : IHidTransport
    {
        public FakeDevice? Current;
        public IReadOnlyList<HidDeviceInfo> Enumerate(ushort vendorId = 0, ushort productId = 0) => Current!.Enumerate(vendorId, productId);
        public IHidDevice OpenPath(byte[] path) => Current!.OpenPath(path);
    }

    private readonly Clock clock = new();
    private readonly Caps caps = new();
    private readonly Switchable transport = new();
    private LogitechG321Provider NewProvider() => new(transport, clock, caps);

    private async Task<(IReadOnlyList<DeviceStatus> Output, FakeDevice Device, LogitechG321Provider Provider)> Poll(
        IEnumerable<byte[]> reports, IReadOnlyList<HidDeviceInfo>? infos = null, LogitechG321Provider? provider = null)
    {
        var device = new FakeDevice(clock, reports, infos);
        transport.Current = device;
        provider ??= NewProvider();
        return (await provider.PollAsync(), device, provider);
    }

    [Fact]
    public void TheRecordedReplyReads77Percent() => Assert.Equal(77, LogitechG321Provider.ParseReply(Reply(77)));

    [Fact]
    public void OtherReportsAreRefused()
    {
        var bad = Reply(50); bad[0] = 0x24;
        Assert.Null(LogitechG321Provider.ParseReply(bad));
        bad = Reply(50); bad[1] = 0x2C;
        Assert.Null(LogitechG321Provider.ParseReply(bad));
        Assert.Null(LogitechG321Provider.ParseReply(Reply(101)));
        Assert.Null(LogitechG321Provider.ParseReply(Reply(50)[..LogitechG321Provider.PercentAt]));
        Assert.Null(LogitechG321Provider.ParseReply([]));
    }

    [Fact]
    public void OnlyTheBatteryCollectionIsACandidate()
    {
        HidDeviceInfo[] others = [Entry(page: 0xFF0B, usage: 0x0101), Entry(iface: 0, page: 0x000C, usage: 1), Entry(pid: 0x0B21)];
        Assert.Equal(new[] { PathText }, NewProvider().Candidates([Entry(), .. others]).Select(info => System.Text.Encoding.ASCII.GetString(info.Path)));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AnUnreportedInputLengthIsUnknownNotZero(bool zero)
    {
        // #654 test1: Windows left the length out, so the only collection was refused
        caps.Lengths = zero ? new(0, 0, 0) : null;
        Assert.Single(NewProvider().Candidates([Entry()]));
    }

    [Fact]
    public void AReportedLengthTooShortForTheReplyIsRefused()
    {
        caps.Lengths = new(LogitechG321Provider.PercentAt, 0, 67);
        Assert.Empty(NewProvider().Candidates([Entry()]));
    }

    [Fact]
    public async Task TheG321IsReadWithOneFeatureReport()
    {
        var (output, device, _) = await Poll([Reply(77)]);
        Assert.Equal(new[] { (LogitechG321Provider.Key, "Logitech G321 LIGHTSPEED", (int?)77, true, false) },
            output.Select(status => (status.Key, status.Name, status.Level, status.Online, status.Charging)));
        Assert.Equal("logitech_g321:0b39", LogitechG321Provider.Key);
        Assert.Equal(new[] { PathText }, device.Opened);
        var sent = Assert.Single(device.Sent);
        Assert.Equal(67, sent.Length);
        Assert.Equal(new byte[] { 0x24, 0x2B, 0x00 }, sent[..3]);
        Assert.Equal(new byte[64], sent[3..]);
        Assert.True(device.Closed);
        Assert.Equal(("headset", "logitech_g321"), (output[0].Kind, output[0].Source));
    }

    [Fact]
    public async Task UnknownLengthsUseTheDeclaredDefaults()
    {
        // hidlist.report_length unknown: the 67-byte feature report and a 64-byte read buffer
        caps.Lengths = null;
        var (output, device, _) = await Poll([Reply(77)]);
        Assert.Equal(77, Assert.Single(output).Level);
        Assert.Equal(67, Assert.Single(device.Sent).Length);
        Assert.Equal(64, Assert.Single(device.ReadLengths));
    }

    [Fact]
    public async Task ChargingIsUnknownAndNoFlagIsInvented()
    {
        var (output, _, _) = await Poll([Reply(40)]);
        Assert.False(output[0].Charging);
        Assert.False(output[0].ChargingKnown);
    }

    [Fact]
    public async Task NoReplyKeepsTheLastLevelGreyed()
    {
        var provider = NewProvider();
        var (output, _, _) = await Poll([Reply(66)], provider: provider);
        Assert.Equal(66, output[0].Level);
        (output, _, _) = await Poll([], provider: provider);
        Assert.Equal(new[] { ((int?)66, false) }, output.Select(status => (status.Level, status.Online)));
        Assert.Contains("no reply", string.Join("\n", provider.Diagnostics));
    }

    [Fact]
    public async Task AReceiverWithNoHeadsetAnswerShowsNoLevelFirstTime()
    {
        var (output, _, _) = await Poll([]);
        Assert.Equal(new[] { ((int?)null, false) }, output.Select(status => (status.Level, status.Online)));
    }

    [Fact]
    public async Task AnOldLevelIsDroppedAfterTheKeepWindow()
    {
        var provider = NewProvider();
        await Poll([Reply(66)], provider: provider);
        clock.Now += LogitechG321Provider.AsleepKeepSeconds + 1;
        var (output, _, _) = await Poll([], provider: provider);
        Assert.Equal(new[] { ((int?)null, false) }, output.Select(status => (status.Level, status.Online)));
    }

    [Fact]
    public void TheOwnersReplyReads41Percent()
    {
        // #654 test build 3: the reply in its owner's diagnostics, with synthetic
        // address bytes - parsing does not depend on them
        byte[] real = [0x27, 0x2B, 0x00, 0x0B, 0xA1, 0xA2, 0xA3, 0xA4, 0xA5, 0xA6, 0x01, 0x01, 0x01, 0x00, 0x29, 0x00, .. new byte[45]];
        Assert.Equal(41, LogitechG321Provider.ParseReply(real));
    }

    [Fact]
    public async Task BackFromBluetoothTheNextPollReadsAgain()
    {
        // #654: on Bluetooth the receiver stays listed but gets no reply (greyed); back
        // on the dongle, the next poll reads it - no restart, no cached failure
        var provider = NewProvider();
        var (output, _, _) = await Poll([Reply(50)], provider: provider);
        Assert.Equal(new[] { ((int?)50, true) }, output.Select(status => (status.Level, status.Online)));
        (output, _, _) = await Poll([], provider: provider);
        Assert.Equal(new[] { ((int?)50, false) }, output.Select(status => (status.Level, status.Online)));
        (output, var device, _) = await Poll([Reply(41)], provider: provider);
        Assert.Equal(new[] { ((int?)41, true) }, output.Select(status => (status.Level, status.Online)));
        Assert.Single(device.Sent);
    }

    [Fact]
    public async Task DiagnosticsNeverShowTheHeadsetAddress()
    {
        var frame = Reply(41);
        new byte[] { 0xA1, 0xA2, 0xA3, 0xA4, 0xA5, 0xA6 }.CopyTo(frame, 4);
        var (output, _, provider) = await Poll([frame]);
        Assert.Equal(new int?[] { 41 }, output.Select(status => status.Level));
        var diag = string.Join("\n", provider.Diagnostics);
        foreach (var value in new[] { "a1", "a2", "a3", "a4", "a5", "a6" }) Assert.DoesNotContain(value, diag);
        Assert.Contains("27 2b 00 0b xx xx xx xx xx xx 01 01 01 00 29", diag);
        Assert.Contains("-> 41%", diag);
    }

    [Fact]
    public async Task AReadErrorDoesNotEscape()
    {
        var device = new FakeDevice(clock, []) { SendError = new IOException("native I/O failed") };
        transport.Current = device;
        var provider = NewProvider();
        var output = await provider.PollAsync();
        Assert.Equal(new[] { ((int?)null, false) }, output.Select(status => (status.Level, status.Online)));
        Assert.Contains("  read error: native I/O failed", provider.Diagnostics);
        Assert.True(device.Closed);
    }

    [Fact]
    public async Task AReceiverWithoutTheCollectionSaysWhy()
    {
        var (output, device, provider) = await Poll([], infos: [Entry(iface: 0, page: 0x000C, usage: 1)]);
        Assert.Empty(output);
        Assert.Empty(device.Opened);
        var line = Assert.Single(provider.Diagnostics);
        Assert.Contains("present but no ff00:0212", line);
        Assert.Contains("if=0 000c:0001 in=61", line);
    }

    [Fact]
    public async Task NoReceiverMeansNoStatus()
    {
        var (output, _, _) = await Poll([], infos: []);
        Assert.Empty(output);
    }
}
