using System.Security.Cryptography;
using System.Text;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers.Generic;
using HaloBattery.Core.Transport;
using HaloBattery.Tests.Golden;
using Xunit;

namespace HaloBattery.Tests;

internal sealed class KeyboardTransactionsClock : IClock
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
internal sealed class KeyboardTransactionsCaps : IGenericHidReportCaps
{
    public Dictionary<string, HidReportLengths?> Values { get; } = new(StringComparer.Ordinal);
    public List<byte[]> Calls { get; } = [];
    public Action? AfterGet { get; set; }
    public HidReportLengths? Get(byte[] path) { Calls.Add(path.ToArray()); var value = Values.GetValueOrDefault(Convert.ToHexString(path)); AfterGet?.Invoke(); return value; }
    public void Set(HidDeviceInfo d, int input = 0, int output = 0, int feature = 0) => Values[Convert.ToHexString(d.Path)] = new(input, output, feature);
}
internal sealed class KeyboardTransactionsTransport(IEnumerable<HidReplayStep> script) : IHidTransport
{
    private readonly MockHidTransport inner = new(script);
    private readonly List<Exception> mismatches = [];
    public KeyboardTransactionsClock Clock { get; } = new();
    public KeyboardTransactionsCaps Caps { get; } = new();
    public bool AdvanceReadTime { get; set; } = true;
    public Action? AfterOpen { get; set; }
    // Runs after each accepted write with the bytes written (e.g. to advance the clock for a slow write).
    public Action<byte[]>? AfterWrite { get; set; }
    public Action? AfterRead { get; set; }
    public Action? AfterClose { get; set; }
    public Action<ushort>? AfterEnumerate { get; set; }
    private T Checked<T>(Func<T> operation) { try { return operation(); } catch (InvalidOperationException e) { mismatches.Add(e); throw; } }
    public IReadOnlyList<HidDeviceInfo> Enumerate(ushort vendorId = 0, ushort productId = 0)
    { var result = Checked(() => inner.Enumerate(vendorId, productId)); AfterEnumerate?.Invoke(vendorId); return result; }
    public IHidDevice OpenPath(byte[] path) { var result = new Device(Checked(() => inner.OpenPath(path)), this); AfterOpen?.Invoke(); return result; }
    public void Complete() { Assert.Empty(mismatches); inner.AssertComplete(); }
    private sealed class Device(IHidDevice inner, KeyboardTransactionsTransport owner) : IHidDevice
    {
        private bool disposed;
        public int Write(ReadOnlySpan<byte> report) { byte[] copy = report.ToArray(); int n = owner.Checked(() => inner.Write(copy)); owner.AfterWrite?.Invoke(copy); return n; }
        public int SendFeatureReport(ReadOnlySpan<byte> report) { byte[] copy = report.ToArray(); return owner.Checked(() => inner.SendFeatureReport(copy)); }
        public byte[] Read(int length, int timeoutMilliseconds)
        { var r = owner.Checked(() => inner.Read(length, timeoutMilliseconds)); if (owner.AdvanceReadTime) owner.Clock.Milliseconds += timeoutMilliseconds; owner.AfterRead?.Invoke(); return r; }
        public byte[] GetFeatureReport(byte id, int length) { var r = owner.Checked(() => inner.GetFeatureReport(id, length)); owner.AfterRead?.Invoke(); return r; }
        public void SetNonBlocking(bool value) => inner.SetNonBlocking(value);
        public byte[]? GetReportDescriptor(int maximumLength = 4096) => inner.GetReportDescriptor(maximumLength);
        public HidReportLengths? GetReportLengths() => inner.GetReportLengths();
        public void Dispose() { if (disposed) { var e = new InvalidOperationException("Duplicate cleanup."); owner.mismatches.Add(e); throw e; } disposed = true; owner.Checked(() => { inner.Dispose(); return 0; }); owner.AfterClose?.Invoke(); }
    }
}
internal static class KeyboardTransactionsWire
{
    public static HidDeviceInfo Info(int vid, int pid, string path = "a", int page = 0xffff, int usage = 2, int iface = 2, string? product = null) => new(Encoding.UTF8.GetBytes(path), (ushort)vid, (ushort)pid, null, 0, null, product, (ushort)page, (ushort)usage, iface);
    public static byte[] Packet(int length, params byte[] prefix) { var r = new byte[length]; prefix.CopyTo(r, 0); return r; }
    public static byte[] KeyRequest() => Packet(64, 0xb3, 6);
    public static byte[] KeyReply(byte level = 80, bool charging = false) { var r = Packet(64, 0xb4, 6); r[20] = (byte)(level | (charging ? 0x80 : 0)); return r; }
    public static string KeyIdentity(HidDeviceInfo d) => Convert.ToHexString(SHA256.HashData((byte[])[.. "path:"u8, .. d.Path])).ToLowerInvariant();
    public static byte[] CherryRequest() => Packet(64, 4, 0x72, 0, 0x1a, 3, 0, 0, 0x55);
    public static byte[] CherryReply(byte level = 66, byte power = 0) { var r = Packet(64, 4, 0, 0, 0x1a); r[8] = level; r[9] = power; return r; }
    public static byte[] F7Request(bool checksum = false) { var r = Packet(65, 0, 0xf7); if (checksum) r[8] = 8; return r; }
    public static byte[] MonsReply(byte level = 54, byte kind = 1, byte link = 0, byte mouse = 100) => Packet(65, 0, 0, level, mouse, link, 1, 1, kind);
    public static byte[] RoyuanReply(byte level = 96, bool online = true, byte kind = 1) => Packet(65, 0, 1, level, 0, online ? (byte)0 : (byte)1, 0, 1, kind);
    public static byte[] LofreeFrame(byte command) => Packet(32, 4, 0, 0, command);
    public static byte[] LofreeReply(byte command, byte? value = null, byte charge = 0, byte offset = 0)
    { var r = Packet(32, 4, 0, 0, command, value is null ? (byte)0 : (byte)1, offset, 0, 0); if (value is byte data) r[8] = data; r[9] = charge; return r; }
    public static byte[] Beat(byte state) => Packet(32, 4, 0xaa, 0, 0xaa, 0, 0, 0, 0, state);
    public static byte[] FlowRequest(byte cmd) { var r = Packet(17, 8, cmd, 0, 0, 0, 0x80); r[16] = cmd == 3 ? (byte)0xca : (byte)0xc9; return r; }
    public static byte[] FlowReply(byte cmd, byte value = 1, byte charge = 0, byte status = 0)
    { var r = Packet(17, 8, cmd, status, 0, 0, 0, value, charge, 0x0e, 0xce); r[16] = (byte)((0x55 - r[..16].Sum(b => b)) & 255); return r; }
    public static HidReplayStep Enum(ushort vid, params HidDeviceInfo[] infos) => new(HidReplayOperation.Enumerate) { VendorId = vid, Devices = infos };
    public static HidReplayStep Open(HidDeviceInfo d, string id = "a") => new(HidReplayOperation.OpenPath) { DeviceId = id, Request = d.Path };
    public static HidReplayStep Write(byte[] packet, string id = "a", int? result = null) => new(HidReplayOperation.Write) { DeviceId = id, Request = packet, Result = result ?? packet.Length };
    public static HidReplayStep Send(byte[] packet, string id = "a", int? result = null) => new(HidReplayOperation.SendFeatureReport) { DeviceId = id, Request = packet, Result = result ?? packet.Length };
    public static HidReplayStep Read(int length, int timeout, byte[]? reply = null, string id = "a") => new(HidReplayOperation.Read) { DeviceId = id, Length = length, TimeoutMilliseconds = timeout, Response = reply ?? [] };
    public static HidReplayStep Feature(byte[]? reply = null, string id = "a") => new(HidReplayOperation.GetFeatureReport) { DeviceId = id, ReportId = 0, Length = 65, Response = reply ?? [] };
    public static HidReplayStep Close(string id = "a") => new(HidReplayOperation.Close) { DeviceId = id };
    public static void KeyQuery(List<HidReplayStep> s, HidDeviceInfo d, byte[] reply, string id = "a") { s.Add(Open(d, id)); s.Add(Send(KeyRequest(), id)); s.Add(Read(64, 500, reply, id)); s.Add(Close(id)); }
    public static void CherryQuery(List<HidReplayStep> s, HidDeviceInfo d, byte[] reply) { s.Add(Open(d)); s.Add(Write(CherryRequest())); s.Add(Read(64, 250, reply)); s.Add(Close()); }
    public static void F7Query(List<HidReplayStep> s, HidDeviceInfo d, byte[]? reply, bool checksum = false, string id = "a") { s.Add(Open(d, id)); s.Add(Send(F7Request(checksum), id)); s.Add(Feature(reply, id)); s.Add(Close(id)); }
    public static void Transaction(List<HidReplayStep> s, byte cmd, byte value, byte charge = 0, string id = "a")
    { s.Add(Write(LofreeFrame(1), id)); s.Add(Read(64, 100, LofreeReply(1), id)); s.Add(Write(LofreeFrame(cmd), id)); s.Add(Read(64, 100, LofreeReply(cmd, value, charge), id)); s.Add(Write(LofreeFrame(2), id)); s.Add(Read(64, 100, LofreeReply(2), id)); }
    public static void FlowQuery(List<HidReplayStep> s, HidDeviceInfo d, byte level = 57, byte charge = 1) { s.Add(Open(d)); s.Add(Read(17, 30)); s.Add(Write(FlowRequest(3))); s.Add(Read(17, 250, FlowReply(3))); s.Add(Write(FlowRequest(4))); s.Add(Read(17, 250, FlowReply(4, level, charge))); s.Add(Close()); }
    public static void LofreeRemainingEnums(List<HidReplayStep> s) { s.Add(Enum(0x05ac)); s.Add(Enum(0x3554)); s.Add(Enum(0x320f)); }
}
