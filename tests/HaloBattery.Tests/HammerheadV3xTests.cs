using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Localization;
using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Core.Providers.Vendors.Razer;
using HaloBattery.Core.Transport;
using HaloBattery.Tray.Notifications;

namespace HaloBattery.Tests;

// Port of tests/test_hammerhead_v3x.py (#579): the Hammerhead receiver path, fed through the
// real RazerProvider entry point with HID reports captured from Synapse.
public sealed class HammerheadV3xTests
{
    // Hardware vectors, checksums included, stay independent of the provider's frame builder.
    private static byte[] Frame(string prefix, string suffix)
    {
        var head = Convert.FromHexString(prefix.Replace(" ", ""));
        return [.. head, .. new byte[62 - head.Length], .. Convert.FromHexString(suffix.Replace(" ", ""))];
    }

    private static readonly byte[] LinkQuery = Frame("02 00 02 00 00 00 01 18 9a 01", "82 00");
    private static readonly byte[] LinkReply = Frame("02 02 02 00 00 00 03 18 9a 01 03 00", "83 00 00");
    private static readonly byte[] LevelQuery = Frame("02 00 03 00 00 00 00 07 80", "87 00");
    // Source: Synapse 4 --logProtocol protocol.log, response at 2026-11-25 14:55:59.450.
    // Left/right 0x5E is 94% each; the 93% in PR #579 was a separate read after closing Synapse.
    private static readonly byte[] LevelReply = Frame("02 02 03 00 00 00 02 07 80 5e 5e", "85 00 01");

    // Recompute the checksum so other values or wrong headers still pass the checksum check.
    private static byte[] Changed(byte[] reply, int offset, params byte[] values)
    {
        var result = reply.ToArray();
        values.CopyTo(result, offset);
        byte checksum = 0;
        for (int index = 3; index < 62; index++) checksum ^= result[index];
        result[62] = checksum;
        return result;
    }

    private sealed class Clock : IClock
    {
        public double Now = 1000;
        public double UnixSeconds => Now;
        public ValueTask DelayAsync(TimeSpan delay, CancellationToken cancellationToken = default) { Now += delay.TotalSeconds; return ValueTask.CompletedTask; }
    }

    // A fake receiver: send/get answers come from scripted functions (Python's mock side_effect).
    private sealed class Receiver : IHidTransport, IHidDevice
    {
        public readonly List<HidDeviceInfo> Entries;
        public readonly List<byte[]> Opened = [];
        public readonly List<byte[]> Sent = [];
        public readonly List<(byte Id, int Length)> Gets = [];
        public int Closes;
        public Func<byte[], int> OnSend = request => request.Length;
        public Func<int, byte[]> OnGet = _ => [];

        public Receiver()
        {
            HidDeviceInfo Entry(ushort page, string path) => new(System.Text.Encoding.ASCII.GetBytes(path), 0x1532, HammerheadV3XProtocol.ProductId, "test", 0, null, null, page, 1, 0);
            Entries = [Entry(0x000C, "consumer"), Entry(0xFF90, "other vendor"), Entry(0xFF82, "command")];
        }

        public void Script(params object?[] replies)
        {
            int next = 0;
            OnGet = _ => next < replies.Length ? Reply(replies[next++]) : throw new InvalidOperationException("no scripted reply");
        }
        public void Repeat(object? reply) => OnGet = _ => Reply(reply);
        private static byte[] Reply(object? value) => value switch { null => [], byte[] bytes => bytes, Exception error => throw error, _ => throw new InvalidOperationException() };
        public void Sends(params object[] results)
        {
            int count = 0;
            OnSend = _ => results[count++] switch { int value => value, Exception error => throw error, _ => throw new InvalidOperationException() };
        }

        public IReadOnlyList<HidDeviceInfo> Enumerate(ushort vendorId = 0, ushort productId = 0) => Entries.Where(entry => vendorId == 0 || entry.VendorId == vendorId).ToArray();
        public IHidDevice OpenPath(byte[] path) { Opened.Add(path); return this; }
        public int Write(ReadOnlySpan<byte> report) => throw new InvalidOperationException("no output reports");
        public int SendFeatureReport(ReadOnlySpan<byte> report) { var copy = report.ToArray(); Sent.Add(copy); return OnSend(copy); }
        public byte[] GetFeatureReport(byte reportId, int length) { Gets.Add((reportId, length)); return OnGet(Gets.Count - 1); }
        public byte[] Read(int length, int timeoutMilliseconds) => throw new InvalidOperationException();
        public void SetNonBlocking(bool nonBlocking) { }
        public byte[]? GetReportDescriptor(int maximumLength = 4096) => null;
        public HidReportLengths? GetReportLengths() => null;
        public void Dispose() => Closes++;
    }

    // A receiver whose reply is overwritten, so it answers only after the same request is resent.
    private sealed class ContendedReceiver(int answerOn = 2, int foreignOffset = 2, byte foreignValue = 0x7F)
    {
        public readonly List<byte[]> Requests = [];
        public int Send(byte[] request) { Requests.Add(request); return request.Length; }
        public byte[] Get()
        {
            var request = Requests[^1];
            var reply = request.SequenceEqual(LinkQuery) ? LinkReply : LevelReply;
            if (answerOn != 0 && Requests.Count(item => item.SequenceEqual(request)) >= answerOn) return reply;
            return Changed(reply, foreignOffset, foreignValue);
        }
        public void Attach(Receiver receiver) { receiver.OnSend = Send; receiver.OnGet = _ => Get(); }
    }

    private readonly Receiver device = new();
    private readonly Clock clock = new();

    public HammerheadV3xTests() => device.Script(LinkReply, LevelReply);

    private async Task<IReadOnlyList<DeviceStatus>> Poll(RazerProvider? provider = null) =>
        await (provider ?? new RazerProvider(device, clock)).PollAsync();

    private static void Equal(IEnumerable<byte[]> expected, IEnumerable<byte[]> actual) =>
        Assert.Equal(expected.Select(Convert.ToHexString), actual.Select(Convert.ToHexString));

    [Fact]
    public async Task ReportsCapturedBatteryFromTheExactCollection()
    {
        var status = Assert.Single(await Poll());
        Assert.Equal((HammerheadV3XProtocol.DeviceName, 94, "headset"), (status.Name, status.Level, status.Kind));
        Assert.Equal(("razer:0a64:test", "razer"), (status.Key, status.Source));
        Assert.Equal((false, true, true), (status.Charging, status.ChargingKnown, status.Online));
        Assert.Equal("command", System.Text.Encoding.ASCII.GetString(Assert.Single(device.Opened)));
        Assert.Equal(1, device.Closes);
        Equal([LinkQuery, LevelQuery], device.Sent);
        Assert.Equal(new[] { ((byte)2, 65), ((byte)2, 65) }, device.Gets);
    }

    [Fact]
    public void ProtocolBuildsTheCapturedQueries()
    {
        Assert.Equal(LinkQuery, HammerheadV3XProtocol.BuildRequest(0x02, HammerheadV3XProtocol.Link, [0x01]));
        Assert.Equal(LevelQuery, HammerheadV3XProtocol.BuildRequest(0x03, HammerheadV3XProtocol.Battery, []));
        Assert.Equal(0x80, HammerheadV3XProtocol.Checksum([.. LinkReply.AsSpan(0, 10), .. new byte[52], 0x80, 0, 0]));
    }

    [Fact]
    public async Task ConnectedEarbudsShowANormalTooltipAndLowBatteryAlert()
    {
        // Feed the receiver's level through the real tooltip and notification flow.
        device.Script(LinkReply, Changed(LevelReply, 9, 19, 84));
        var status = Assert.Single(await Poll());
        Assert.Equal($"{HammerheadV3XProtocol.DeviceName}: 19%", Localizer.Tooltip(new Localizer().Describe(status)));
        var delivered = new List<BatteryNotification>();
        new BatteryNotificationManager(NSubstitute.Substitute.For<IUserNotificationState>(), delivered.Add).Process(status, new NotificationOptions(Low: 20));
        Assert.Equal($"{HammerheadV3XProtocol.DeviceName}: 19% left. Time to charge.", Assert.Single(delivered).Text);
    }

    [Fact]
    public async Task DoesNotOpenOtherCollections()
    {
        device.Entries.RemoveAt(device.Entries.Count - 1);
        Assert.Empty(await Poll());
        Assert.Empty(device.Opened);
    }

    [Theory]
    [InlineData(3, 90, 82, 82)]
    [InlineData(1, 100, 15, 100)]
    [InlineData(2, 15, 0, 0)]
    [InlineData(3, 0xFF, 57, 57)]
    [InlineData(3, 0xFF, 0xFF, null)]
    [InlineData(3, 101, 57, null)]
    public async Task UsesOnlyConnectedEarbudsAndAcceptsZeroAndFull(int link, int left, int right, int? expected)
    {
        // FF means no level. A real value out of range is not shown.
        device.Script(Changed(LinkReply, 10, (byte)link), Changed(LevelReply, 9, (byte)left, (byte)right));
        var statuses = await Poll();
        Assert.Equal(expected is null ? Array.Empty<int?>() : new[] { expected }, statuses.Select(status => status.Level));
    }

    [Fact]
    public async Task DisconnectedDoesNotRequestBatteryOrKeepALevel()
    {
        var provider = new RazerProvider(device, clock);
        Assert.Single(await Poll(provider));
        device.Sent.Clear();
        device.Script(Changed(LinkReply, 10, 0));
        Assert.Empty(await Poll(provider));
        Equal([LinkQuery], device.Sent);
        Assert.Contains("  Hammerhead link: 01 00 00", provider.Diagnostics);
    }

    public static TheoryData<string> Unrelated => new() { "none", "one", "short63", "zeros65", "status1", "tid4", "size1", "command83", "length65" };
    private static object? UnrelatedReply(string name) => name switch
    {
        "none" => null,
        "one" => new byte[] { 0x02 },
        "short63" => LevelReply[..63],
        "zeros65" => new byte[65],
        "status1" => Changed(LevelReply, 1, 1),
        "tid4" => Changed(LevelReply, 2, 4),
        "size1" => Changed(LevelReply, 6, 1),
        "command83" => Changed(LevelReply, 8, 0x83),
        "length65" => (byte[])[.. LevelReply[..62], 0, 0, 0],
        _ => throw new ArgumentOutOfRangeException(nameof(name)),
    };

    [Theory]
    [MemberData(nameof(Unrelated))]
    public async Task RefusesShortOrUnrelatedReplies(string name)
    {
        // After a valid link, ignore a level with a wrong id, status, length or checksum;
        // replies to other requests are never taken as a valid level, however many come.
        var reply = UnrelatedReply(name);
        device.OnGet = index => index == 0 ? LinkReply : reply as byte[] ?? []; // Gets counts from this poll's first read
        Assert.Empty(await Poll());
    }

    [Fact]
    public async Task RetriesABusyReadWithoutResendingTheCommand()
    {
        device.Script(Changed(LinkReply, 1, 1), LinkReply, LevelReply[..64]);
        Assert.Equal(new int?[] { 94 }, (await Poll()).Select(status => status.Level));
        Equal([LinkQuery, LevelQuery], device.Sent);
    }

    [Theory]
    [InlineData(2, 0x7F)]
    [InlineData(7, 0x0F)]
    [InlineData(8, 0x03)]
    public async Task ResendsAfterThreeForeignReplies(int offset, int value)
    {
        // A different transaction, command class or command id, for both queries.
        var receiver = new ContendedReceiver(foreignOffset: offset, foreignValue: (byte)value);
        receiver.Attach(device);
        Assert.Equal(new int?[] { 94 }, (await Poll()).Select(status => status.Level));
        Equal([LinkQuery, LinkQuery, LevelQuery, LevelQuery], receiver.Requests);
        Assert.Equal(8, device.Gets.Count);
    }

    [Fact]
    public async Task AcceptsAReplyToTheLastAllowedSend()
    {
        // Both queries succeed when the receiver answers the last allowed resend.
        var receiver = new ContendedReceiver(answerOn: 3);
        receiver.Attach(device);
        Assert.Equal(new int?[] { 94 }, (await Poll()).Select(status => status.Level));
        Equal([LinkQuery, LinkQuery, LinkQuery, LevelQuery, LevelQuery, LevelQuery], receiver.Requests);
        Assert.Equal(14, device.Gets.Count);
    }

    [Fact]
    public async Task ForeignRepliesCannotCauseUnboundedResends()
    {
        // Another app overwriting the reply buffer forever still ends after three sends, nine reads.
        var receiver = new ContendedReceiver(answerOn: 0);
        receiver.Attach(device);
        Assert.Empty(await Poll());
        Equal([LinkQuery, LinkQuery, LinkQuery], receiver.Requests);
        Assert.Equal(9, device.Gets.Count);
        Assert.Equal(1, device.Closes);
    }

    public static TheoryData<string> Invalid => new() { "busy", "none", "short63", "size1", "length65" };

    [Theory]
    [MemberData(nameof(Invalid))]
    public async Task BusyOrInvalidRepliesDoNotCauseResends(string name)
    {
        // Busy, missing, short, wrong-length or bad-checksum replies are not contention.
        byte[] reply = name switch
        {
            "busy" => Changed(LinkReply, 1, 1),
            "none" => [],
            "short63" => LinkReply[..63],
            "size1" => Changed(LinkReply, 6, 1),
            _ => [.. LinkReply[..62], 0, 0, 0],
        };
        device.Repeat(reply);
        Assert.Empty(await Poll());
        Equal([LinkQuery], device.Sent);
        Assert.Equal(3, device.Gets.Count);
    }

    [Theory]
    [InlineData(new[] { 63 }, 0)]
    [InlineData(new[] { 64, 63 }, 3)]
    public async Task ShortWriteStopsInitialSendOrResend(int[] sends, int reads)
    {
        // A short write stops at once; no reads follow a failed resend.
        device.Sends(sends.Cast<object>().ToArray());
        device.Repeat(Changed(LinkReply, 2, 4));
        Assert.Empty(await Poll());
        Equal(Enumerable.Repeat(LinkQuery, sends.Length), device.Sent);
        Assert.Equal(reads, device.Gets.Count);
    }

    [Fact]
    public async Task DeviceRemovedDuringResendClosesHandle()
    {
        // A receiver removed during a resend is handled and its handle closed.
        device.Sends(64, new IOException("receiver removed"));
        device.Repeat(Changed(LinkReply, 2, 4));
        var provider = new RazerProvider(device, clock);
        Assert.Empty(await Poll(provider));
        Assert.Equal(2, device.Sent.Count);
        Assert.Equal(3, device.Gets.Count);
        Assert.Equal(1, device.Closes);
        Assert.Contains("  Hammerhead HID: receiver removed", provider.Diagnostics);
    }

    [Fact]
    public async Task DeviceRemovedMidPollClosesHandle()
    {
        device.Script(LinkReply, new IOException("receiver removed"));
        Assert.Empty(await Poll());
        Assert.Equal(1, device.Closes);
    }
}
