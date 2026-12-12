using System.Text;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Transport;
using HaloBattery.Tests.Golden;

namespace HaloBattery.Tests;

internal sealed class SteelSeriesTestClock : IClock
{
    public long Milliseconds { get; set; }
    public List<double> Delays { get; } = [];
    public Action? AfterDelay { get; set; }
    public double UnixSeconds => 1000 + Milliseconds / 1000d;
    public ValueTask DelayAsync(TimeSpan delay, CancellationToken cancellationToken = default)
    { cancellationToken.ThrowIfCancellationRequested(); Delays.Add(delay.TotalMilliseconds); Milliseconds += (long)delay.TotalMilliseconds; AfterDelay?.Invoke(); return ValueTask.CompletedTask; }
}
internal sealed class SteelSeriesTestTransport(IEnumerable<HidReplayStep> steps) : IHidTransport
{
    private readonly MockHidTransport inner = new(steps);
    public SteelSeriesTestClock Clock { get; } = new();
    public Action? AfterOpen { get; set; }
    public Action? AfterRead { get; set; }
    public Action? AfterWrite { get; set; }
    public Action? AfterClose { get; set; }
    public IReadOnlyList<HidDeviceInfo> Enumerate(ushort vendorId = 0, ushort productId = 0) => inner.Enumerate(vendorId, productId);
    public IHidDevice OpenPath(byte[] path) { var d = new Device(inner.OpenPath(path), this); AfterOpen?.Invoke(); return d; }
    public void Complete() => inner.AssertComplete();
    private sealed class Device(IHidDevice device, SteelSeriesTestTransport owner) : IHidDevice
    {
        public int Write(ReadOnlySpan<byte> report) { var n = device.Write(report); owner.AfterWrite?.Invoke(); return n; }
        public int SendFeatureReport(ReadOnlySpan<byte> report) => device.SendFeatureReport(report);
        public byte[] GetFeatureReport(byte id, int length) => device.GetFeatureReport(id, length);
        public byte[] Read(int length, int timeoutMilliseconds)
        { var r = device.Read(length, timeoutMilliseconds); owner.Clock.Milliseconds += timeoutMilliseconds; owner.AfterRead?.Invoke(); return r; }
        public void SetNonBlocking(bool value) => device.SetNonBlocking(value);
        public byte[]? GetReportDescriptor(int maximumLength = 4096) => device.GetReportDescriptor(maximumLength);
        public HidReportLengths? GetReportLengths() => device.GetReportLengths();
        public void Dispose() { device.Dispose(); owner.AfterClose?.Invoke(); }
    }
}
internal static class SteelSeriesTestWire
{
    public static HidDeviceInfo Info(int pid = 0x2244, int page = 0xffc0, int iface = 3, string path = "a", int usage = 1) =>
        new(Encoding.UTF8.GetBytes(path), 0x1038, (ushort)pid, null, 0, null, "fixture", (ushort)page, (ushort)usage, iface);
    public static byte[] Packet(int length, params byte[] prefix) { var r = new byte[length]; prefix.CopyTo(r, 0); return r; }
    public static byte[] Direct(byte level = 31, byte power = 8, byte charging = 8)
    { var r = Packet(64, 1, 0xb0, 0, 0, 1, 0, level, 100); r[14] = power; r[15] = charging; return r; }
    public static byte[] Battery(byte level = 87, byte charging = 8) => Packet(64, 7, 0xb7, level, 100, charging);
    public static byte[] Power(byte state = 8) => Packet(64, 7, 0xb5, 0, 0, state);
    public static HidReplayStep Enum(params HidDeviceInfo[] infos) => new(HidReplayOperation.Enumerate) { VendorId = 0x1038, Devices = infos };
    public static HidReplayStep Open(HidDeviceInfo info, string id = "a") => new(HidReplayOperation.OpenPath) { DeviceId = id, Request = info.Path };
    public static HidReplayStep Mode(string id = "a") => new(HidReplayOperation.SetNonBlocking) { DeviceId = id, NonBlocking = true };
    public static HidReplayStep Write(byte[] request, int? result = null, string id = "a") => new(HidReplayOperation.Write) { DeviceId = id, Request = request, Result = result ?? request.Length };
    public static HidReplayStep Read(byte[]? response = null, string id = "a", int timeout = 0) => new(HidReplayOperation.Read) { DeviceId = id, Length = 64, TimeoutMilliseconds = timeout, Response = response ?? [] };
    public static HidReplayStep Close(string id = "a") => new(HidReplayOperation.Close) { DeviceId = id };
    public static void EliteOpen(List<HidReplayStep> steps, params HidDeviceInfo[] infos)
    { foreach (var d in infos) { string id = Encoding.UTF8.GetString(d.Path); steps.Add(Open(d, id)); steps.Add(Mode(id)); } }
    public static void EliteClose(List<HidReplayStep> steps, params HidDeviceInfo[] infos)
    { foreach (var d in infos) steps.Add(Close(Encoding.UTF8.GetString(d.Path))); }
}
