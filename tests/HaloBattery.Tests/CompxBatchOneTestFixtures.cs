using System.Text;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers.Generic;
using HaloBattery.Core.Transport;
using HaloBattery.Tests.Golden;
using Xunit;

namespace HaloBattery.Tests;

internal sealed class CompxBatchOneClock : IClock
{
    public long Milliseconds { get; set; }
    public int TimeProbeStepMilliseconds { get; set; }
    public Action? OnTimeRead { get; set; }
    public Action? AfterDelay { get; set; }
    public List<double> Delays { get; } = [];
    public double UnixSeconds { get { double result = 1000 + Milliseconds / 1000d; Milliseconds += TimeProbeStepMilliseconds; OnTimeRead?.Invoke(); return result; } }
    public ValueTask DelayAsync(TimeSpan delay, CancellationToken cancellationToken = default)
    { cancellationToken.ThrowIfCancellationRequested(); Delays.Add(delay.TotalMilliseconds); Milliseconds += (long)delay.TotalMilliseconds; AfterDelay?.Invoke(); return ValueTask.CompletedTask; }
}
internal sealed class CompxBatchOneCaps : IGenericHidReportCaps
{
    public Dictionary<string, HidReportLengths?> Values { get; } = new(StringComparer.Ordinal);
    public List<byte[]> Calls { get; } = [];
    public Action? AfterGet { get; set; }
    public HidReportLengths? Get(byte[] path)
    { Calls.Add(path.ToArray()); var value = Values.GetValueOrDefault(Convert.ToHexString(path)); AfterGet?.Invoke(); return value; }
    public void Set(HidDeviceInfo info, int input = 0, int output = 0, int feature = 0) => Values[Convert.ToHexString(info.Path)] = new(input, output, feature);
}
internal sealed class CompxBatchOneTransport(IEnumerable<HidReplayStep> script) : IHidTransport
{
    private readonly MockHidTransport inner = new(script);
    private readonly List<Exception> mismatches = [];
    public CompxBatchOneClock Clock { get; } = new();
    public CompxBatchOneCaps Caps { get; } = new();
    public bool AdvanceReadTime { get; set; } = true;
    public Action? AfterRead { get; set; }
    public Action? AfterOpen { get; set; }
    public Action? AfterClose { get; set; }
    public Action<ushort>? AfterEnumerate { get; set; }
    private T Checked<T>(Func<T> operation) { try { return operation(); } catch (InvalidOperationException e) { mismatches.Add(e); throw; } }
    public IReadOnlyList<HidDeviceInfo> Enumerate(ushort vendorId = 0, ushort productId = 0)
    { var result = Checked(() => inner.Enumerate(vendorId, productId)); AfterEnumerate?.Invoke(vendorId); return result; }
    public IHidDevice OpenPath(byte[] path) { var device = new Device(Checked(() => inner.OpenPath(path)), this); AfterOpen?.Invoke(); return device; }
    public void Complete() { Assert.Empty(mismatches); inner.AssertComplete(); }
    private sealed class Device(IHidDevice inner, CompxBatchOneTransport owner) : IHidDevice
    {
        private bool disposed;
        public int Write(ReadOnlySpan<byte> report) { byte[] copy = report.ToArray(); return owner.Checked(() => inner.Write(copy)); }
        public int SendFeatureReport(ReadOnlySpan<byte> report) { byte[] copy = report.ToArray(); return owner.Checked(() => inner.SendFeatureReport(copy)); }
        public byte[] Read(int length, int timeoutMilliseconds)
        { var result = owner.Checked(() => inner.Read(length, timeoutMilliseconds)); if (owner.AdvanceReadTime) owner.Clock.Milliseconds += timeoutMilliseconds; owner.AfterRead?.Invoke(); return result; }
        public byte[] GetFeatureReport(byte id, int length) { var result = owner.Checked(() => inner.GetFeatureReport(id, length)); owner.AfterRead?.Invoke(); return result; }
        public void SetNonBlocking(bool value) => inner.SetNonBlocking(value);
        public byte[]? GetReportDescriptor(int maximumLength = 4096) => inner.GetReportDescriptor(maximumLength);
        public HidReportLengths? GetReportLengths() => inner.GetReportLengths();
        public void Dispose()
        {
            if (disposed) { var error = new InvalidOperationException("Duplicate cleanup."); owner.mismatches.Add(error); throw error; }
            disposed = true; owner.Checked(() => { inner.Dispose(); return 0; }); owner.AfterClose?.Invoke();
        }
    }
}
internal static class CompxBatchOneWire
{
    public static HidDeviceInfo Info(int pid = 0xfa07, string path = "cmd", int page = 0xff02, int usage = 2, int iface = 1, int vid = 0x25a7) =>
        new(Encoding.UTF8.GetBytes(path), (ushort)vid, (ushort)pid, null, 0, null, "fixture", (ushort)page, (ushort)usage, iface);
    public static HidDeviceInfo ReplyInfo(int pid = 0xfa07) => Info(pid, "rep", 0xff01, 0);
    public static HidDeviceInfo R11(string path = "r11", int page = 0xff02, int usage = 2) => Info(0xfb44, path, page, usage, vid: 0x3554);
    public static byte[] Request() => Convert.FromHexString("0804000000000000000000000000000049");
    public static byte[] SumFrame(byte[] frame) { frame[16] = (byte)((0x55 - frame[..16].Sum(b => b)) & 255); return frame; }
    public static byte[] Areson(byte level = 8, byte charge = 0)
    { var r = new byte[17]; r[0] = 9; r[1] = 4; r[6] = level; r[7] = charge; return SumFrame(r); }
    public static byte[] Fantech(byte level = 64, byte charge = 0, int layout = 0, bool check = true)
    {
        var r = new byte[17];
        if (layout == 0) { r[0] = 4; r[5] = level; r[6] = charge; }
        else if (layout == 1) { r[0] = 4; r[4] = level; r[5] = charge; r[6] = 2; }
        else { r[0] = 0x08; r[1] = 4; r[6] = level; r[7] = charge; }
        SumFrame(r); if (!check) r[16] ^= 0xff; return r;
    }
    public static byte[] Power(byte level, bool charge)
    { var r = new byte[17]; r[0] = 8; r[1] = 4; r[6] = level; r[7] = charge ? (byte)1 : (byte)0; return SumFrame(r); }
    public static HidReplayStep Enum(ushort vid, params HidDeviceInfo[] infos) => new(HidReplayOperation.Enumerate) { VendorId = vid, Devices = infos };
    public static HidReplayStep Open(HidDeviceInfo info, string id) => new(HidReplayOperation.OpenPath) { DeviceId = id, Request = info.Path };
    public static HidReplayStep Feature(string id = "cmd", int result = 17) => new(HidReplayOperation.SendFeatureReport) { DeviceId = id, Request = Request(), Result = result };
    public static HidReplayStep FeatureRead(byte[]? reply = null) => new(HidReplayOperation.GetFeatureReport) { DeviceId = "cmd", ReportId = 8, Length = 17, Response = reply ?? [] };
    public static HidReplayStep Read(byte[]? reply = null, string id = "rep", int length = 64, int timeout = 250) => new(HidReplayOperation.Read) { DeviceId = id, Length = length, TimeoutMilliseconds = timeout, Response = reply ?? [] };
    public static HidReplayStep Write(int result = 17) => new(HidReplayOperation.Write) { DeviceId = "r11", Request = Request(), Result = result };
    public static HidReplayStep Close(string id) => new(HidReplayOperation.Close) { DeviceId = id };
    public static void R11Query(List<HidReplayStep> steps, HidDeviceInfo info, byte[]? reply)
    { steps.Add(Open(info, "r11")); steps.Add(Read(id: "r11", length: 17, timeout: 30)); steps.Add(Write()); steps.Add(Read(reply, "r11", 17)); steps.Add(Close("r11")); }
}
