using System.Text;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Core.Transport;
using Xunit;

namespace HaloBattery.Tests;

internal enum HyperXTestOp { Enumerate, Open, Write, SendFeature, GetFeature, GetInput, Read, NonBlocking, Error, Close }
internal sealed record HyperXTestStep(HyperXTestOp Op)
{
    public string Id { get; init; } = "a";
    public byte[]? Request { get; init; }
    public byte[] Response { get; init; } = [];
    public int Result { get; init; }
    public int Length { get; init; }
    public int Timeout { get; init; }
    public byte ReportId { get; init; }
    public ushort VendorId { get; init; }
    public HidDeviceInfo[] Infos { get; init; } = [];
    public string Text { get; init; } = "";
    public bool CanInput { get; init; } = true;
    public Exception? Failure { get; init; }
    public Action? After { get; init; }
}
internal sealed class HyperXTestClock : IClock
{
    public long Milliseconds { get; set; }
    public double WallOffset { get; set; }
    public Action? AfterDelay { get; set; }
    public List<double> Delays { get; } = [];
    public double UnixSeconds => 1000 + WallOffset + Milliseconds / 1000d;
    public double MonotonicSeconds => Milliseconds / 1000d;
    public ValueTask DelayAsync(TimeSpan delay, CancellationToken cancellationToken = default)
    { cancellationToken.ThrowIfCancellationRequested(); Delays.Add(delay.TotalMilliseconds); Milliseconds += (long)delay.TotalMilliseconds; AfterDelay?.Invoke(); return ValueTask.CompletedTask; }
}
internal sealed class HyperXTestFixture(IEnumerable<HyperXTestStep> script) : IHidTransport, IHyperXSessionFactory
{
    private readonly Queue<HyperXTestStep> steps = new(script);
    private readonly HashSet<string> opened = [];
    private readonly List<Exception> mismatches = [];
    public HyperXTestClock Clock { get; } = new();
    public Action<ushort>? AfterEnumerate { get; set; }
    private HyperXTestStep Take(HyperXTestOp op, string? id = null, byte[]? request = null, int? length = null, int? timeout = null, byte? rid = null)
    {
        try
        {
            Assert.NotEmpty(steps); var step = steps.Peek(); Assert.Equal(op, step.Op);
            if (id is not null) Assert.Equal(id, step.Id); if (request is not null) Assert.Equal(step.Request, request);
            if (length is int n) Assert.Equal(n, step.Length); if (timeout is int ms) Assert.Equal(ms, step.Timeout); if (rid is byte r) Assert.Equal(r, step.ReportId);
            steps.Dequeue(); return step;
        }
        catch (Exception e) { mismatches.Add(e); throw; }
    }
    private static void Finish(HyperXTestStep step) { step.After?.Invoke(); if (step.Failure is not null) throw step.Failure; }
    public IReadOnlyList<HidDeviceInfo> Enumerate(ushort vendorId = 0, ushort productId = 0)
    { var step = Take(HyperXTestOp.Enumerate); Assert.Equal(vendorId, step.VendorId); Assert.Equal(0, productId); Finish(step); AfterEnumerate?.Invoke(vendorId); return step.Infos; }
    public IHidDevice OpenPath(byte[] path) => throw new InvalidOperationException("Provider-local session factory required.");
    public IHyperXSession Open(byte[] path)
    {
        var step = Take(HyperXTestOp.Open, request: path); if (step.Failure is not null) { Finish(step); throw new InvalidOperationException("unreachable"); }
        Assert.True(opened.Add(step.Id)); var result = new Session(this, step.Id, step.CanInput); Finish(step); return result;
    }
    public void Complete() { Assert.Empty(mismatches); Assert.Empty(steps); Assert.Empty(opened); }
    private sealed class Session(HyperXTestFixture owner, string id, bool canInput) : IHyperXSession
    {
        public bool CanGetInputReport => canInput;
        public int Write(ReadOnlySpan<byte> report) { var s = owner.Take(HyperXTestOp.Write, id, report.ToArray()); Finish(s); return s.Result; }
        public int SendFeatureReport(ReadOnlySpan<byte> report) { var s = owner.Take(HyperXTestOp.SendFeature, id, report.ToArray()); Finish(s); return s.Result; }
        public byte[] GetFeatureReport(byte rid, int length) { var s = owner.Take(HyperXTestOp.GetFeature, id, length: length, rid: rid); Finish(s); return s.Response.ToArray(); }
        public byte[] GetInputReport(byte rid, int length) { var s = owner.Take(HyperXTestOp.GetInput, id, length: length, rid: rid); Finish(s); return s.Response.ToArray(); }
        public byte[] Read(int length, int timeoutMilliseconds) { var s = owner.Take(HyperXTestOp.Read, id, length: length, timeout: timeoutMilliseconds); Finish(s); return s.Response.ToArray(); }
        public void SetNonBlocking(bool value) { var s = owner.Take(HyperXTestOp.NonBlocking, id); Assert.True(value); Finish(s); }
        public string Error() { var s = owner.Take(HyperXTestOp.Error, id); Finish(s); return s.Text; }
        public void Dispose() { var s = owner.Take(HyperXTestOp.Close, id); Assert.True(owner.opened.Remove(id)); Finish(s); }
    }
}
internal static class HyperXTestWire
{
    public static HidDeviceInfo Info(int pid, string path = "a", int vid = 0x03f0, int page = 0xff13, int usage = 1, int iface = 3) => new(Encoding.UTF8.GetBytes(path), (ushort)vid, (ushort)pid, null, 0, null, "fixture", (ushort)page, (ushort)usage, iface);
    public static byte[] Packet(int length, params byte[] prefix) { var r = new byte[length]; prefix.CopyTo(r, 0); return r; }
    public static byte[] Cloud2Request(byte cmd) => Packet(52, 6, 0xff, 0xbb, cmd, 0);
    public static byte[] Cloud2Reply(byte level = 80, byte command = 2, byte state = 0) { var r = Packet(20, 6, 0xff, 0xbb, command, state); r[7] = level; return r; }
    public static byte[] KingstonRequest(byte cmd) => Packet(62, 6, 0, 2, 0, 0x9a, 0, 0, 0x68, 0x4a, 0x8e, 10, 0, 0, 0, 0xbb, cmd, 0);
    public static byte[] KingstonReply(byte level = 80, byte command = 2, byte state = 0) { var r = Packet(64, 0x0b, 0, 0xbb, command, state); r[7] = level; return r; }
    public static byte[] Cloud3Request(byte cmd) => Packet(62, 0x66, cmd);
    public static byte[] Cloud3Battery(byte level = 48, byte command = 0x89, byte first = 0x0e, byte second = 0xd7) => Packet(62, 0x66, command, first, second, level);
    public static byte[] Cloud3Charge(byte state, byte command = 0x8a) => Packet(62, 0x66, command, state);
    public static byte[] Cloud3SRequest(byte cmd) => Packet(64, 0x0c, 2, 3, 1, 0, cmd);
    public static byte[] Cloud3SReply(byte value, byte command = 6) => Packet(64, 0x0c, 2, 3, 1, 0, command, value);
    public static byte[] Note(byte value, byte kind = 1) => Packet(64, 0x0d, 0, 0, 0, kind, value, 0);
    public static byte[] CoreRequest() => Packet(64, 0xff, 7, 0, 0xfd, 4, 0x0c, 0xf1, 2, 1, 4, 0xf0, 0x0c);
    public static byte[] CoreReply(int mv, byte state = 3) { var r = Packet(64, 0xff, 0x12, 5, 0xfe, 0x0c, 4, 0x1f, 0x0b, 1, state, 5); r[11] = (byte)mv; r[12] = (byte)(mv >> 8); return r; }
    public static HyperXTestStep Enum(ushort vid, params HidDeviceInfo[] infos) => new(HyperXTestOp.Enumerate) { VendorId = vid, Infos = infos };
    public static HyperXTestStep Open(HidDeviceInfo info, string id = "a") => new(HyperXTestOp.Open) { Id = id, Request = info.Path };
    public static HyperXTestStep Write(byte[] packet, int? count = null, string id = "a") => new(HyperXTestOp.Write) { Id = id, Request = packet, Result = count ?? packet.Length };
    public static HyperXTestStep Send(byte[] packet, int? count = null, string id = "a") => new(HyperXTestOp.SendFeature) { Id = id, Request = packet, Result = count ?? packet.Length };
    public static HyperXTestStep Read(int length, int timeout, byte[]? response = null, string id = "a") => new(HyperXTestOp.Read) { Id = id, Length = length, Timeout = timeout, Response = response ?? [] };
    public static HyperXTestStep Input(byte[]? response = null, string id = "a") => new(HyperXTestOp.GetInput) { Id = id, ReportId = 6, Length = 62, Response = response ?? [] };
    public static HyperXTestStep Feature(byte[]? response = null, string id = "a") => new(HyperXTestOp.GetFeature) { Id = id, ReportId = 0xff, Length = 64, Response = response ?? [] };
    public static HyperXTestStep Mode(string id = "a") => new(HyperXTestOp.NonBlocking) { Id = id };
    public static HyperXTestStep Error(string text, string id = "a") => new(HyperXTestOp.Error) { Id = id, Text = text };
    public static HyperXTestStep Close(string id = "a") => new(HyperXTestOp.Close) { Id = id };
    public static void Cloud2Query(List<HyperXTestStep> s, HidDeviceInfo d, byte cmd, byte[] response)
    { s.Add(Open(d)); s.Add(Write(Cloud2Request(cmd))); s.Add(Read(20, 1000, response)); s.Add(Close()); }
    public static void KingstonQuery(List<HyperXTestStep> s, HidDeviceInfo d, byte cmd, byte[] response)
    { s.Add(Open(d)); s.Add(Input()); s.Add(Write(KingstonRequest(cmd))); s.Add(Read(64, 1000, response)); s.Add(Close()); }
    public static void Cloud3Query(List<HyperXTestStep> s, HidDeviceInfo d, byte cmd, byte[] response, string id = "a")
    { s.Add(Open(d, id)); s.Add(Write(Cloud3Request(cmd), id: id)); s.Add(Read(64, 200, response, id)); s.Add(Close(id)); }
    public static void CoreQuery(List<HyperXTestStep> s, HidDeviceInfo d, int mv, byte state = 3, string id = "a")
    { s.Add(Open(d, id)); s.Add(Send(CoreRequest(), id: id)); s.Add(Feature(CoreReply(mv, state), id)); s.Add(Close(id)); }
}
