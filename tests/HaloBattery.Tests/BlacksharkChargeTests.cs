using System.Threading.Channels;
using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Core.Providers.Vendors.Razer;
using HaloBattery.Core.Scheduling;
using HaloBattery.Core.Transport;
using static HaloBattery.Tests.Golden.RazerMainAdapters;

namespace HaloBattery.Tests;

public sealed class BlacksharkChargeTests
{
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(8);
    private static byte[] Report(byte value)
    {
        var b = new byte[64];
        b[0] = 2; b[1] = 0x0e; b[2] = 0x50; b[10] = 4;
        b[12] = 0x2a; b[13] = 2; b[14] = 1; b[15] = value;
        return b;
    }

    [Fact]
    public void SeparatesHintsFromSolicitedRepliesAndGarbage()
    {
        Assert.True(BlacksharkChargeReader.Decode(Report(1)));
        Assert.False(BlacksharkChargeReader.Decode(Report(0)));
        Assert.Null(BlacksharkProtocol.ParseReply(Report(1), 0x2a));
        Assert.Null(BlacksharkChargeReader.Decode(Report(2)));
        Assert.Null(BlacksharkChargeReader.Decode(new byte[64]));
        for (int length = 0; length < 64; length++)
            Assert.Null(BlacksharkChargeReader.Decode(Report(1).AsSpan(0, length)));
        foreach (int i in new[] { 0, 1, 2, 10, 12, 13, 14 })
        {
            var b = Report(1);
            b[i] = i switch { 13 => 1, 12 => 0x21, _ => 0 };
            Assert.Null(BlacksharkChargeReader.Decode(b));
        }
    }

    [Fact]
    public async Task GameWakesOnlyConfirmedReceiverAndCoalescesRepeats()
    {
        var hid = new Transport();
        hid.Fake.Entries = [Receiver(), Receiver("other", "B", 0x0556)];
        using var provider = new RazerProvider(hid, hid.Fake.Clock);
        using var polling = new PollingCoordinator([new(provider)]);
        polling.SetGamePolling(new());
        await polling.PollOnceAsync();
        var input = await hid.Next();
        await input.Send(0);
        Assert.Equal(2, hid.Fake.Opens);
        hid.Fake.PaCharge = 1;
        hid.Fake.PaBattery = 68;
        await input.Send(1, 1, 1);
        var snapshot = polling.Snapshot;
        Assert.Equal(["razer:0555:A"], snapshot.FreshKeys);
        Assert.Contains(snapshot.Statuses, s => s.Key == "razer:0555:A" && s.Charging && s.Level == 68);
        Assert.Contains(snapshot.Statuses, s => s.Key == "razer:0556:B" && !s.Charging && s.Level == 77);
        Assert.Equal(3, hid.Fake.Opens);
        hid.Fake.PaCharge = 0;
        await input.Send(0, 0);
        Assert.False(Assert.Single(polling.Snapshot.Statuses, s => s.Key == "razer:0555:A").Charging);
        Assert.Equal(4, hid.Fake.Opens);
        Assert.Equal(1, hid.Enumerations);
        Assert.Equal(["receiver", "other", "receiver", "receiver"], hid.Paths);
    }

    [Fact]
    public async Task MissedConfirmationCannotManufactureUnplugOrMarkPeersStale()
    {
        var hid = new Transport();
        hid.Fake.PaCharge = 1;
        using var provider = new RazerProvider(hid, hid.Fake.Clock);
        using var polling = new PollingCoordinator([new(provider)]);
        await polling.PollOnceAsync();
        var input = await hid.Next();
        var before = polling.Snapshot.Revision;
        hid.Fake.PaCharge = null;
        await input.Send(0);
        Assert.Equal(4, hid.Fake.Opens);
        Assert.Equal(before, polling.Snapshot.Revision);
        Assert.True(Assert.Single(polling.Snapshot.Statuses).Charging);
        Assert.Empty(polling.Snapshot.Errors);
        hid.Fake.PaCharge = 0;
        await input.Send(0);
        Assert.False(Assert.Single(polling.Snapshot.Statuses).Charging);
    }

    [Theory]
    [InlineData("disable")]
    [InlineData("suspend")]
    [InlineData("dispose")]
    [InlineData("unplug")]
    [InlineData("replace")]
    public async Task ClosesInputAndRejectsLateSignals(string reason)
    {
        var hid = new Transport();
        using var provider = new RazerProvider(hid, hid.Fake.Clock);
        using var polling = new PollingCoordinator([new(provider)]);
        await polling.PollOnceAsync();
        var old = await hid.Next();
        switch (reason)
        {
            case "disable": polling.SetProviderEnabled("razer", false); break;
            case "suspend": polling.Suspend(); break;
            case "dispose": polling.Dispose(); break;
            default:
                hid.Fake.Entries = reason == "replace" ? [Receiver("new")] : [];
                await polling.PollOnceAsync(force: true);
                break;
        }
        await old.Closed.Task.WaitAsync(Limit);
        Assert.False(old.Inbox.Writer.TryWrite(Report(1)));
        if (reason is "unplug" or "dispose") return;
        if (reason == "suspend") polling.Resume();
        if (reason == "disable") polling.SetProviderEnabled("razer", true);
        if (reason != "replace") await polling.PollOnceAsync(force: true);
        var current = await hid.Next();
        hid.Fake.PaCharge = 1;
        await current.Send(1);
        Assert.True(Assert.Single(polling.Snapshot.Statuses).Charging);
        Assert.Equal(reason == "replace" ? "new" : "receiver", hid.Paths.Last());
    }

    [Theory]
    [InlineData(0x0556, 3, 0xff00, 1)]
    [InlineData(0x0555, 2, 0xff00, 1)]
    [InlineData(0x0555, 3, 0xff14, 1)]
    [InlineData(0x0555, 3, 0xff00, 2)]
    public async Task NoListenerOnUnverifiedCollections(ushort pid, int iface, ushort page, ushort usage)
    {
        var hid = new Transport();
        hid.Fake.Entries = [Receiver(pid: pid) with { InterfaceNumber = iface, UsagePage = page, Usage = usage }];
        using var provider = new RazerProvider(hid, hid.Fake.Clock);
        using var polling = new PollingCoordinator([new(provider)]);
        await polling.PollOnceAsync();
        Assert.Empty(provider.ChargePaths);
        Assert.Single(polling.Snapshot.Statuses);
    }

    private static HidDeviceInfo Receiver(string path = "receiver", string serial = "A", ushort pid = 0x0555)
        => Entry(pid, path, iface: 3, page: 0xff00, usage: 1, serial: serial, vendor: 0x1532);

    private sealed class Transport : IHidTransport
    {
        public readonly Fixture Fake = new() { Pa = true, PaCharge = 0, Entries = [Receiver()] };
        public int Enumerations;
        public readonly List<string> Paths = [];
        private readonly Channel<Input> streams = Channel.CreateUnbounded<Input>();
        public Task<Input> Next() => streams.Reader.ReadAsync().AsTask().WaitAsync(Limit);
        public IReadOnlyList<HidDeviceInfo> Enumerate(ushort vendorId = 0, ushort productId = 0)
        {
            Enumerations++;
            return Fake.Enumerate(vendorId, productId);
        }
        public IHidDevice OpenPath(byte[] path)
        {
            Paths.Add(System.Text.Encoding.UTF8.GetString(path));
            return Fake.OpenPath(path);
        }
        public Stream OpenInputStream(byte[] path)
        {
            var input = new Input();
            streams.Writer.TryWrite(input);
            return input;
        }
    }

    private sealed class Input : MemoryStream
    {
        public readonly Channel<byte[]> Inbox = Channel.CreateUnbounded<byte[]>();
        private readonly Channel<bool> consumed = Channel.CreateUnbounded<bool>();
        public readonly TaskCompletionSource Closed = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public async Task Send(params byte[] flags)
        {
            foreach (var flag in flags) Assert.True(Inbox.Writer.TryWrite(Report(flag)));
            // A sentinel is consumed only after all previous confirmations return.
            Assert.True(Inbox.Writer.TryWrite([]));
            await consumed.Reader.ReadAsync().AsTask().WaitAsync(Limit);
        }
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken token = default)
        {
            while (true)
            {
                var bytes = await Inbox.Reader.ReadAsync(token);
                if (bytes.Length == 0) { consumed.Writer.TryWrite(true); continue; }
                bytes.CopyTo(buffer);
                return bytes.Length;
            }
        }
        protected override void Dispose(bool disposing)
        {
            Inbox.Writer.TryComplete();
            Closed.TrySetResult();
            base.Dispose(disposing);
        }
    }
}
