using System.Security.Cryptography;
using System.Text;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers.Generic;
using HaloBattery.Core.Transport;
using HaloBattery.Tests.Golden;
using Xunit;

namespace HaloBattery.Tests;

internal sealed class AuroraMouseClock : IClock
{
    public long Milliseconds { get; set; }
    public bool AdvanceDelays { get; set; } = true;
    public Action? OnTimeRead { get; set; }
    public Action? AfterDelay { get; set; }
    public List<double> Delays { get; } = [];
    public double UnixSeconds { get { double result = 1000 + Milliseconds / 1000d; OnTimeRead?.Invoke(); return result; } }
    public ValueTask DelayAsync(TimeSpan delay, CancellationToken cancellationToken = default)
    { cancellationToken.ThrowIfCancellationRequested(); Delays.Add(delay.TotalMilliseconds); if (AdvanceDelays) Milliseconds += (long)delay.TotalMilliseconds; AfterDelay?.Invoke(); return ValueTask.CompletedTask; }
}
internal sealed class AuroraMouseCaps : IGenericHidReportCaps
{
    public Dictionary<string, HidReportLengths?> Values { get; } = new(StringComparer.Ordinal);
    public List<byte[]> Calls { get; } = [];
    public Action? AfterGet { get; set; }
    public HidReportLengths? Get(byte[] path) { Calls.Add(path.ToArray()); var value = Values.GetValueOrDefault(Convert.ToHexString(path)); AfterGet?.Invoke(); return value; }
    public void Set(HidDeviceInfo d, int input = 0, int output = 0, int feature = 0) => Values[Convert.ToHexString(d.Path)] = new(input, output, feature);
}
internal sealed class AuroraMouseTransport(IEnumerable<HidReplayStep> script) : IHidTransport
{
    private readonly MockHidTransport inner = new(script);
    private readonly List<Exception> mismatches = [];
    public AuroraMouseClock Clock { get; } = new();
    public AuroraMouseCaps Caps { get; } = new();
    public bool AdvanceReadTime { get; set; } = true;
    public Action? AfterOpen { get; set; }
    public Action? AfterRead { get; set; }
    public Action? AfterSend { get; set; }
    public Action? AfterClose { get; set; }
    public Action<ushort>? AfterEnumerate { get; set; }
    private T Checked<T>(Func<T> operation) { try { return operation(); } catch (InvalidOperationException e) { mismatches.Add(e); throw; } }
    public IReadOnlyList<HidDeviceInfo> Enumerate(ushort vendorId = 0, ushort productId = 0)
    { var result = Checked(() => inner.Enumerate(vendorId, productId)); AfterEnumerate?.Invoke(vendorId); return result; }
    public IHidDevice OpenPath(byte[] path) { var result = new Device(Checked(() => inner.OpenPath(path)), this); AfterOpen?.Invoke(); return result; }
    public void Complete() { Assert.Empty(mismatches); inner.AssertComplete(); }
    private sealed class Device(IHidDevice inner, AuroraMouseTransport owner) : IHidDevice
    {
        private bool disposed;
        public int Write(ReadOnlySpan<byte> report) { byte[] copy = report.ToArray(); return owner.Checked(() => inner.Write(copy)); }
        public int SendFeatureReport(ReadOnlySpan<byte> report) { byte[] copy = report.ToArray(); var result = owner.Checked(() => inner.SendFeatureReport(copy)); owner.AfterSend?.Invoke(); return result; }
        public byte[] Read(int length, int timeoutMilliseconds)
        { var r = owner.Checked(() => inner.Read(length, timeoutMilliseconds)); if (owner.AdvanceReadTime) owner.Clock.Milliseconds += timeoutMilliseconds; owner.AfterRead?.Invoke(); return r; }
        public byte[] GetFeatureReport(byte id, int length) { var r = owner.Checked(() => inner.GetFeatureReport(id, length)); owner.AfterRead?.Invoke(); return r; }
        public void SetNonBlocking(bool value) => inner.SetNonBlocking(value);
        public byte[]? GetReportDescriptor(int maximumLength = 4096) => inner.GetReportDescriptor(maximumLength);
        public HidReportLengths? GetReportLengths() => inner.GetReportLengths();
        public void Dispose() { if (disposed) { var e = new InvalidOperationException("Duplicate cleanup."); owner.mismatches.Add(e); throw e; } disposed = true; owner.Checked(() => { inner.Dispose(); return 0; }); owner.AfterClose?.Invoke(); }
    }
}
internal static class AuroraMouseWire
{
    public static HidDeviceInfo Info(int vid, int pid, string path = "a", int page = 0xffff, int usage = 0, int iface = 2, string? product = null) => new(Encoding.UTF8.GetBytes(path), (ushort)vid, (ushort)pid, null, 0, null, product, (ushort)page, (ushort)usage, iface);
    public static HidDeviceInfo Maya(string path = "a", int pid = 0x001e) => Info(0x373e, pid, path);
    public static HidDeviceInfo Thorn(string path = "a", int pid = 0xf510, string? product = "LAMZU THORN") => Info(0x3554, pid, path, 0xff02, 2, 1, product);
    public static HidDeviceInfo Tachi(string path = "a") => Info(0x37b0, 0x000c, path);
    public static HidDeviceInfo Aurora(string path = "a", bool cable = false) => Info(0x3554, cable ? 0xfb09 : 0xfb08, path, 0xff02, 2, 1, cable ? "IO Aurora" : "IO Aurora Receiver");
    public static HidDeviceInfo Glorious(string path = "a", int pid = 0x2022, int page = 0xffa0) => Info(0x258a, pid, path, page, 1, 2);
    // Literal requests from tests/test_lamzu.py, test_io_aurora_safety.py and test_glorious.py.
    public static byte[] AuroraRequest(int length = 65) { var r = new byte[Math.Max(length, 7)]; new byte[] { 0, 0, 0, 2, 2, 0, 0x83 }.CopyTo(r, 0); return r; }
    public static byte[] AuroraReply(byte level = 75, byte charge = 0, byte status = 0xa1) { var r = new byte[65]; new byte[] { 0, status, 0, 2, 2, 0, 0x83, charge, level }.CopyTo(r, 0); return r; }
    public static byte[] CompxRequest() => Convert.FromHexString("0804000000000000000000000000000049");
    public static byte[] CompxReply(byte level = 42, byte charge = 0) { var r = new byte[17]; r[0] = 8; r[1] = 4; r[6] = level; r[7] = charge; r[16] = (byte)((0x55 - r[..16].Sum(b => b)) & 255); return r; }
    public static HidReplayStep Enum(ushort vid, params HidDeviceInfo[] infos) => new(HidReplayOperation.Enumerate) { VendorId = vid, Devices = infos };
    public static HidReplayStep Open(HidDeviceInfo d, string id = "a") => new(HidReplayOperation.OpenPath) { DeviceId = id, Request = d.Path };
    public static HidReplayStep Send(byte[]? request = null, int result = 65, string id = "a") => new(HidReplayOperation.SendFeatureReport) { DeviceId = id, Request = request ?? AuroraRequest(), Result = result };
    public static HidReplayStep Feature(byte[]? reply = null, int length = 65, byte report = 0, string id = "a") => new(HidReplayOperation.GetFeatureReport) { DeviceId = id, ReportId = report, Length = length, Response = reply ?? [] };
    public static HidReplayStep Write(int result = 17, string id = "a") => new(HidReplayOperation.Write) { DeviceId = id, Request = CompxRequest(), Result = result };
    public static HidReplayStep Read(byte[]? reply = null, int timeout = 250, string id = "a") => new(HidReplayOperation.Read) { DeviceId = id, Length = 17, TimeoutMilliseconds = timeout, Response = reply ?? [] };
    public static HidReplayStep Lengths(int input = 17, int output = 17, int feature = 17, string id = "a") => new(HidReplayOperation.GetReportLengths) { DeviceId = id, ReportLengths = new(input, output, feature) };
    public static HidReplayStep Close(string id = "a") => new(HidReplayOperation.Close) { DeviceId = id };
    public static void MayaQuery(List<HidReplayStep> s, HidDeviceInfo d, byte[]? reply, string id = "a") { s.Add(Open(d,id)); s.Add(Send(id:id)); if(reply is null) { for(int i=0;i<10;i++) s.Add(Feature(id:id)); } else s.Add(Feature(reply,id:id)); s.Add(Close(id)); }
    public static void ThornQuery(List<HidReplayStep> s, HidDeviceInfo d, byte[]? reply, string id = "a") { s.Add(Open(d,id)); s.Add(Read(timeout:30,id:id)); s.Add(Write(id:id)); s.Add(Read(reply,id:id)); s.Add(Close(id)); }
    public static void AuroraQuery(List<HidReplayStep> s, HidDeviceInfo d, byte[]? reply, string id = "a") { s.Add(Open(d,id)); s.Add(Lengths(id:id)); s.Add(Read(timeout:30,id:id)); s.Add(Write(id:id)); s.Add(Read(reply,id:id)); if(reply is null) s.Add(Feature(length:17,report:8,id:id)); s.Add(Close(id)); }
    public static void GloriousQuery(List<HidReplayStep> s, HidDeviceInfo d, byte[]? reply, string id = "a") { s.Add(Open(d,id)); for(int i=0;i<(reply is null?2:1);i++) { s.Add(Send(id:id)); s.Add(Feature(reply,id:id)); } s.Add(Close(id)); }
}
