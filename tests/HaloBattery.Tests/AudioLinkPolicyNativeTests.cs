using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers.Generic;
using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Core.Transport;
using HaloBattery.Tests.Golden;
using NSubstitute;
using Xunit;
using static HaloBattery.Tests.KeyboardTransactionsWire;
using static HaloBattery.Tests.AudioLinkTestWire;

namespace HaloBattery.Tests;

public sealed class AudioLinkPolicyNativeTests
{
    [Theory]
    [InlineData(0)] [InlineData(1)] [InlineData(2)] [InlineData(3)]
    public async Task AuthoritativeAbsenceAvoidsAllHidApiMetadataSessionsAndPassiveReaders(int family)
    {
        var raw = Substitute.For<IHidTransport>(); var caps = Substitute.For<IGenericHidReportCaps>(); var sessions = Substitute.For<ITurtleBeachSessionFactory>(); var presence = Substitute.For<IHidPresenceSource>(); presence.InterfacePaths().Returns(new HashSet<string> { @"\\?\hid#vid_dead&pid_beef#fixture" }); var t = new HidEnumerationCache(raw, presence); int readers = 0;
        await using var jbl = new JblProvider(t, readerFactory: _ => { readers++; throw new InvalidOperationException("No absent receiver worker"); }); IDeviceProvider p = family switch { 0 => new AudezeProvider(t, sessions: sessions), 1 => new FractalProvider(t, caps: caps), 2 => jbl, _ => new JabraProvider(t) }; Assert.Empty(await p.PollAsync()); Assert.Empty(raw.ReceivedCalls()); Assert.Empty(caps.ReceivedCalls()); Assert.Empty(sessions.ReceivedCalls()); Assert.Equal(0, readers); Assert.Equal(1, t.AbsentSkips); Assert.Equal(0, t.NativeEnumerations);
    }
    [Theory]
    [InlineData(0)] [InlineData(1)] [InlineData(2)] [InlineData(3)]
    public async Task PreCancelledPollDoesNotEnumerateOpenOrStartWorkers(int family)
    {
        var t = new KeyboardTransactionsTransport([]); var sessions = Substitute.For<ITurtleBeachSessionFactory>(); int readers = 0; await using var jbl = new JblProvider(t, readerFactory: _ => { readers++; throw new InvalidOperationException("No cancelled worker"); }); IDeviceProvider p = family switch { 0 => new AudezeProvider(t, sessions: sessions), 1 => new FractalProvider(t, caps: t.Caps), 2 => jbl, _ => new JabraProvider(t) }; using var token = new CancellationTokenSource(); token.Cancel(); await Assert.ThrowsAnyAsync<OperationCanceledException>(() => p.PollAsync(token.Token)); Assert.Equal(0, readers); Assert.Empty(sessions.ReceivedCalls()); Assert.Empty(t.Caps.Calls); t.Complete();
    }
    [Theory]
    [InlineData(0, false)] [InlineData(0, true)] [InlineData(1, false)] [InlineData(1, true)] [InlineData(2, false)] [InlineData(2, true)]
    public async Task ActualNativeNegativeOutputPreservesEachSourceAndKnownOpaqueCacheCapability(int family, bool cached)
    {
        var a = family switch { 0 => Audeze(), 1 => Fractal(cable: true), _ => Jabra() }; var s = new List<HidReplayStep> { Open(a), Write(family == 0 ? AudezeBatteryPacket() : family == 1 ? FractalRequest(0xf1) : JabraRequest(0x20), result: -1) };
        if (family == 1) s.Add(Read(64, 250, FractalReply())); if (family == 2) { s.Add(Read(64, 300, JabraBattery())); s.Add(Write(JabraRequest(0x21, 2, 0))); s.Add(Read(64, 300, JabraName())); } s.Add(Close()); var script = new MockHidTransport(s); var raw = new RawApi(script); var original = new HidApiNative(raw); IHidTransport t = cached ? new HidEnumerationCache(original, Substitute.For<IHidPresenceSource>()) : original; bool? capability = cached ? true : null; var clock = new KeyboardTransactionsClock();
        if (family == 0) { raw.Inputs.Enqueue(AudezeBattery(80)); raw.Inputs.Enqueue([]); raw.Inputs.Enqueue([]); var p = new AudezeProvider(t, clock, cached ? NativeTurtleBeachSessionFactory.FromTransport(original) : null); Assert.Equal(((int?)80, (bool?)false), await p.ReadBatteryAsync(a.Path)); Assert.Equal(3, raw.InputHandles.Count); Assert.All(raw.InputHandles, handle => Assert.Equal(1, handle)); }
        else if (family == 1) Assert.Equal((67, false), await new FractalProvider(t, clock, nativeWriteErrorsAsNegative: capability).ReadAsync(a, true));
        else Assert.Equal(("Jabra Evolve2 65", 21, false), await new JabraProvider(t, clock, capability).ReadAsync(a.Path));
        Assert.Equal(family == 0 ? 0 : 1, raw.Errors); Assert.Equal(1, raw.Closed); script.AssertComplete();
    }
    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task UnprovenInjectedWriteExceptionAbortsFractalAndJabraInsteadOfNativeNegativeRead(bool jabra)
    {
        var a = jabra ? Jabra() : Fractal(cable: true); var t = new KeyboardTransactionsTransport([Open(a), Write(jabra ? JabraRequest(0x20) : FractalRequest(0xf1)) with { Failure = new IOException("raw injected output failure") }, Close()]); IHidTransport cached = new HidEnumerationCache(t, Substitute.For<IHidPresenceSource>());
        if (jabra) Assert.Null(await new JabraProvider(cached, t.Clock).ReadAsync(a.Path)); else Assert.Null(await new FractalProvider(cached, t.Clock, t.Caps).ReadAsync(a, true)); t.Complete();
    }
    [Fact]
    public async Task AudezeWriteExceptionStillPerformsSourceTwoExtraControlReadsAndCanRecoverLevel()
    {
        var a = Audeze(); var f = new AudezeTestTransport([TurtleBeachTestWire.Open(a), TurtleBeachTestWire.Write(AudezeBatteryPacket()) with { Failure = new IOException("write failed") }, TurtleBeachTestWire.Input(AudezeBattery(80)), TurtleBeachTestWire.Input(), TurtleBeachTestWire.Close()]); Assert.Equal(((int?)80, (bool?)false), await new AudezeProvider(f, f.Clock, f).ReadBatteryAsync(a.Path)); Assert.Equal(new double[] { 60, 60 }, f.Clock.Delays); f.Complete();
    }
    private sealed class RawApi(MockHidTransport script) : IHidApi, ITurtleBeachInputReportApi
    {
        private IHidDevice? device; public int Closed, Errors; public Queue<byte[]> Inputs = []; public List<nint> InputHandles = [];
        public nint OpenPath(byte[] path) { Assert.Equal(0, path[^1]); device = script.OpenPath(path[..^1]); return 1; }
        public void Close(nint handle) { Assert.Equal(1, handle); Closed++; device!.Dispose(); }
        public int Write(nint handle, byte[] request) { Assert.Equal(1, handle); return device!.Write(request); }
        public int GetInputReport(nint handle, byte[] buffer) { Assert.Equal(7, buffer[0]); Assert.Equal(62, buffer.Length); InputHandles.Add(handle); var r = Inputs.Dequeue(); r.CopyTo(buffer, 0); return r.Length; }
        public int ReadTimeout(nint handle, byte[] buffer, int timeoutMilliseconds) { var r = device!.Read(buffer.Length, timeoutMilliseconds); r.CopyTo(buffer, 0); return r.Length; }
        public string Error(nint handle) { Errors++; return "arbitrary native failure text"; }
        public int SendFeatureReport(nint handle, byte[] report) => throw new InvalidOperationException("No feature send sourced.");
        public int GetFeatureReport(nint handle, byte[] report) => throw new InvalidOperationException("No feature read sourced.");
        public nint Enumerate(ushort vendorId, ushort productId) => throw new InvalidOperationException("Direct helpers do not enumerate.");
        public void FreeEnumeration(nint head) => throw new InvalidOperationException("No enumeration owned.");
        public int SetNonBlocking(nint handle, int nonBlocking) => throw new InvalidOperationException("No mode switch sourced.");
        public int? GetReportDescriptor(nint handle, byte[] buffer) => throw new InvalidOperationException("No descriptor query sourced.");
    }
}
