using System.Text;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers.Generic;
using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Core.Transport;
using HaloBattery.Tests.Golden;

namespace HaloBattery.Tests;

internal sealed class AsusTestClock : IClock
{
    public long Milliseconds { get; set; }
    public List<double> Delays { get; } = [];
    public Action? AfterDelay { get; set; }
    public double UnixSeconds => 1000 + Milliseconds / 1000d;
    public ValueTask DelayAsync(TimeSpan delay, CancellationToken cancellationToken = default)
    { cancellationToken.ThrowIfCancellationRequested(); Delays.Add(delay.TotalMilliseconds); Milliseconds += (long)delay.TotalMilliseconds; AfterDelay?.Invoke(); return ValueTask.CompletedTask; }
}
internal sealed class AsusTestTransport(IEnumerable<HidReplayStep> steps) : IHidTransport
{
    private readonly MockHidTransport inner = new(steps);
    public AsusTestClock Clock { get; } = new();
    public Action? AfterRead { get; set; }
    public AsusProvider Provider(IGenericHidReportCaps? caps = null) => new(this, Clock, caps);
    public IReadOnlyList<HidDeviceInfo> Enumerate(ushort vendorId = 0, ushort productId = 0) => inner.Enumerate(vendorId, productId);
    public IHidDevice OpenPath(byte[] path) => new Device(inner.OpenPath(path), this);
    public void Complete() => inner.AssertComplete();
    private sealed class Device(IHidDevice device, AsusTestTransport owner) : IHidDevice
    {
        public int Write(ReadOnlySpan<byte> report) => device.Write(report);
        public int SendFeatureReport(ReadOnlySpan<byte> report) => device.SendFeatureReport(report);
        public byte[] GetFeatureReport(byte id, int length) { var result = device.GetFeatureReport(id, length); owner.AfterRead?.Invoke(); return result; }
        public byte[] Read(int length, int timeoutMilliseconds) { var result = device.Read(length, timeoutMilliseconds); owner.AfterRead?.Invoke(); return result; }
        public void SetNonBlocking(bool value) => device.SetNonBlocking(value);
        public byte[]? GetReportDescriptor(int maximumLength = 4096) => device.GetReportDescriptor(maximumLength);
        public HidReportLengths? GetReportLengths() => device.GetReportLengths();
        public void Dispose() => device.Dispose();
    }
}
internal static class AsusTestWire
{
    public static HidDeviceInfo Info(int pid, int iface = 0, int page = 0xff01, int usage = 1, string path = "fixture", string product = "ASUS fixture") => new(Encoding.UTF8.GetBytes(path), 0x0b05, (ushort)pid, null, 0, null, product, (ushort)page, (ushort)usage, iface);
    public static HidDeviceInfo Receiver(string instance, int page, int pid = 0x1ace, int usage = 1)
    {
        int col = page switch { 0xff02 => 1, 0xff00 => 2, _ => 3 };
        return Info(pid, 2, page, usage, $@"\\?\hid#vid_0b05&pid_{pid:x4}&mi_02&col{col:00}#7&{instance}&0&000{col}#{{guid}}");
    }
    public static byte[] Packet(int length, params byte[] prefix) { var result = new byte[length]; prefix.CopyTo(result, 0); return result; }
    public static byte[] Mouse(byte level, bool charging = false, bool reportId = false)
    { var result = Packet(64, 0x12, 7); result[4] = level; result[9] = charging ? (byte)1 : (byte)0; return reportId ? [0, .. result] : result; }
    public static byte[] OmniMouse(byte level, bool charging = false) => [3, .. Mouse(level, charging)[..63]];
    public static byte[] Keyboard(byte level, int index = 6, bool charging = false)
    { var result = Packet(64, 2, 0x12, 1); result[index] = level; result[9] = charging ? (byte)1 : (byte)0; return result; }
    public static byte[] Pairs(params ushort[] pids)
    { var result = Packet(64, 1, 0xa0, 0, (byte)pids.Length, 0); for (int i = 0; i < pids.Length; i++) { result[5 + i * 4] = (byte)pids[i]; result[6 + i * 4] = (byte)(pids[i] >> 8); } return result; }
    public static byte[] Headset(int mv, byte state = 3, bool tuf = false)
    {
        var result = Packet(64, 0xff, tuf ? (byte)0x12 : (byte)0x1b, 5, 0xfe, 0x0c, 4, 0x1f, 0x0b, 1, state, 5);
        result[11] = (byte)mv; result[12] = (byte)(mv >> 8); result[13] = 0x40; return result;
    }
    public static byte[] FeatureRequest(bool tuf = false) => tuf ? Packet(64, 0xff, 7, 0, 0xfd, 4, 0x0c, 0xf1, 2, 1) : Packet(64, 0xff, 8, 0, 0xfd, 4, 0x12, 0xf1, 3, 0x52, 1);
    public static HidReplayStep Enumerate(params HidDeviceInfo[] infos) => new(HidReplayOperation.Enumerate) { VendorId = 0x0b05, Devices = infos };
    public static HidReplayStep Open(HidDeviceInfo info, string id = "device") => new(HidReplayOperation.OpenPath) { DeviceId = id, Request = info.Path };
    public static HidReplayStep Mode(bool value, string id = "device") => new(HidReplayOperation.SetNonBlocking) { DeviceId = id, NonBlocking = value };
    public static HidReplayStep Write(byte[] request, string id = "device") => new(HidReplayOperation.Write) { DeviceId = id, Request = request, Result = request.Length };
    public static HidReplayStep SendFeature(bool tuf = false, string id = "device") => new(HidReplayOperation.SendFeatureReport) { DeviceId = id, Request = FeatureRequest(tuf), Result = 64 };
    public static HidReplayStep Read(int length, int timeout, byte[]? response = null, string id = "device") => new(HidReplayOperation.Read) { DeviceId = id, Length = length, TimeoutMilliseconds = timeout, Response = response ?? [] };
    public static HidReplayStep Feature(byte[]? response = null, string id = "device") => new(HidReplayOperation.GetFeatureReport) { DeviceId = id, Length = 64, ReportId = 0xff, Response = response ?? [] };
    public static HidReplayStep Close(string id = "device") => new(HidReplayOperation.Close) { DeviceId = id };
    public static void Ask(List<HidReplayStep> steps, HidDeviceInfo info, byte[] request, byte[] response, string id = "device")
    { steps.Add(Open(info, id)); steps.Add(Mode(true, id)); steps.Add(Read(request.Length, 0, id: id)); steps.Add(Mode(false, id)); steps.Add(Write(request, id)); steps.Add(Read(request.Length, 300, response, id)); steps.Add(Close(id)); }
    public static void FeatureQuery(List<HidReplayStep> steps, HidDeviceInfo info, byte[] response, bool tuf = false, string id = "device")
    { steps.Add(Open(info, id)); steps.Add(SendFeature(tuf, id)); steps.Add(Feature(response, id)); steps.Add(Close(id)); }
}
