using System.Text;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Core.Transport;
using Xunit;

namespace HaloBattery.Tests;

internal enum TurtleBeachTestOperation { Enumerate, Open, Write, GetInput, Close }
internal sealed record TurtleBeachTestStep(TurtleBeachTestOperation Operation)
{
    public string Id { get; init; } = "a";
    public byte[]? Request { get; init; }
    public byte[] Response { get; init; } = [];
    public int Result { get; init; } = 62;
    public HidDeviceInfo[] Infos { get; init; } = [];
    public Exception? Failure { get; init; }
    public Action? After { get; init; }
}
internal sealed class TurtleBeachTestClock : IClock
{
    public long Milliseconds { get; set; }
    public List<double> Delays { get; } = [];
    public Action? AfterDelay { get; set; }
    public Action? OnTimeRead { get; set; }
    public double UnixSeconds { get { double value = 1000 + Milliseconds / 1000d; OnTimeRead?.Invoke(); return value; } }
    public ValueTask DelayAsync(TimeSpan delay, CancellationToken cancellationToken = default)
    { cancellationToken.ThrowIfCancellationRequested(); Delays.Add(delay.TotalMilliseconds); Milliseconds += (long)delay.TotalMilliseconds; AfterDelay?.Invoke(); return ValueTask.CompletedTask; }
}
/// <summary>Strict single global order including enumeration and real control GET_INPUT_REPORT.
/// No interrupt-read/feature-report surrogate exists in this fixture.</summary>
internal sealed class TurtleBeachTestFixture(IEnumerable<TurtleBeachTestStep> script) : IHidTransport, ITurtleBeachSessionFactory
{
    private readonly Queue<TurtleBeachTestStep> steps = new(script);
    private readonly HashSet<string> opened = [];
    private readonly List<Exception> mismatches = [];
    public TurtleBeachTestClock Clock { get; } = new();
    public TurtleBeachProvider Provider() => new(this, Clock, this);
    private TurtleBeachTestStep Take(TurtleBeachTestOperation op, string? id = null, byte[]? request = null)
    {
        try
        {
            Assert.NotEmpty(steps); var step = steps.Peek();
            Assert.Equal(op, step.Operation); if (id is not null) Assert.Equal(id, step.Id);
            if (request is not null) Assert.Equal(step.Request, request);
            steps.Dequeue(); return step;
        }
        catch (Exception error) { mismatches.Add(error); throw; }
    }
    private static void Finish(TurtleBeachTestStep step) { step.After?.Invoke(); if (step.Failure is not null) throw step.Failure; }
    public IReadOnlyList<HidDeviceInfo> Enumerate(ushort vendorId = 0, ushort productId = 0)
    { Assert.Equal(0x10f5, vendorId); Assert.Equal(0, productId); var step = Take(TurtleBeachTestOperation.Enumerate); Finish(step); return step.Infos; }
    public IHidDevice OpenPath(byte[] path) => throw new InvalidOperationException("Frozen interrupt/feature transport must not be used.");
    public ITurtleBeachSession Open(byte[] path)
    {
        var step = Take(TurtleBeachTestOperation.Open, request: path);
        if (step.Failure is not null) { Finish(step); throw new InvalidOperationException("unreachable"); }
        Assert.True(opened.Add(step.Id)); var session = new Session(this, step.Id); Finish(step); return session;
    }
    public void Complete() { Assert.Empty(mismatches); Assert.Empty(steps); Assert.Empty(opened); }
    // For a test that queues a reply the provider must NOT take: exactly those steps are left, none of them started.
    public void CompleteLeaving(IReadOnlyList<TurtleBeachTestStep> unused) { Assert.Empty(mismatches); Assert.Equal(unused, steps.ToArray()); Assert.Empty(opened); }
    private sealed class Session(TurtleBeachTestFixture owner, string id) : ITurtleBeachSession
    {
        public int Write(ReadOnlySpan<byte> report) { var s = owner.Take(TurtleBeachTestOperation.Write, id, report.ToArray()); Finish(s); return s.Result; }
        public byte[] GetInputReport(byte rid, int length) { Assert.Equal(7, rid); Assert.Equal(62, length); var s = owner.Take(TurtleBeachTestOperation.GetInput, id); Finish(s); return s.Response.ToArray(); }
        public void Dispose() { var s = owner.Take(TurtleBeachTestOperation.Close, id); Assert.True(owner.opened.Remove(id)); Finish(s); }
    }
}
internal static class TurtleBeachTestWire
{
    public static HidDeviceInfo Info(int pid = 0x229b, string path = "a", int page = 0xff13, int usage = 1, string? serial = "SN", string product = "USB fixture") =>
        new(Encoding.UTF8.GetBytes(path), 0x10f5, (ushort)pid, serial, 0, null, product, (ushort)page, (ushort)usage, 3);
    public static byte[] Packet(params byte[] prefix) { var r = new byte[62]; prefix.CopyTo(r, 0); return r; }
    public static byte[] SInf() => Convert.FromHexString("061800055a140002994801c04a0100000000000000610053496e660000000000000000000000000000000000000000000000000000000000000000000000");
    public static byte[] Gsi(bool fresh = false)
    { var r = Convert.FromHexString("061800055a140002994801441404000000000000006100534753490000000000000000000000000000000000000000000000000000000000000000000000"); if (fresh) { r[12] = 0x11; r[13] = 1; } return r; }
    public static byte[] CoapEnable() => Packet(6, 6, 0, 5, 0x5a, 2, 0, 0x42, 0x99);
    public static byte[] CoapGet() => Packet(6, 14, 0, 5, 0x5a, 10, 0, 2, 0x99, 0x40, 1, 0, 1, 0xb3, 0x47, 0x53, 0x49);
    public static byte[] Frame(ReadOnlySpan<byte> payload)
    { Assert.InRange(payload.Length, 0, 59); var r = Packet(7, (byte)payload.Length, 0); payload.CopyTo(r.AsSpan(3)); return r; }
    public static byte[][] Frames(string json) => Encoding.ASCII.GetBytes(json).Chunk(59).Select(chunk => Frame(chunk)).ToArray();
    public static byte[][] Status(int level, bool? charging = null) => Frames("{\"UP\":\"GSI\",\"KVP\":{\"240\":\"" + level + "\"" + (charging is bool value ? ",\"250\":\"" + (value ? "1" : "0") + "\"" : "") + "}}");
    public static TurtleBeachTestStep Enum(params HidDeviceInfo[] infos) => new(TurtleBeachTestOperation.Enumerate) { Infos = infos };
    public static TurtleBeachTestStep Open(HidDeviceInfo info, string id = "a") => new(TurtleBeachTestOperation.Open) { Id = id, Request = info.Path };
    public static TurtleBeachTestStep Write(byte[] request, int result = 62, string id = "a") => new(TurtleBeachTestOperation.Write) { Id = id, Request = request, Result = result };
    public static TurtleBeachTestStep Input(byte[]? response = null, string id = "a") => new(TurtleBeachTestOperation.GetInput) { Id = id, Response = response ?? [] };
    public static TurtleBeachTestStep Close(string id = "a") => new(TurtleBeachTestOperation.Close) { Id = id };
    public static void SinfSuccess(List<TurtleBeachTestStep> steps, HidDeviceInfo info, int level, bool? charging = null, string id = "a")
    { steps.Add(Open(info, id)); steps.Add(Write(SInf(), id: id)); steps.AddRange(Status(level, charging).Select(r => Input(r, id))); steps.Add(Close(id)); }
    public static void SinfSilent(List<TurtleBeachTestStep> steps, HidDeviceInfo info, bool payloadSeen = false, string id = "a")
    {
        steps.Add(Open(info, id)); steps.Add(Write(SInf(), id: id));
        for (int i = 0; i < 10; i++) steps.Add(Input(payloadSeen && i == 0 ? Frame([0x55]) : null, id));
        steps.Add(Write(Gsi(), id: id)); for (int i = 0; i < 16; i++) steps.Add(Input(id: id));
        steps.Add(Write(Gsi(true), id: id)); for (int i = 0; i < (payloadSeen ? 6 : 5); i++) steps.Add(Input(id: id));
        steps.Add(Close(id));
    }
    public static void CoapSuccess(List<TurtleBeachTestStep> steps, HidDeviceInfo info, int level, string id = "a")
    {
        steps.Add(Open(info, id)); for (int i = 0; i < 5; i++) steps.Add(Input(id: id)); steps.Add(Write(CoapEnable(), id: id));
        for (int i = 0; i < 5; i++) steps.Add(Input(id: id)); steps.Add(Write(CoapGet(), id: id));
        steps.AddRange(Status(level, true).Select(r => Input(r, id))); steps.Add(Close(id));
    }
}
