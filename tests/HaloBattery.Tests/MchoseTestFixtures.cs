using System.Text;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Core.Transport;
using HaloBattery.Tests.Golden;

namespace HaloBattery.Tests;

internal sealed class MchoseTestClock : IClock
{
    public long Milliseconds { get; set; }
    public double UnixSeconds => 1000 + Milliseconds / 1000d;
    public double MonotonicSeconds => Milliseconds / 1000d;
    public List<double> Delays { get; } = [];
    public ValueTask DelayAsync(TimeSpan delay, CancellationToken cancellationToken = default)
    { cancellationToken.ThrowIfCancellationRequested(); Delays.Add(delay.TotalMilliseconds); Milliseconds += (long)delay.TotalMilliseconds; return ValueTask.CompletedTask; }
}
internal sealed class MchoseTestTransport(IEnumerable<HidReplayStep> steps) : IHidTransport
{
    private readonly MockHidTransport inner = new(steps);
    public MchoseTestClock Clock { get; } = new();
    public Action? AfterRead { get; set; }
    public IReadOnlyList<HidDeviceInfo> Enumerate(ushort vendorId = 0, ushort productId = 0) => inner.Enumerate(vendorId, productId);
    public IHidDevice OpenPath(byte[] path) => new Device(inner.OpenPath(path), this);
    public void Complete() => inner.AssertComplete();
    private sealed class Device(IHidDevice device, MchoseTestTransport owner) : IHidDevice
    {
        public int Write(ReadOnlySpan<byte> report) => device.Write(report);
        public int SendFeatureReport(ReadOnlySpan<byte> report) => device.SendFeatureReport(report);
        public byte[] GetFeatureReport(byte id, int length) => device.GetFeatureReport(id, length);
        public byte[] Read(int length, int timeoutMilliseconds)
        {
            var result = device.Read(length, timeoutMilliseconds); if (result.Length == 0) owner.Clock.Milliseconds += timeoutMilliseconds;
            owner.AfterRead?.Invoke(); return result;
        }
        public void SetNonBlocking(bool value) => device.SetNonBlocking(value);
        public byte[]? GetReportDescriptor(int maximumLength = 4096) => device.GetReportDescriptor(maximumLength);
        public HidReportLengths? GetReportLengths() => device.GetReportLengths();
        public void Dispose() => device.Dispose();
    }
}
internal sealed class MchoseFakeActivity : IKeyboardActivityGate
{
    public bool IsActive { get; set; } = true;
    public bool StartResult { get; set; } = true;
    public int Starts, Closes, Disposals;
    public byte[][] Configured { get; private set; } = [];
    public List<double> Held { get; } = [];
    public event Action? Wake;
    public int Subscribers => Wake?.GetInvocationList().Length ?? 0;
    public void Configure(IEnumerable<byte[]> paths) => Configured = paths.Select(path => path.ToArray()).ToArray();
    public bool Start(CancellationToken token = default) { token.ThrowIfCancellationRequested(); Interlocked.Increment(ref Starts); return StartResult; }
    public bool Active() => IsActive;
    public void Hold(double seconds) => Held.Add(seconds);
    public void Close() => Interlocked.Increment(ref Closes);
    public void Dispose() { Interlocked.Increment(ref Disposals); Close(); }
    public void Signal() => Wake?.Invoke();
}
internal static class MchoseTestWire
{
    public static HidDeviceInfo Info(int vid, int pid, int page, int usage, int iface = 1, string path = "fixture", string product = "fixture") => new(Encoding.ASCII.GetBytes(path), (ushort)vid, (ushort)pid, null, 0, null, product, (ushort)page, (ushort)usage, iface);
    public static byte[] Packet(int length, params byte[] prefix) { var result = new byte[length]; prefix.CopyTo(result, 0); return result; }
    public static byte[] KbReply(byte level = 100, byte flags = 1)
    { var result = Packet(20, 0x13, 0x4a, 1, 0, 2, level, flags); result[19] = (byte)(result[..19].Sum(value => value) & 255); return result; }
    public static byte[] GlwReply(byte level = 83, bool charging = false, int size = 56, bool reportId = false)
    {
        var result = Packet(Math.Max(64, 8 + size), 0xaa, 5, 0, 0, (byte)size, 0, 0, 0);
        if (size >= 33) result[40] = (byte)(level | (charging ? 128 : 0));
        result[3] = (byte)((size + result[8..(8 + size)].Sum(value => value)) & 255);
        return reportId ? [0, .. result] : result;
    }
    public static HidReplayStep Enumerate(ushort vid, params HidDeviceInfo[] infos) => new(HidReplayOperation.Enumerate) { VendorId = vid, Devices = infos };
    public static HidReplayStep Open(HidDeviceInfo info, string id = "device") => new(HidReplayOperation.OpenPath) { DeviceId = id, Request = info.Path };
    public static HidReplayStep Send(byte[] request, string id = "device") => new(HidReplayOperation.Write) { DeviceId = id, Request = request, Result = request.Length };
    public static HidReplayStep Read(int length, int timeout, byte[]? response = null, string id = "device") => new(HidReplayOperation.Read) { DeviceId = id, Length = length, TimeoutMilliseconds = timeout, Response = response ?? [] };
    public static HidReplayStep Mode(string id = "device") => new(HidReplayOperation.SetNonBlocking) { DeviceId = id, NonBlocking = true };
    public static HidReplayStep Close(string id = "device") => new(HidReplayOperation.Close) { DeviceId = id };
    public static List<HidReplayStep> Start(ushort vid, HidDeviceInfo info) => [Enumerate(vid, info), Open(info), Mode()];
    // mchose_kb.py enumerates its sorted VENDORS: the shared Compx id 3554 first, then 41E4 (#612)
    public static List<HidReplayStep> KbEnumerate(params HidDeviceInfo[] infos) => [Enumerate(0x3554), Enumerate(0x41e4, infos)];
    public static List<HidReplayStep> KbStart(HidDeviceInfo info) => [.. KbEnumerate(info), Open(info), Mode()];
    // three attempts, each read until the 0.15 s deadline (two 100 ms reads that return nothing)
    public static IEnumerable<HidReplayStep> KbSilent() => Enumerable.Range(0, 3).SelectMany(_ => new[] { Send(KbRequest()), Read(20, 100), Read(20, 100) });
    public static byte[] KbRequest() => Convert.FromHexString("134a01000000000000000000000000000000005e");
    public static byte[] GlwRequest() => Packet(65, 0, 0x55, 5, 0, 56, 56, 0, 0, 0);
}

