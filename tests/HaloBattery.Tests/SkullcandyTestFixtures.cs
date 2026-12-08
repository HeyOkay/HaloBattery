using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Core.Transport;
using Xunit;

namespace HaloBattery.Tests;

internal enum SkullTestOp { Enumerate, Open, Input, Read, Write, Close }
internal sealed record SkullTestStep(SkullTestOp Operation)
{
    public byte[]? Request { get; init; }
    public byte[] Response { get; init; } = [];
    public HidDeviceInfo[] Infos { get; init; } = [];
    public int Result { get; init; } = 62;
    public bool CanRead { get; init; } = true;
    public Action? After { get; init; }
    public Exception? Failure { get; init; }
}
internal sealed class SkullTestTransport(IEnumerable<SkullTestStep> script) : IHidTransport, ISkullcandySessionFactory
{
    private readonly Queue<SkullTestStep> steps = new(script); private readonly List<Exception> mismatches = []; private int opened;
    public KeyboardTransactionsClock Clock { get; } = new();
    private SkullTestStep Take(SkullTestOp op, byte[]? request = null)
    {
        try { Assert.NotEmpty(steps); var s = steps.Peek(); Assert.Equal(op, s.Operation); if (request is not null) Assert.Equal(s.Request, request); steps.Dequeue(); return s; } catch (Exception e) { mismatches.Add(e); throw; }
    }
    private static void Finish(SkullTestStep s) { s.After?.Invoke(); if (s.Failure is not null) throw s.Failure; }
    public IReadOnlyList<HidDeviceInfo> Enumerate(ushort vendorId = 0, ushort productId = 0) { Assert.Equal(0x34f0, vendorId); Assert.Equal(0, productId); var s = Take(SkullTestOp.Enumerate); Finish(s); return s.Infos; }
    public IHidDevice OpenPath(byte[] path) => throw new InvalidOperationException("Skull must use same-handle local session.");
    public ISkullcandySession Open(byte[] path) { var s = Take(SkullTestOp.Open, path); if (s.Failure is not null) { Finish(s); throw new InvalidOperationException("unreachable"); } Assert.Equal(0, opened++); var d = new Session(this,s.CanRead); Finish(s); return d; }
    public void Complete() { Assert.Empty(mismatches); Assert.Empty(steps); Assert.Equal(0, opened); }
    private sealed class Session(SkullTestTransport owner, bool canRead) : ISkullcandySession
    {
        public bool CanRead => canRead;
        public int Write(ReadOnlySpan<byte> report) { var s = owner.Take(SkullTestOp.Write,report.ToArray()); Finish(s); return s.Result; }
        public byte[] GetInputReport(byte rid,int length) { Assert.Equal(7,rid); Assert.Equal(62,length); var s = owner.Take(SkullTestOp.Input); Finish(s); return s.Response.ToArray(); }
        public byte[] Read(int length,int timeoutMilliseconds) { Assert.True(CanRead); Assert.Equal(62,length); Assert.Equal(1,timeoutMilliseconds); var s = owner.Take(SkullTestOp.Read); owner.Clock.Milliseconds += timeoutMilliseconds; Finish(s); return s.Response.ToArray(); }
        public void Dispose() { var s = owner.Take(SkullTestOp.Close); Assert.Equal(1,owner.opened--); Finish(s); }
    }
}
internal static class SkullTestWire
{
    public static SkullTestStep Enum(params HidDeviceInfo[] infos) => new(SkullTestOp.Enumerate) { Infos=infos };
    public static SkullTestStep Open(HidDeviceInfo d,bool canRead=true) => new(SkullTestOp.Open) { Request=d.Path,CanRead=canRead };
    public static SkullTestStep Input(byte[]? response=null) => new(SkullTestOp.Input) { Response=response ?? [] };
    public static SkullTestStep Read(byte[]? response=null) => new(SkullTestOp.Read) { Response=response ?? [] };
    public static SkullTestStep Write(int result=62) => new(SkullTestOp.Write) { Request=AudioDialectTestWire.SkullRequest(),Result=result };
    public static SkullTestStep Close() => new(SkullTestOp.Close);
}
