using System.Text;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers.Generic;
using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Core.Transport;
using HaloBattery.Tests.Golden;
using Xunit;

namespace HaloBattery.Tests;

internal sealed class PulsarTestClock : IClock
{
    public long Milliseconds { get; set; }
    public long MonotonicMilliseconds { get; set; }
    public double WallOffset { get; set; }
    public Action? OnTimeRead { get; set; }
    public Action? AfterDelay { get; set; }
    public List<double> Delays { get; } = [];
    public double UnixSeconds { get { double value = 1000 + WallOffset + Milliseconds / 1000d; OnTimeRead?.Invoke(); return value; } }
    public double MonotonicSeconds => MonotonicMilliseconds / 1000d;
    public void Advance(int milliseconds) { Milliseconds += milliseconds; MonotonicMilliseconds += milliseconds; }
    public ValueTask DelayAsync(TimeSpan delay, CancellationToken cancellationToken = default)
    { cancellationToken.ThrowIfCancellationRequested(); Delays.Add(delay.TotalMilliseconds); Advance((int)delay.TotalMilliseconds); AfterDelay?.Invoke(); return ValueTask.CompletedTask; }
}
internal sealed class PulsarTestCaps : IGenericHidReportCaps
{
    public Dictionary<string, int?> Answers { get; } = new(StringComparer.Ordinal);
    /// <summary>Full report lengths by path; wins over Answers (IO FB40 layout gate).</summary>
    public Dictionary<string, HidReportLengths> Lengths { get; } = new(StringComparer.Ordinal);
    public List<byte[]> Calls { get; } = [];
    public Action? AfterGet { get; set; }
    public Exception? Failure { get; set; }
    public HidReportLengths? Get(byte[] path)
    {
        Calls.Add(path.ToArray()); if (Failure is not null) throw Failure;
        if (Lengths.TryGetValue(Convert.ToHexString(path), out var full)) { AfterGet?.Invoke(); return full; }
        int? output = Answers.GetValueOrDefault(Convert.ToHexString(path)); AfterGet?.Invoke();
        return output is int value ? new(17, value, 0) : null;
    }
}
internal sealed class PulsarTestTransport(IEnumerable<HidReplayStep> script) : IHidTransport
{
    private readonly MockHidTransport inner = new(script);
    private readonly List<Exception> mismatches = [];
    public PulsarTestClock Clock { get; } = new();
    public PulsarTestCaps Caps { get; } = new();
    public Action<ushort>? AfterEnumerate { get; set; }
    public Action? AfterOpen { get; set; }
    public Action? AfterRead { get; set; }
    public Action? AfterWrite { get; set; }
    public Action? AfterClose { get; set; }
    public PulsarProvider Provider() => new(this, Clock, Caps, monotonic: () => Clock.MonotonicSeconds);
    private T Checked<T>(Func<T> operation)
    { try { return operation(); } catch (InvalidOperationException e) { mismatches.Add(e); throw; } }
    public IReadOnlyList<HidDeviceInfo> Enumerate(ushort vendorId = 0, ushort productId = 0)
    { var result = Checked(() => inner.Enumerate(vendorId, productId)); AfterEnumerate?.Invoke(vendorId); return result; }
    public IHidDevice OpenPath(byte[] path) { var d = new Device(Checked(() => inner.OpenPath(path)), this); AfterOpen?.Invoke(); return d; }
    public IHidOutputReportChannel? OpenOutputReportChannel(byte[] path) => Checked(() => inner.OpenOutputReportChannel(path));
    public void Complete() { Assert.Empty(mismatches); inner.AssertComplete(); }
    private sealed class Device(IHidDevice inner, PulsarTestTransport owner) : IHidDevice
    {
        private bool disposed;
        public int Write(ReadOnlySpan<byte> report) { byte[] copy = report.ToArray(); int n = owner.Checked(() => inner.Write(copy)); owner.AfterWrite?.Invoke(); return n; }
        public int SendFeatureReport(ReadOnlySpan<byte> report) { byte[] copy = report.ToArray(); int n = owner.Checked(() => inner.SendFeatureReport(copy)); owner.AfterWrite?.Invoke(); return n; }
        public byte[] Read(int length, int timeoutMilliseconds)
        { var r = owner.Checked(() => inner.Read(length, timeoutMilliseconds)); owner.Clock.Advance(timeoutMilliseconds); owner.AfterRead?.Invoke(); return r; }
        public byte[] GetFeatureReport(byte id, int length) { var r = owner.Checked(() => inner.GetFeatureReport(id, length)); owner.AfterRead?.Invoke(); return r; }
        public void SetNonBlocking(bool value) { inner.SetNonBlocking(value); }
        public byte[]? GetReportDescriptor(int maximumLength = 4096) => inner.GetReportDescriptor(maximumLength);
        public HidReportLengths? GetReportLengths() => inner.GetReportLengths();
        public void Dispose()
        {
            if (disposed) { var error = new InvalidOperationException("Duplicate cleanup."); owner.mismatches.Add(error); throw error; }
            disposed = true; owner.Checked(() => { inner.Dispose(); return 0; }); owner.AfterClose?.Invoke();
        }
    }
}
internal static class PulsarTestWire
{
    public static HidDeviceInfo Info(int vid = 0x3554, int pid = 0xf58a, string path = "a", int page = 0xff02, int usage = 2, int iface = 1, string? product = null) =>
        new(Encoding.UTF8.GetBytes(path), (ushort)vid, (ushort)pid, null, 0, null, product, (ushort)page, (ushort)usage, iface);
    public static byte[] Packet(int length, params byte[] prefix) { var r = new byte[length]; prefix.CopyTo(r, 0); return r; }
    public static byte[] PowerRequest() { var r = Packet(17, 8, 4); r[16] = 0x49; return r; }
    public static byte[] ModelRequest() { var r = Packet(17, 8, 0x10); r[16] = 0x3d; return r; }
    public static byte[] Power(byte level = 40, byte flag = 0, ushort mv = 3804, byte command = 4)
    { var r = Packet(17, 8, command, 0, 0, 0, 2, level, flag, (byte)(mv >> 8), (byte)mv); r[16] = (byte)((0x55 - r[..16].Sum(b => b)) & 255); return r; }
    public static byte[] Model(byte cid = 87, byte mid = 26, byte status = 0, byte length = 3)
    { var r = Packet(17, 8, 0x10, status, 0, 0, length, cid, mid); r[16] = (byte)((0x55 - r[..16].Sum(b => b)) & 255); return r; }
    public static byte[] SonixRequest() { var r = Packet(65, 0, 0, 8, 0x81, 1); r[63] = 0x8a; return r; }
    public static byte[] Sonix(byte level = 73) { var r = Packet(65, 0, 0, 8, 0x81, 1); r[7] = level; return r; }
    // #575: the 08 83 01 charging query and its reply (tests/test_device_pulsar_ports.py).
    public static byte[] SonixChargingRequest() { var r = Packet(65, 0, 0, 8, 0x83, 1); r[63] = 0x8c; return r; }
    public static byte[] SonixCharging(byte value = 1) { var r = Packet(65, 0, 1, 8, 0x83, 1); r[7] = value; return r; }
    public static byte[] BitRequest(bool charge = false) => charge ? Packet(64, 8, 0x85, 0x72, 2, 0, 1, 15, 1) : Packet(64, 8, 0x7d, 0x72, 2, 0, 1, 7, 1);
    public static byte[] BitReply(byte level = 90, byte command = 7, byte sequence = 5, byte status = 0, byte payloadLength = 1) => Packet(64, 8, 0x72, status, sequence, 0, command, payloadLength, level, 0xbc, 0x10);
    public static HidReplayStep Enum(ushort vid, params HidDeviceInfo[] infos) => new(HidReplayOperation.Enumerate) { VendorId = vid, Devices = infos };
    public static HidReplayStep Open(HidDeviceInfo info, string id = "a") => new(HidReplayOperation.OpenPath) { DeviceId = id, Request = info.Path };
    public static HidReplayStep Read(int length = 17, int timeout = 250, byte[]? reply = null, string id = "a") => new(HidReplayOperation.Read) { DeviceId = id, Length = length, TimeoutMilliseconds = timeout, Response = reply ?? [] };
    public static HidReplayStep Write(byte[] request, string id = "a", int? count = null) => new(HidReplayOperation.Write) { DeviceId = id, Request = request, Result = count ?? request.Length };
    public static HidReplayStep FeatureSend(string id = "a", int count = 65, byte[]? request = null) => new(HidReplayOperation.SendFeatureReport) { DeviceId = id, Request = request ?? SonixRequest(), Result = count };
    public static HidReplayStep FeatureRead(byte[]? reply = null, string id = "a") => new(HidReplayOperation.GetFeatureReport) { DeviceId = id, Length = 65, ReportId = 0, Response = reply ?? [] };
    public static HidReplayStep Close(string id = "a") => new(HidReplayOperation.Close) { DeviceId = id };
    // #571: compx.set_output_query - open the channel, SET_REPORT the power frame, then
    // read 17-byte reports: the first waits 700 ms, later ones 60 ms.
    public static HidReplayStep OpenChannel(HidDeviceInfo info, string id = "s", int? result = null) => new(HidReplayOperation.OpenOutputReportChannel) { DeviceId = id, Request = info.Path, Result = result };
    public static HidReplayStep SetReport(string id = "s", bool accepted = true) => new(HidReplayOperation.SetOutputReport) { DeviceId = id, Request = PowerRequest(), Result = accepted ? 1 : 0 };
    public static void SetReportQuery(List<HidReplayStep> steps, HidDeviceInfo info, params byte[][] replies)
    {
        const string id = "s"; steps.Add(OpenChannel(info, id)); steps.Add(SetReport(id));
        for (int i = 0; i < replies.Length; i++) steps.Add(Read(timeout: i == 0 ? 700 : 60, reply: replies[i], id: id));
        steps.Add(Close(id));
    }
    public static void Query(List<HidReplayStep> steps, HidDeviceInfo info, byte[]? reply, bool model = false, string id = "a")
    { steps.Add(Open(info, id)); steps.Add(Read(timeout: 30, id: id)); steps.Add(Write(model ? ModelRequest() : PowerRequest(), id)); steps.Add(Read(reply: reply, id: id)); steps.Add(Close(id)); }
    public static void BitQuery(List<HidReplayStep> steps, HidDeviceInfo info, byte level = 90, byte charging = 0, string id = "a")
    { steps.Add(Open(info, id)); steps.Add(Read(64, 30, id: id)); steps.Add(Write(BitRequest(), id)); steps.Add(Read(64, 100, BitReply(level), id)); steps.Add(Write(BitRequest(true), id)); steps.Add(Read(64, 100, BitReply(charging, 15), id)); steps.Add(Close(id)); }
    public static void SonixQuery(List<HidReplayStep> steps, HidDeviceInfo info, byte level = 73, string id = "a")
    { steps.Add(Open(info, id)); steps.Add(FeatureSend(id)); steps.Add(FeatureRead(Sonix(level), id)); steps.Add(Close(id)); }
    public static void SonixChargingQuery(List<HidReplayStep> steps, HidDeviceInfo info, byte[]? reply, string id = "a")
    { steps.Add(Open(info, id)); steps.Add(FeatureSend(id, request: SonixChargingRequest())); steps.Add(FeatureRead(reply, id)); steps.Add(Close(id)); }
    /// <summary>The CompX/BitMouse vendor ids in PulsarProvider's enumeration order.</summary>
    public static readonly ushort[] Vids = [0x3554, 0x35bb, 0x1b1c, 0x373b, 0x3770, 0x3710, 0x33e4, 0x14a5, 0x391d, 0x379a, 0x046a];
    public static void Poll(List<HidReplayStep> steps, HidDeviceInfo[] infos, Action<ushort, bool>? queries = null)
    {
        steps.Add(Enum(0x3710, infos.Where(d => d.VendorId == 0x3710).ToArray())); queries?.Invoke(0x3710, true);
        // #575: the B4 status mailbox enumerates the Pulsar vendor id once more.
        steps.Add(Enum(0x3710, infos.Where(d => d.VendorId == 0x3710).ToArray()));
        // BatteryHub ports: VGN 0x391d and HATOR 0x379a append one Enumerate each, after iRocks 0x14a5;
        // the BatteryTray port appends CHERRY 0x046a after them.
        foreach (ushort vid in Vids)
        { steps.Add(Enum(vid, infos.Where(d => d.VendorId == vid).ToArray())); queries?.Invoke(vid, false); }
    }
}
