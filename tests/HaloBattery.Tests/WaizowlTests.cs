using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Core.Transport;

namespace HaloBattery.Tests;

// Port of tests/test_waizowl.py (#613). Frames are the ones Waizowl Hub sends to the
// OGM 8K receiver (1915:0728), with the replies captured on an OGM Pro V2.
public sealed class WaizowlTests
{
    private static byte[] Framed(params int[] head)
    {
        var body = new byte[64];
        for (int index = 0; index < head.Length; index++) body[index] = (byte)head[index];
        int sum = body.Take(63).Sum(value => value);
        body[63] = (byte)((0xA1 - sum) & 0xFF);
        return body;
    }

    // captured on hardware
    private static readonly byte[] DongleAwake = Framed(0x01, 0x00, 0x8C, 0x01, 0x0A, 0x15, 0x19, 0x28, 0x07, 0x06, 0x01, 0xF5, 0x07);
    private static readonly byte[] Notify46 = Framed(0x41, 0x00, 0x8C, 0x01, 0x00, 0x00, 0x2E, 0x00, 0x01, 0x03, 0x06);
    private static byte[] Notify(int level) => Framed(0x41, 0x00, 0x8C, 0x01, 0x00, 0x00, level, 0x00, 0x01, 0x03, 0x06);
    private static byte[] Wired(int level) => Framed(0x01, 0x00, 0x8C, 0x01, 0x00, 0x01, level, 0x00, 0x01, 0x03, 0x03);
    // captured on hardware, mouse on its USB cable (1915:07A2)
    private static readonly byte[] Wired100 = Wired(0x64);
    private static byte[] Dongle(bool awake) => Framed(0x01, 0x00, 0x8C, 0x01, awake ? 0x0A : 0x02, 0x15);

    private sealed class Clock : IClock
    {
        public double Now = 1000;
        public double UnixSeconds => Now;
    }

    // Answers each written command with the next queued reply for that command byte.
    private class FakeReceiver(Dictionary<byte, byte[][]>? replies = null, bool failOpen = false, bool failRead = false) : IHidTransport, IHidDevice
    {
        public readonly Dictionary<byte, Queue<byte[]>> Replies = (replies ?? new Dictionary<byte, byte[][]>()).ToDictionary(item => item.Key, item => new Queue<byte[]>(item.Value));
        public readonly Queue<byte[]> Pending = new();
        public readonly List<(string Path, byte[] Data)> Sent = [];
        public List<HidDeviceInfo> Entries = [];
        public Clock Clock = new();
        public int Reads;
        private string? path;

        public IReadOnlyList<HidDeviceInfo> Enumerate(ushort vendorId = 0, ushort productId = 0) => Entries.Where(entry => entry.VendorId == vendorId).ToArray();
        public IHidDevice OpenPath(byte[] value)
        {
            if (failOpen) throw new IOException("gone");
            path = System.Text.Encoding.ASCII.GetString(value);
            return this;
        }
        public virtual int Write(ReadOnlySpan<byte> report)
        {
            var data = report.ToArray();
            Sent.Add((path!, data));
            if (Replies.TryGetValue(data[1], out var queue) && queue.Count > 0) Pending.Enqueue(queue.Dequeue());
            return data.Length;
        }
        public byte[] Read(int length, int timeoutMilliseconds)
        {
            Reads++;
            if (failRead) throw new IOException("device unplugged");
            if (Pending.Count > 0) return Pending.Dequeue();
            Clock.Now += timeoutMilliseconds / 1000.0; // a silent read waits out its timeout
            return [];
        }
        public int SendFeatureReport(ReadOnlySpan<byte> report) => throw new InvalidOperationException();
        public byte[] GetFeatureReport(byte reportId, int length) => throw new InvalidOperationException();
        public void SetNonBlocking(bool nonBlocking) { }
        public byte[]? GetReportDescriptor(int maximumLength = 4096) => null;
        public HidReportLengths? GetReportLengths() => null;
        public void Dispose() { }
    }

    private sealed class Refused(int result) : FakeReceiver(new() { [0x01] = [DongleAwake], [0x41] = [Notify46] })
    {
        public override int Write(ReadOnlySpan<byte> report) { base.Write(report); return result; }
    }

    private static List<HidDeviceInfo> Entries(ushort vid = 0x1915, ushort pid = 0x0728, ushort? page = null, ushort? usage = null)
    {
        (int Iface, ushort Page, ushort Usage)[] shape = [(3, 0xFF0A, 0x0001), (2, 0x000C, 0x0001), (2, 0x0001, 0x0080), (1, 0x0001, 0x0006), (0, 0x0001, 0x0002)];
        return shape.Select(item => new HidDeviceInfo(System.Text.Encoding.ASCII.GetBytes($"ogm-{item.Iface}-{item.Page:x4}"), vid, pid, null, 0, null, "OGM 8K",
            item.Iface == 3 && page is { } p ? p : item.Page, item.Iface == 3 && usage is { } u ? u : item.Usage, item.Iface)).ToList();
    }

    private const string CmdPath = "ogm-3-ff0a";

    private static WaizowlProvider Provider(FakeReceiver fake, List<HidDeviceInfo> entries)
    {
        fake.Entries = entries;
        return new WaizowlProvider(fake, fake.Clock, nativeWriteErrorsAsNegative: false);
    }

    // A provider kept across polls whose transport is replaced (Python's self.use).
    private sealed class Switchable : IHidTransport
    {
        public FakeReceiver Current = new();
        public IReadOnlyList<HidDeviceInfo> Enumerate(ushort vendorId = 0, ushort productId = 0) => Current.Enumerate(vendorId, productId);
        public IHidDevice OpenPath(byte[] path) => Current.OpenPath(path);
    }
    private sealed class SharedClock(Switchable owner) : IClock { public double UnixSeconds => owner.Current.Clock.Now; }
    private static (Switchable Transport, WaizowlProvider Provider) Kept()
    {
        var transport = new Switchable();
        return (transport, new WaizowlProvider(transport, new SharedClock(transport), nativeWriteErrorsAsNegative: false));
    }
    private static void Use(Switchable transport, FakeReceiver fake, List<HidDeviceInfo> entries) { fake.Entries = entries; transport.Current = fake; }

    [Fact]
    public void NotifyFrameMatchesTheHubChecksum()
    {
        var frame = WaizowlProvider.MakeFrame(WaizowlProvider.CmdNotify);
        Assert.Equal(64, frame.Length);
        Assert.Equal(new byte[] { 0x41, 0x00, 0x81, 0x01 }, frame[..4]);
        Assert.Equal(0xDE, frame[63]);
        Assert.Equal(0xA1, frame.Sum(value => value) & 0xFF);
    }

    [Fact]
    public void DongleFrame() => Assert.Equal(0x1E, WaizowlProvider.MakeFrame(WaizowlProvider.CmdDongle)[63]);

    [Fact]
    public void CapturedNotifyReads46() => Assert.Equal(46, WaizowlProvider.ParseNotify(Notify46));

    [Fact]
    public void Levels0And100()
    {
        Assert.Equal(0, WaizowlProvider.ParseNotify(Notify(0)));
        Assert.Equal(100, WaizowlProvider.ParseNotify(Notify(100)));
    }

    [Fact]
    public void LevelAbove100IsRefused()
    {
        Assert.Null(WaizowlProvider.ParseNotify(Notify(101)));
        Assert.Null(WaizowlProvider.ParseNotify(Notify(0xFF)));
    }

    [Fact]
    public void Captured29PercentReplyWithADifferentLastByteIsRead()
    {
        // captured at 29 %: the last byte (0x2C) does not follow the request checksum rule
        byte[] reply = [0x41, 0x00, 0x8C, 0x01, 0x00, 0x00, 0x1D, 0x00, 0x01, 0x03, 0x06, .. new byte[52], 0x2C];
        Assert.Equal(64, reply.Length);
        Assert.Equal(29, WaizowlProvider.ParseNotify(reply));
    }

    [Fact]
    public void LastByteIsNotUsedToRefuseAReply()
    {
        var odd = Notify46.ToArray();
        odd[63] ^= 0x80;
        Assert.Equal(46, WaizowlProvider.ParseNotify(odd));
    }

    [Fact]
    public void ShortAndGarbageRepliesAreRefused()
    {
        Assert.Null(WaizowlProvider.ParseNotify([]));
        Assert.Null(WaizowlProvider.ParseNotify(Notify46[..20]));
        Assert.Null(WaizowlProvider.ParseNotify(Framed(0x42, 0, 0, 1, 0, 0, 50)));
        Assert.Null(WaizowlProvider.ParseNotify(Framed(0x41, 0, 0, 2, 0, 0, 50)));
    }

    [Fact]
    public void DongleStatus()
    {
        Assert.True(WaizowlProvider.ParseDongle(DongleAwake));
        Assert.False(WaizowlProvider.ParseDongle(Dongle(false)));
        Assert.Null(WaizowlProvider.ParseDongle(Notify46));
        Assert.Null(WaizowlProvider.ParseDongle([1, 0, 0x8C]));
    }

    [Fact]
    public async Task AwakeMouseIsReadOnTheCommandCollection()
    {
        var fake = new FakeReceiver(new() { [0x01] = [DongleAwake], [0x41] = [Notify46] });
        var output = await Provider(fake, Entries()).PollAsync();
        var status = Assert.Single(output);
        Assert.Equal(("waizowl:0728", "Waizowl OGM 8K", (int?)46, false, true, "waizowl", "mouse"),
            (status.Key, status.Name, status.Level, status.Charging, status.Online, status.Source, status.Kind));
        // the receiver has no charging flag: unknown, never "not charging"
        Assert.False(status.ChargingKnown);
        Assert.True(status.WakeOnInput);
        Assert.Equal(new[] { CmdPath }, fake.Sent.Select(item => item.Path).Distinct());
        Assert.All(fake.Sent, item => { Assert.Equal(0, item.Data[0]); Assert.Equal(65, item.Data.Length); });
    }

    [Fact]
    public async Task SleepingMouseKeepsItsLastLevelGreyed()
    {
        var fake = new FakeReceiver(new() { [0x01] = [DongleAwake, Dongle(false)], [0x41] = [Notify(80)] });
        var provider = Provider(fake, Entries());
        Assert.Equal(80, (await provider.PollAsync())[0].Level);
        var status = (await provider.PollAsync())[0];
        // Python also sets asleep=True here (#569); this DeviceStatus has no asleep field yet.
        Assert.Equal(((int?)80, false, false), (status.Level, status.Online, status.ChargingKnown));
        // asleep: the notify request is not sent
        Assert.Equal(new byte[] { 0x01, 0x41, 0x01 }, fake.Sent.Select(item => item.Data[1]));
    }

    [Fact]
    public async Task SilentReceiverGivesAnEmptyOfflineIcon()
    {
        var status = Assert.Single(await Provider(new FakeReceiver(), Entries()).PollAsync());
        Assert.Null(status.Level);
        Assert.False(status.Online);
    }

    [Fact]
    public async Task DeviceDisappearsMidPoll()
    {
        var status = Assert.Single(await Provider(new FakeReceiver(failRead: true), Entries()).PollAsync());
        Assert.False(status.Online);
        var provider = Provider(new FakeReceiver(failOpen: true), Entries());
        Assert.False((await provider.PollAsync())[0].Online);
        Assert.Contains("    open: gone", provider.Diagnostics);
    }

    [Fact]
    public async Task CableWithoutAKnownLevelSaysChargingLevelUnknown()
    {
        var fake = new FakeReceiver(new() { [0x01] = [Wired100] });
        var status = Assert.Single(await Provider(fake, Entries(pid: 0x07A2)).PollAsync());
        Assert.Equal(("waizowl:0728", "Waizowl OGM Pro V2", (int?)null, true, true, "mouse", "state.charging_level_unknown"),
            (status.Key, status.Name, status.Level, status.Charging, status.Online, status.Kind, status.UiMessage));
        Assert.Equal("charging (level not reported while charging)", status.Approx);
        Assert.Equal(Convert.ToHexString([0x01, 0x00, 0x81, 0x01]), Convert.ToHexString(Assert.Single(fake.Sent).Data[1..5]));
    }

    [Fact]
    public async Task Cable100IsNotShownTheReceiverLevelIs()
    {
        // the real sequence: 29 % on the receiver, 100 on the cable, 35 % back on the receiver
        var (transport, provider) = Kept();
        Use(transport, new FakeReceiver(new() { [0x01] = [DongleAwake], [0x41] = [Notify(29)] }), Entries());
        Assert.Equal(29, (await provider.PollAsync())[0].Level);
        Use(transport, new FakeReceiver(new() { [0x01] = [Wired100] }), Entries(pid: 0x07A2));
        var status = (await provider.PollAsync())[0];
        Assert.Equal(("waizowl:0728", (int?)29, true, true, "state.charging_was"), (status.Key, status.Level, status.Charging, status.Online, status.UiMessage));
        Assert.Equal(29, Assert.Single(status.UiParams).Value);
        Assert.Equal("level", Assert.Single(status.UiParams).Key);
        Assert.Equal("charging (about 29% before it was plugged in)", status.Approx);
        Use(transport, new FakeReceiver(new() { [0x01] = [DongleAwake], [0x41] = [Notify(35)] }), Entries());
        status = (await provider.PollAsync())[0];
        Assert.Equal(("waizowl:0728", (int?)35, false, ""), (status.Key, status.Level, status.Charging, status.UiMessage));
    }

    [Fact]
    public async Task CableAndReceiverGiveOneIconAndTheCableWins()
    {
        var fake = new FakeReceiver(new() { [0x01] = [Wired100] });
        var output = await Provider(fake, [.. Entries(pid: 0x0728), .. Entries(pid: 0x07A2)]).PollAsync();
        Assert.Equal(new[] { ("waizowl:0728", true) }, output.Select(status => (status.Key, status.Charging)));
        Assert.Single(fake.Sent); // the receiver is not asked
    }

    [Fact]
    public async Task SilentCableKeepsTheLastLevelGreyed()
    {
        var (transport, provider) = Kept();
        Use(transport, new FakeReceiver(new() { [0x01] = [DongleAwake], [0x41] = [Notify(70)] }), Entries());
        await provider.PollAsync();
        Use(transport, new FakeReceiver(), Entries(pid: 0x07A2));
        var output = await provider.PollAsync();
        Assert.Equal(new[] { ((int?)70, false) }, output.Select(status => (status.Level, status.Online)));
    }

    [Fact]
    public void WiredParser()
    {
        Assert.Equal(100, WaizowlProvider.ParseWiredNotify(Wired100));
        Assert.Null(WaizowlProvider.ParseWiredNotify(Wired(101)));
        Assert.Null(WaizowlProvider.ParseWiredNotify(Notify46));
        Assert.Null(WaizowlProvider.ParseWiredNotify(Wired100[..20]));
    }

    [Theory]
    [InlineData(0xFF00, 1)]
    [InlineData(0xFF0A, 2)]
    [InlineData(0, 1)] // Python's usage_page None: no page at all
    public async Task OnlyTheValidatedCollectionIsWritten(int page, int usage)
    {
        var fake = new FakeReceiver(new() { [0x01] = [DongleAwake], [0x41] = [Notify46] });
        var entries = Entries().Select(entry => entry with { UsagePage = (ushort)page, Usage = (ushort)usage }).ToList();
        Assert.Empty(await Provider(fake, entries).PollAsync());
        Assert.Empty(fake.Sent);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(0)]
    [InlineData(64)]
    public async Task ARefusedOrShortWriteReadsNothing(int result)
    {
        var fake = new Refused(result);
        var output = await Provider(fake, Entries()).PollAsync();
        Assert.Equal(new[] { ((int?)null, false) }, output.Select(status => (status.Level, status.Online)));
        Assert.Equal(0, fake.Reads);
    }

    [Fact]
    public async Task ANativeWriteErrorIsARefusedWrite()
    {
        // HidApiNative raises for hidapi's -1; Python's hidapi returns -1 (a refused write).
        var fake = new ThrowingWrite();
        fake.Entries = Entries();
        var provider = new WaizowlProvider(fake, fake.Clock, nativeWriteErrorsAsNegative: true);
        Assert.Equal(new[] { ((int?)null, false) }, (await provider.PollAsync()).Select(status => (status.Level, status.Online)));
        Assert.Contains("    write refused/short (-1)", provider.Diagnostics);
        Assert.Equal(0, fake.Reads);
    }

    private sealed class ThrowingWrite() : FakeReceiver(new() { [0x01] = [DongleAwake] })
    {
        public override int Write(ReadOnlySpan<byte> report) => throw new IOException("write failed");
    }

    private sealed class Padded() : FakeReceiver(new() { [0x01] = [DongleAwake], [0x41] = [Notify46] })
    {
        public override int Write(ReadOnlySpan<byte> report) { base.Write(report); return 66; }
    }

    [Fact]
    public async Task AWritePaddedToALongerOutputReportIsAccepted()
    {
        var fake = new Padded();
        Assert.Equal(new int?[] { 46 }, (await Provider(fake, Entries()).PollAsync()).Select(status => status.Level));
    }

    [Fact]
    public async Task OtherIdsAreLeftAlone()
    {
        var fake = new FakeReceiver(new() { [0x01] = [DongleAwake], [0x41] = [Notify46] });
        Assert.Empty(await Provider(fake, Entries(pid: 0x0729)).PollAsync());
        Assert.Empty(await Provider(fake, Entries(vid: 0x1916)).PollAsync());
        Assert.Empty(fake.Sent);
    }
}
