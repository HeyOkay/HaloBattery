using System.Collections.Concurrent;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Core.Transport;

namespace HaloBattery.Tests;

public sealed class HidChargeSignalTests
{
    [Fact]
    public async Task Halo96SignalsOnlyFreshTransitionsFromTheSelectedReceiver()
    {
        var info = BhPortTransport.Info(0x19f5, 0x3247, "halo", 0x000c, 1, 1, NuphyProvider.Halo96Product);
        var fixture = new BhPortTransport(info);
        var transport = new PassiveTransport(fixture);
        double now = 0;
        using var provider = new NuphyProvider(transport, monotonicSeconds: () => Volatile.Read(ref now));
        var changes = new ConcurrentQueue<DeviceStatus>();
        provider.ChargeChanged += changes.Enqueue;
        Assert.Empty(await provider.PollAsync());
        await transport.SendAsync(Halo96(0x07, 0x08, 0x10, 0x00));
        var initial = Assert.Single(await provider.PollAsync());
        Assert.Equal(0, initial.Level);
        Assert.False(initial.Charging);
        await transport.SendAsync(Halo96(
            0x0f, 0x07, 0x0e, 0x15, 0x00, // invalid 101%
            0x0f, 0x07, 0x0e, 0x14, 0x00, // charging, 100%
            0x0f, 0x07, 0x0e, 0x13, 0x00, // level change only
            0x07, 0x0e, 0x13, 0x00));
        Assert.Equal(new[] { initial with { Level = 100, Charging = true }, initial with { Level = 99 } }, changes.ToArray());
        Assert.Equal(2, fixture.Enumerated.Count);
        Assert.Empty(fixture.Opened);

        Volatile.Write(ref now, NuphyProvider.Halo96SampleLifetimeSeconds + 1);
        await transport.SendAsync(Halo96(0x0f, 0x07, 0x08, 0x12, 0x00));
        fixture.Infos.Clear();
        Assert.Empty(await provider.PollAsync());
        await transport.SendAsync(Halo96(0x07, 0x08, 0x12, 0x00));
        Assert.Equal(2, changes.Count);
    }

    [Fact]
    public async Task BarracudaSignalsTheChargerWithOnlyTheHeadsetsOwnLevelUntilLinkReset()
    {
        var fixture = new Golden.RazerBarracudaAdapters.Fixture(true);
        var transport = new PassiveTransport(fixture);
        var provider = new BarracudaXProvider(transport, fixture.Clock, new(), listen: true, monotonicSeconds: () => 0);
        var changes = new ConcurrentQueue<DeviceStatus>();
        provider.ChargeChanged += changes.Enqueue;
        fixture.Script(Enumerable.Repeat(3975, 7).ToArray());
        try
        {
            var initial = Assert.Single(await provider.PollAsync());
            Assert.False(initial.Charging);
            var steps = fixture.Steps.Count;
            var truncated = Notification(0x2a, 1);
            truncated[2]++;
            await transport.SendAsync(
                [1, 0x80, 14, 0x50, 0x49], truncated, Notification(0x2a, 2), Notification(0x2a, 0),
                Notification(0x2a, 1), Notification(0x2a, 1),
                Notification(0x21, 80), Notification(0x2a, 0),
                Notification(0x20, 0), Notification(0x2a, 1));
            Assert.Equal(new[] { initial with { Level = null, Charging = true }, initial with { Level = 80 } }, changes.ToArray());
            Assert.Equal(steps, fixture.Steps.Count);
        }
        finally
        {
            fixture.Entries = [];
            await provider.PollAsync();
        }
    }

    private static byte[][] Halo96(params byte[] usages) => usages.Select(usage => new byte[] { 3, usage, 0 }).ToArray();
    private static byte[] Notification(byte id, byte value) =>
        [1, 0x80, 14, 0x50, 0x49, 8, 0, 0, 0, 0, 0, 4, 0, id, 2, 1, value];

    // The first open is the existing passive reader. Any other I/O goes to the poll fixture.
    private sealed class PassiveTransport(IHidTransport poll) : IHidTransport, IHidDevice
    {
        private readonly BlockingCollection<Func<byte[]>> queue = new();
        private int opens;
        public IReadOnlyList<HidDeviceInfo> Enumerate(ushort vendorId = 0, ushort productId = 0) => poll.Enumerate(vendorId, productId);
        public IHidDevice OpenPath(byte[] path) => Interlocked.Increment(ref opens) == 1 ? this : poll.OpenPath(path);
        public Task SendAsync(params byte[][] reports)
        {
            foreach (var report in reports) queue.Add(() => report);
            // The next read proves the previous report and its synchronous callbacks have completed.
            var drained = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            queue.Add(() => { drained.TrySetResult(); return []; });
            return drained.Task.WaitAsync(TimeSpan.FromSeconds(5));
        }
        public byte[] Read(int length, int timeoutMilliseconds) => queue.TryTake(out var next, timeoutMilliseconds) ? next() : [];
        public int Write(ReadOnlySpan<byte> report) => throw new InvalidOperationException();
        public int SendFeatureReport(ReadOnlySpan<byte> report) => throw new InvalidOperationException();
        public byte[] GetFeatureReport(byte reportId, int length) => throw new InvalidOperationException();
        public void SetNonBlocking(bool nonBlocking) => throw new InvalidOperationException();
        public byte[]? GetReportDescriptor(int maximumLength = 4096) => throw new InvalidOperationException();
        public HidReportLengths? GetReportLengths() => throw new InvalidOperationException();
        public void Dispose() => queue.Dispose();
    }
}
