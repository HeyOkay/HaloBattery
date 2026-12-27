using System.Collections.Concurrent;
using System.Text;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers.Generic;
using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Core.Transport;
using Xunit;

namespace HaloBattery.Tests;

// Glorious Model I 2 Wireless (#883): a listen-only reader. The receiver pushes 06 FB <percent> <toggle> 00 00 00 00
// on interface-1 FF00:FF00; nothing is ever written. The collection list is the #883 reporter's Diagnostics.
public sealed class GloriousModelI2Tests
{
    private const string Vendor = "i2-if1-ff00-ff00";
    private static HidDeviceInfo[] ReporterLayout() =>
    [
        ScriptedHidTransport.Info("i2-if0-0001-0006", 0x093a, 0x821d, 0x0001, 0x0006, 0, "Model I 2 Wireless"),
        ScriptedHidTransport.Info(Vendor, 0x093a, 0x821d, 0xff00, 0xff00, 1, "Model I 2 Wireless"),
        ScriptedHidTransport.Info("i2-if1-ff00-0001", 0x093a, 0x821d, 0xff00, 0x0001, 1, "Model I 2 Wireless"),
        ScriptedHidTransport.Info("i2-if1-0001-0002", 0x093a, 0x821d, 0x0001, 0x0002, 1, "Model I 2 Wireless"),
        ScriptedHidTransport.Info("i2-if1-000c-0001", 0x093a, 0x821d, 0x000c, 0x0001, 1, "Model I 2 Wireless"),
        ScriptedHidTransport.Info("i2-if1-0001-0080", 0x093a, 0x821d, 0x0001, 0x0080, 1, "Model I 2 Wireless"),
    ];
    private static readonly HidDeviceInfo CableInfo = ScriptedHidTransport.Info("i2-cable-if1-ff00-ff00", 0x093a, 0x821a, 0xff00, 0xff00, 1, "Model I 2");
    private static byte[] Frame(int percent, int toggle = 0) => [6, 0xfb, (byte)percent, (byte)toggle, 0, 0, 0, 0];
    private static readonly byte[] Trailing = [6, 0, 0, 0, 0, 0, 0, 0];

    [Theory]
    [InlineData(new byte[] { 6, 0xfb, 100, 0, 0, 0, 0, 0 }, 100)]
    [InlineData(new byte[] { 6, 0xfb, 55, 1, 0, 0, 0, 0 }, 55)]
    [InlineData(new byte[] { 6, 0xfb, 0, 0 }, 0)]
    [InlineData(new byte[] { 6, 0xfb, 101, 0, 0, 0, 0, 0 }, null)]
    [InlineData(new byte[] { 6, 0, 0, 0, 0, 0, 0, 0 }, null)]
    [InlineData(new byte[] { 6, 0xf9, 0x80, 1, 0, 0, 0, 0 }, null)]
    [InlineData(new byte[] { 6, 0xf6, 2, 0, 0, 0, 0, 0 }, null)]
    [InlineData(new byte[] { 4, 0xfb, 50, 0, 0, 0, 0, 0 }, null)]
    [InlineData(new byte[] { 6, 0xfb }, null)]
    [InlineData(new byte[0], null)]
    public void OnlyABatteryFrameGivesALevel(byte[] report, int? level) => Assert.Equal(level, GloriousModelI2Provider.ParseFrame(report));

    [Fact]
    public async Task TheReportersReceiverIsHeardOnItsVendorCollectionOnlyAndNeverWrittenTo()
    {
        var rig = new Rig(ReporterLayout(), new FixedCaps(8, 0, 0));
        rig.Device(Vendor).Push(Frame(100, 1), Trailing);
        var status = await rig.FirstStatus();
        Assert.Equal(("glorious:model-i-2", "Glorious Model I 2 Wireless", (int?)100, false, true, "glorious", "mouse", true),
            (status.Key, status.Name, status.Level, status.Charging, status.Online, status.Source, status.Kind, status.ChargingKnown));
        // The trailing zero frame did not overwrite the level; the next battery frame does.
        rig.Device(Vendor).Push(Frame(97));
        await Rig.Until(() => rig.Device(Vendor).Pending == 0, "the second frame to be read");
        await Rig.Until(async () => (await rig.Provider.PollAsync()).Single().Level == 97, "97 %");
        Assert.Equal([Vendor], rig.Transport.OpenedPaths());   // one handle, kept across polls
        Assert.Equal(0, rig.Device(Vendor).Writes);
        Assert.Contains(rig.Provider.Diagnostics, line => line.Contains("input=8 output=0 feature=0", StringComparison.Ordinal));
        Assert.Contains(rig.Provider.Diagnostics, line => line.Contains("last 06 fb 61 00 00 00 00 00", StringComparison.Ordinal));
    }

    [Fact]
    public async Task TheToggleByteIsNotCharging()
    {
        var rig = new Rig(ReporterLayout(), new FixedCaps(8, 0, 0));
        rig.Device(Vendor).Push(Frame(42, 1));
        var status = await rig.FirstStatus();
        Assert.Equal(((int?)42, false), (status.Level, status.Charging));
    }

    [Fact]
    public async Task NothingIsShownBeforeTheFirstFrame()
    {
        var rig = new Rig(ReporterLayout(), new FixedCaps(8, 0, 0));
        Assert.Empty(await rig.Provider.PollAsync());
        Assert.Contains(rig.Provider.Diagnostics, line => line.Contains("no battery report yet", StringComparison.Ordinal));
        Assert.Equal([Vendor], rig.Transport.OpenedPaths());
    }

    [Theory]
    [InlineData(64)]
    [InlineData(7)]
    [InlineData(9)]
    public async Task ACollectionWithAnotherInputLengthIsNotOpened(int input)
    {
        var rig = new Rig(ReporterLayout(), new FixedCaps(input, 0, 0));
        rig.Device(Vendor).Push(Frame(80));
        Assert.Empty(await rig.Provider.PollAsync());
        Assert.Empty(rig.Transport.OpenedPaths());
        Assert.Contains(rig.Provider.Diagnostics, line => line.Contains($"its input report is {input} bytes", StringComparison.Ordinal));
    }

    [Fact]
    public async Task UnknownReportLengthsStillListen()
    {
        var rig = new Rig(ReporterLayout(), new FixedCaps(null));
        rig.Device(Vendor).Push(Frame(64));
        Assert.Equal(64, (await rig.FirstStatus()).Level);
    }

    [Theory]
    [InlineData(0x821d, 0, 0xff00, 0xff00)]   // interface 0
    [InlineData(0x821d, 1, 0xff00, 0x0001)]   // other usage
    [InlineData(0x821d, 1, 0xff01, 0xff00)]   // other page
    [InlineData(0x821b, 1, 0xff00, 0xff00)]   // Bluetooth id
    [InlineData(0x822d, 1, 0xff00, 0xff00)]   // Model O 2 receiver, left out
    [InlineData(0x821a, 1, 0xff00, 0xff00)]   // cable alone
    [InlineData(0x522c, 1, 0xff00, 0xff00)]   // another PixArt receiver
    public async Task NoOtherCollectionOrIdIsOpened(int pid, int iface, int page, int usage)
    {
        var rig = new Rig([ScriptedHidTransport.Info("x", 0x093a, (ushort)pid, (ushort)page, (ushort)usage, iface)], new FixedCaps(8, 0, 0));
        rig.Device("x").Push(Frame(80));
        Assert.Empty(await rig.Provider.PollAsync());
        Assert.Empty(rig.Transport.OpenedPaths());
    }

    [Fact]
    public async Task OnItsCableTheLastLevelHeardIsShownCharging()
    {
        var rig = new Rig(ReporterLayout(), new FixedCaps(8, 0, 0));
        rig.Device(Vendor).Push(Frame(61));
        await rig.FirstStatus();
        rig.Transport.Add(CableInfo);
        rig.Clock.Now += 600;   // no frame while the cable is in, however long
        var status = Assert.Single(await rig.Provider.PollAsync());
        Assert.Equal(((int?)61, true, true, "state.charging_was"), (status.Level, status.Charging, status.Online, status.UiMessage));
        Assert.Equal(61, status.UiParams["level"]);
        Assert.Equal([Vendor], rig.Transport.OpenedPaths());   // the cable is never opened
        rig.Transport.Remove(CableInfo);
        // Unplugged with nothing new heard: 61 % is from before the charge, so no level until the next frame.
        var waiting = Assert.Single(await rig.Provider.PollAsync());
        Assert.Equal(((int?)null, false, true, false, "state.pending"), (waiting.Level, waiting.Charging, waiting.Online, waiting.ChargingKnown, waiting.UiMessage));
    }

    [Fact]
    public async Task UnpluggedWithinNinetySecondsOfTheLastFrameTheOldLevelIsNotShownAsCurrent()
    {
        // #902 review: plug in and unplug while the last receiver frame is still under 90 s old, before any new frame.
        var rig = new Rig(ReporterLayout(), new FixedCaps(8, 0, 0));
        rig.Device(Vendor).Push(Frame(61));
        await rig.FirstStatus();
        rig.Transport.Add(CableInfo);
        Assert.True(Assert.Single(await rig.Provider.PollAsync()).Charging);
        rig.Clock.Now += 30;
        rig.Transport.Remove(CableInfo);
        var waiting = Assert.Single(await rig.Provider.PollAsync());
        Assert.Equal(((int?)null, false, false, "state.pending"), (waiting.Level, waiting.Charging, waiting.ChargingKnown, waiting.UiMessage));
        Assert.Contains(rig.Provider.Diagnostics, line => line.Contains("the level from before charging is out of date", StringComparison.Ordinal));
        rig.Clock.Now += 20;
        Assert.Null(Assert.Single(await rig.Provider.PollAsync()).Level);   // still nothing new: still no level
        // The first frame after the unplug is shown as current.
        rig.Device(Vendor).Push(Frame(66));
        var fresh = await rig.FirstStatus();
        Assert.Equal(((int?)66, false, true, true), (fresh.Level, fresh.Charging, fresh.Online, fresh.ChargingKnown));
        Assert.Equal(0, rig.Device(Vendor).Writes);
    }

    [Fact]
    public async Task WithNoFrameAfterUnpluggingTheIconWaitsThenGoes()
    {
        var rig = new Rig(ReporterLayout(), new FixedCaps(8, 0, 0));
        rig.Device(Vendor).Push(Frame(40));
        await rig.FirstStatus();
        rig.Transport.Add(CableInfo);
        await rig.Provider.PollAsync();
        rig.Transport.Remove(CableInfo);
        Assert.Equal("state.pending", Assert.Single(await rig.Provider.PollAsync()).UiMessage);
        rig.Clock.Now += 390;   // 90 s fresh + 300 s asleep, counted from the unplug
        Assert.Equal("state.pending", Assert.Single(await rig.Provider.PollAsync()).UiMessage);
        rig.Clock.Now += 1;
        Assert.Empty(await rig.Provider.PollAsync());
        Assert.Contains(rig.Provider.Diagnostics, line => line.Contains("with no battery report since: asleep or off", StringComparison.Ordinal));
    }

    [Fact]
    public async Task WithoutTheCableARecentFrameIsStillCurrent()
    {
        // Positive case: no cable ever seen, a 30 s old frame still shows its level.
        var rig = new Rig(ReporterLayout(), new FixedCaps(8, 0, 0));
        rig.Device(Vendor).Push(Frame(58));
        await rig.FirstStatus();
        rig.Clock.Now += 30;
        var status = Assert.Single(await rig.Provider.PollAsync());
        Assert.Equal(((int?)58, true, true), (status.Level, status.Online, status.ChargingKnown));
    }

    [Fact]
    public async Task OnItsCableWithNoLevelHeardItIsChargingWithAnUnknownLevel()
    {
        var rig = new Rig([.. ReporterLayout(), CableInfo], new FixedCaps(8, 0, 0));
        var status = Assert.Single(await rig.Provider.PollAsync());
        Assert.Equal(((int?)null, true, "state.charging_level_unknown"), (status.Level, status.Charging, status.UiMessage));
    }

    [Fact]
    public async Task ASilentMouseIsGreyedForFiveMinutesThenDropped()
    {
        var rig = new Rig(ReporterLayout(), new FixedCaps(8, 0, 0));
        rig.Device(Vendor).Push(Frame(70));
        await rig.FirstStatus();
        double heard = rig.Clock.Now;
        rig.Clock.Now = heard + GloriousModelI2Provider.FreshSeconds;
        Assert.True(Assert.Single(await rig.Provider.PollAsync()).Online);
        rig.Clock.Now = heard + GloriousModelI2Provider.FreshSeconds + 1;
        var asleep = Assert.Single(await rig.Provider.PollAsync());
        Assert.Equal(((int?)70, false, false, true, false), (asleep.Level, asleep.Online, asleep.Charging, asleep.Asleep, asleep.ChargingKnown));
        rig.Clock.Now = heard + GloriousModelI2Provider.FreshSeconds + GloriousModelI2Provider.AsleepKeepSeconds;
        Assert.Single(await rig.Provider.PollAsync());
        rig.Clock.Now += 1;
        Assert.Empty(await rig.Provider.PollAsync());
    }

    [Fact]
    public async Task UnpluggingTheReceiverClosesTheHandleAndForgetsTheLevel()
    {
        var rig = new Rig(ReporterLayout(), new FixedCaps(8, 0, 0));
        var first = rig.Device(Vendor);
        first.Push(Frame(88));
        await rig.FirstStatus();
        rig.Transport.Clear();
        Assert.Empty(await rig.Provider.PollAsync());
        await Rig.Until(() => first.Disposed == 1, "the handle to close");
        rig.Transport.Add(ReporterLayout());
        var second = rig.Device(Vendor, fresh: true);
        Assert.Empty(await rig.Provider.PollAsync());   // the old 88 % is not shown again
        Assert.Equal([Vendor, Vendor], rig.Transport.OpenedPaths());
        second.Push(Frame(87));
        Assert.Equal(87, (await rig.FirstStatus()).Level);
    }

    [Fact]
    public async Task WithNoPollForTheLeaseTheListenerClosesItsHandle()
    {
        var rig = new Rig(ReporterLayout(), new FixedCaps(8, 0, 0));
        var device = rig.Device(Vendor);
        device.Push(Frame(50));
        await rig.FirstStatus();
        rig.Clock.Now += GloriousModelI2Provider.ListenLeaseSeconds + 1;
        await Rig.Until(() => device.Disposed == 1, "the idle listener to close its handle");
        var fresh = rig.Device(Vendor, fresh: true);
        await rig.Provider.PollAsync();   // the next poll opens a new one
        Assert.Equal([Vendor, Vendor], rig.Transport.OpenedPaths());
        Assert.Equal(0, device.Writes + fresh.Writes);
    }

    [Fact]
    public async Task AReadErrorStopsTheListenerAndTheNextPollStartsAgain()
    {
        var rig = new Rig(ReporterLayout(), new FixedCaps(8, 0, 0));
        var device = rig.Device(Vendor);
        device.Push(Frame(73));
        await rig.FirstStatus();
        device.Fail = new IOException("device gone");
        await Rig.Until(() => device.Disposed == 1, "the failed listener to close");
        var fresh = rig.Device(Vendor, fresh: true);
        var status = Assert.Single(await rig.Provider.PollAsync());
        Assert.Equal(73, status.Level);   // same receiver path: the level heard before is kept
        Assert.Contains(rig.Provider.Diagnostics, line => line.Contains("listener stopped: device gone", StringComparison.Ordinal));
        Assert.Equal([Vendor, Vendor], rig.Transport.OpenedPaths());
        Assert.Equal(0, fresh.Writes);
    }

    private sealed class FixedCaps(int? input, int output = 0, int feature = 0) : IGenericHidReportCaps
    {
        public HidReportLengths? Get(byte[] path) => input is int value ? new(value, output, feature) : null;
    }

    private sealed class MonotonicClock : IClock
    {
        private double now = 5000;
        public double Now { get => Volatile.Read(ref now); set => Volatile.Write(ref now, value); }
        public double UnixSeconds => Now;
        public ValueTask DelayAsync(TimeSpan delay, CancellationToken cancellationToken = default) { Now += delay.TotalSeconds; return ValueTask.CompletedTask; }
    }

    /// <summary>A pushed-report device: reads take queued reports and wait briefly when there are none. Any write
    /// counts in <see cref="Writes"/>, which every test expects to stay 0.</summary>
    private sealed class PushDevice : IHidDevice
    {
        private readonly ConcurrentQueue<byte[]> reports = new();
        private int writes, disposed;
        public volatile Exception? Fail;
        public int Writes => Volatile.Read(ref writes);
        public int Disposed => Volatile.Read(ref disposed);
        public int Pending => reports.Count;
        public void Push(params byte[][] items) { foreach (var item in items) reports.Enqueue(item); }
        public int Write(ReadOnlySpan<byte> report) { Interlocked.Increment(ref writes); return report.Length; }
        public int SendFeatureReport(ReadOnlySpan<byte> report) { Interlocked.Increment(ref writes); return report.Length; }
        public byte[] GetFeatureReport(byte reportId, int length) { Interlocked.Increment(ref writes); return []; }
        public byte[] Read(int length, int timeoutMilliseconds)
        {
            if (Fail is { } error) throw error;
            if (reports.TryDequeue(out var report)) return report;
            Thread.Sleep(5); return [];
        }
        public void SetNonBlocking(bool nonBlocking) { }
        public byte[]? GetReportDescriptor(int maximumLength = 4096) => null;
        public HidReportLengths? GetReportLengths() => null;
        public void Dispose() => Interlocked.Increment(ref disposed);
    }

    private sealed class PushTransport(IEnumerable<HidDeviceInfo> devices) : IHidTransport
    {
        private readonly object gate = new();
        private readonly List<HidDeviceInfo> present = [.. devices];
        private readonly Dictionary<string, PushDevice> byPath = new(StringComparer.Ordinal);
        private readonly List<byte[]> opened = [];
        public IReadOnlyList<HidDeviceInfo> Enumerate(ushort vendorId = 0, ushort productId = 0)
        { lock (gate) return present.Where(d => (vendorId == 0 || d.VendorId == vendorId) && (productId == 0 || d.ProductId == productId)).ToArray(); }
        public IHidDevice OpenPath(byte[] path) { lock (gate) { opened.Add(path.ToArray()); return Device(Encoding.ASCII.GetString(path)); } }
        public PushDevice Device(string path, bool fresh = false)
        { lock (gate) { if (fresh || !byPath.TryGetValue(path, out var device)) byPath[path] = device = new(); return device; } }
        public string[] OpenedPaths() { lock (gate) return opened.Select(p => Encoding.ASCII.GetString(p)).ToArray(); }
        public void Add(params HidDeviceInfo[] infos) { lock (gate) present.AddRange(infos); }
        public void Remove(HidDeviceInfo info) { lock (gate) present.Remove(info); }
        public void Clear() { lock (gate) present.Clear(); }
    }

    private sealed class Rig
    {
        public readonly MonotonicClock Clock = new();
        public readonly PushTransport Transport;
        public readonly GloriousModelI2Provider Provider;
        public Rig(IEnumerable<HidDeviceInfo> devices, IGenericHidReportCaps caps)
        { Transport = new(devices); Provider = new(Transport, Clock, caps); }
        public PushDevice Device(string path, bool fresh = false) => Transport.Device(path, fresh);
        /// <summary>Polls until the listener has heard a frame (the background thread reads it within milliseconds).</summary>
        public async Task<DeviceStatus> FirstStatus()
        {
            DeviceStatus? found = null;
            await Until(async () => (found = (await Provider.PollAsync()).SingleOrDefault()) is { Level: not null }, "a battery frame to be heard");
            return found!;
        }
        public static Task Until(Func<bool> condition, string what) => Until(() => Task.FromResult(condition()), what);
        public static async Task Until(Func<Task<bool>> condition, string what)
        {
            var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(30);
            while (!await condition())
            {
                if (DateTime.UtcNow > deadline) throw new TimeoutException("Timed out waiting for " + what);
                await Task.Delay(20);
            }
        }
    }
}
