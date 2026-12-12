using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Core.Providers.Vendors.Shared;
using HaloBattery.Core.Transport;
using static HaloBattery.Tests.BhFixtures;

namespace HaloBattery.Tests;

// Reply deadlines run on a monotonic clock (PR #1 review, providers part B item 3). The wall
// clock here jumps an hour forward every time it is read, as after a time resync; a deadline
// computed from it ended before the first read. The injected monotonic source only advances by
// the time the fake reads take, so the reply that arrives on the second read is still taken.
public sealed class MonotonicDeadlineTests
{
    private sealed class Monotonic { public double Now = 50; public double Read() => Now; }

    private sealed class JumpingWallClock(Monotonic mono) : IClock
    {
        private double now = 1_700_000_000;
        public double UnixSeconds => now += 3600;
        public ValueTask DelayAsync(TimeSpan delay, CancellationToken cancellationToken = default)
        { cancellationToken.ThrowIfCancellationRequested(); mono.Now += delay.TotalSeconds; return ValueTask.CompletedTask; }
    }

    private sealed class SlowDevice(Monotonic mono, params byte[][] reads) : IHidDevice, IHyperXInputReportDevice
    {
        public Queue<byte[]> Reads { get; } = new(reads);
        public Queue<byte[]> Features { get; } = new();
        public Queue<byte[]> Inputs { get; } = new();
        public int Write(ReadOnlySpan<byte> report) => report.Length;
        public int SendFeatureReport(ReadOnlySpan<byte> report) => report.Length;
        public byte[] GetFeatureReport(byte reportId, int length) { mono.Now += .05; return Features.Count > 0 ? Features.Dequeue() : []; }
        public byte[] GetInputReport(byte reportId, int length) { mono.Now += .05; return Inputs.Count > 0 ? Inputs.Dequeue() : []; }
        public byte[] Read(int length, int timeoutMilliseconds)
        {
            mono.Now += timeoutMilliseconds / 1000.0;
            return Reads.Count > 0 ? Reads.Dequeue() : [];
        }
        public void SetNonBlocking(bool nonBlocking) { }
        public byte[]? GetReportDescriptor(int maximumLength = 4096) => null;
        public HidReportLengths? GetReportLengths() => null;
        public void Dispose() { }
    }

    private sealed class QueueTransport(HidDeviceInfo[] infos, params SlowDevice[] devices) : IHidTransport
    {
        private readonly Queue<SlowDevice> next = new(devices);
        public IReadOnlyList<HidDeviceInfo> Enumerate(ushort vendorId = 0, ushort productId = 0) =>
            infos.Where(d => vendorId == 0 || d.VendorId == vendorId).ToArray();
        public IHidDevice OpenPath(byte[] path) => next.Dequeue();
    }

    private static byte[] Empty => [];

    [Fact]
    public async Task CrocirisWaitsOnTheMonotonicClock()
    {
        var mono = new Monotonic();
        var device = new SlowDevice(mono, Empty, Empty, Bytes(0x55, 0x12, 2, 0, 1, 88, 0));
        var hid = new QueueTransport([Info(CrocirisProvider.VendorId, CrocirisProvider.ProductId, "c", 0xff0a, 0x0001)], device);
        var provider = new CrocirisProvider(hid, new JumpingWallClock(mono), nativeWriteErrorsAsNegative: false, monotonicSeconds: mono.Read);
        var found = Assert.Single(await provider.PollAsync());
        Assert.Equal((88, true), (found.Level!.Value, found.Charging));
    }

    [Fact]
    public async Task EvgaWaitsOnTheMonotonicClock()
    {
        var mono = new Monotonic();
        var device = new SlowDevice(mono);
        device.Features.Enqueue([]);
        device.Features.Enqueue(Bytes(0x00, 0xa1, 0x00, 0x00, 0x02, 0x00, 0x83, 0x00, 77));
        var hid = new QueueTransport([Info(EvgaProvider.VendorId, EvgaProvider.Cable, "e", 0xffff, 0x0000, 2)], device);
        var provider = new EvgaProvider(hid, new JumpingWallClock(mono), nativeWriteErrorsAsNegative: false, monotonicSeconds: mono.Read);
        Assert.Equal(77, Assert.Single(await provider.PollAsync()).Level);
    }

    [Fact]
    public async Task ScyroxAndSemicoWaitOnTheMonotonicClock()
    {
        var mono = new Monotonic();
        var frame = new byte[64]; (frame[0], frame[1], frame[3], frame[4], frame[5], frame[7], frame[20]) = (8, 1, 1, 2, 2, 3, 55);
        var scyrox = new QueueTransport([Info(ScyroxProvider.VendorId, ScyroxProvider.ProductId, "s", 0xff00, 0x0002)], new SlowDevice(mono, Empty, Empty, frame));
        Assert.Equal(55, Assert.Single(await new ScyroxProvider(scyrox, new JumpingWallClock(mono), nativeWriteErrorsAsNegative: false, monotonicSeconds: mono.Read).PollAsync()).Level);
        var semico = new QueueTransport([Info(SemicoProvider.VendorId, SemicoProvider.Dongle, "k", 0xff02, 0x0002, 0)],
            new SlowDevice(mono, Empty, Empty, Pad(Bytes(0xaa, 0x55, 0xcc, 0x33, 0x0e, 64, 1), 65)));
        Assert.Equal(64, Assert.Single(await new SemicoProvider(semico, new JumpingWallClock(mono), nativeWriteErrorsAsNegative: false, monotonicSeconds: mono.Read).PollAsync()).Level);
    }

    [Fact]
    public async Task HyperXHasteWaitsOnTheMonotonicClock()
    {
        var mono = new Monotonic();
        byte[] reply = [0x51, 0x00, 0x00, 0x03, 76, 0, .. new byte[59]];
        var hid = new QueueTransport([Info(HyperXHasteProvider.VendorId, HyperXHasteProvider.ReceiverPid, "h", 0xff00, 0x0001, 2)], new SlowDevice(mono, Empty, reply));
        Assert.Equal(76, Assert.Single(await new HyperXHasteProvider(hid, new JumpingWallClock(mono), monotonicSeconds: mono.Read).PollAsync()).Level);
    }

    [Fact]
    public async Task EndorfyWaitsOnTheMonotonicClock()
    {
        var mono = new Monotonic();
        var report = new byte[62]; report[0] = 0x07; report[1] = 9; report[2] = 0x80;
        new byte[] { 0x05, 0x5D, 0x05, 0x00, 0xD6, 0x0C, 0x00, 0x00, 64 }.CopyTo(report, 3);
        var device = new SlowDevice(mono); device.Inputs.Enqueue([]); device.Inputs.Enqueue(report);
        var hid = new QueueTransport([Info(EndorfyProvider.VendorId, EndorfyProvider.ProductId, "viro", EndorfyProvider.UsagePage, EndorfyProvider.Usage, 3)], device);
        Assert.Equal(64, Assert.Single(await new EndorfyProvider(hid, new JumpingWallClock(mono), monotonicSeconds: mono.Read).PollAsync()).Level);
    }

    [Fact]
    public async Task EvisionWaitsOnTheMonotonicClock()
    {
        var mono = new Monotonic();
        var reply = new byte[64]; reply[0] = 0x04; reply[3] = 0x1A; reply[8] = 66;
        var hid = new QueueTransport([Info(0x38EE, 0x000C, "akko", 0xFF1C, 0x0092, 1, "receiver")], new SlowDevice(mono, Empty, reply));
        Assert.Equal(66, Assert.Single(await new EvisionProvider(hid, new JumpingWallClock(mono), monotonicSeconds: mono.Read).PollAsync()).Level);
    }

    [Fact]
    public async Task CompxMiceWaitOnTheMonotonicClockInBothExchanges()
    {
        var mono = new Monotonic();
        var reply09 = new byte[17]; reply09[0] = 0x09; reply09[1] = 0x04; reply09[6] = 63;
        var sharkoon = new QueueTransport(
            [Info(0x260D, CompxMiceProvider.SharkoonPid, "cmd", 0xFF02, 0x0002, 1, "2.4G Receiver"), Info(0x260D, CompxMiceProvider.SharkoonPid, "rep", 0xFF01, 0x0000, 1, "2.4G Receiver")],
            new SlowDevice(mono), new SlowDevice(mono, Empty, reply09));
        Assert.Equal(63, Assert.Single(await new CompxMiceProvider(sharkoon, new JumpingWallClock(mono), monotonicSeconds: mono.Read).PollAsync()).Level);

        var reply08 = new byte[17]; reply08[0] = 0x08; reply08[1] = 0x04; reply08[6] = 71; reply08[7] = 1; reply08[8] = 0x0F; reply08[9] = 0xA0;
        reply08[16] = (byte)((0x55 - reply08[..16].Sum(b => b)) & 0xFF);
        var zenith = new QueueTransport([Info(0x260D, CompxMiceProvider.ZenithReceiverPid, "z", 0xFF02, 0x0002, 1, "2.4G Receiver")], new SlowDevice(mono, Empty, reply08));
        Assert.Equal(71, Assert.Single(await new CompxMiceProvider(zenith, new JumpingWallClock(mono), monotonicSeconds: mono.Read).PollAsync()).Level);
    }

    private sealed class SlowSerialPort(Monotonic mono) : IAtkN9SerialConnection
    {
        private int reads;
        public void ResetInputBuffer() { }
        public int Write(ReadOnlySpan<byte> request) => request.Length;
        public byte[] Read(int count)
        {
            mono.Now += .1;
            if (reads++ == 0) return [];
            var frame = new byte[AtkN9Provider.FrameSize]; frame[0] = 5; frame[2] = 3; frame[4] = 0x32; return frame;
        }
        public void Dispose() { }
    }

    [Fact]
    public void AtkN9WaitsOnTheMonotonicClock()
    {
        var mono = new Monotonic();
        var provider = new AtkN9Provider(AtkN9SerialTransport.FromTransport(new ScriptedHidTransport()), new JumpingWallClock(mono), mono.Read);
        Assert.NotNull(provider.Query(new SlowSerialPort(mono), 3));
    }

    [Fact]
    public void ASystemClockUsesTheStopwatchAndAScriptedClockDrivesTheDeadline()
    {
        var wall = new SystemClock();
        Assert.True(Math.Abs(ProviderMonotonic.Resolve(null, wall)() - ProviderMonotonic.Now()) < 60);
        Assert.True(Math.Abs(ProviderMonotonic.Resolve(null, null)() - ProviderMonotonic.Now()) < 60);
        var scripted = new BhFakeClock { UnixSeconds = 123 };
        Assert.Equal(123, ProviderMonotonic.Resolve(null, scripted)());
        Assert.Equal(7, ProviderMonotonic.Resolve(() => 7, scripted)());
    }
}
