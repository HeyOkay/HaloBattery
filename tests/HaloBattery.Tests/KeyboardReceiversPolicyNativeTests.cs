using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers.Generic;
using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Core.Transport;
using HaloBattery.Tests.Golden;
using NSubstitute;
using Xunit;
using static HaloBattery.Tests.KeyboardTransactionsWire;
using static HaloBattery.Tests.KeyboardReceiversTestWire;

namespace HaloBattery.Tests;

public sealed class KeyboardReceiversPolicyNativeTests
{
    [Theory]
    [InlineData(0)] [InlineData(1)] [InlineData(2)]
    public async Task AuthoritativeVidAbsenceAvoidsAllHidMetadataAndActivityStart(int family)
    {
        var raw = Substitute.For<IHidTransport>(); var caps = Substitute.For<IGenericHidReportCaps>(); var presence = Substitute.For<IHidPresenceSource>(); presence.InterfacePaths().Returns(new HashSet<string> { @"\\?\hid#vid_dead&pid_beef#fixture" }); var t = new HidEnumerationCache(raw, presence); var activity = new MchoseFakeActivity(); using var atk = new AtkKeyboardProvider(t, activity: activity);
        IDeviceProvider p = family switch { 0 => new AulaF108Provider(t, caps: caps), 1 => new AttackSharkX66Provider(t), _ => atk }; Assert.Empty(await p.PollAsync()); Assert.Empty(raw.ReceivedCalls()); Assert.Empty(caps.ReceivedCalls()); Assert.Equal(0, activity.Starts); Assert.Equal(1, t.AbsentSkips); Assert.Equal(0, t.NativeEnumerations);
    }
    [Theory]
    [InlineData(0)] [InlineData(1)] [InlineData(2)]
    public async Task CancellationAtOpenCleansHandleAndWritesNoCommands(int family)
    {
        var a = Aula(); var t = new KeyboardTransactionsTransport([Open(a), Close()]); using var c = new CancellationTokenSource(); t.AfterOpen = c.Cancel;
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Query(family, t, t.Clock, t.Caps, a, null, c.Token)); t.Complete(); Assert.Empty(t.Caps.Calls);
    }
    [Theory]
    [InlineData(0, false)] [InlineData(0, true)] [InlineData(1, false)] [InlineData(1, true)] [InlineData(2, false)] [InlineData(2, true)]
    public async Task ActualNativeNegativeRejectsSonixButAtkIgnoresItAndReadsItsMatchingSequence(int family, bool cached)
    {
        var a = Aula(); var s = new List<HidReplayStep> { Open(a), Write(family == 2 ? AtkRequest() : SonixRequest(), result: -1) }; if (family == 2) s.Add(Read(64, 100, AtkReply(61))); s.Add(Close());
        var script = new MockHidTransport(s); var raw = new RawApi(script); IHidTransport t = new HidApiNative(raw); if (cached) t = new HidEnumerationCache(t, Substitute.For<IHidPresenceSource>()); var caps = new KeyboardTransactionsCaps(); caps.Set(a, 33, 33); var result = await Query(family, t, new KeyboardTransactionsClock(), caps, a, cached ? true : null);
        Assert.Equal(family == 2 ? 61 : (int?)null, result); Assert.Equal(1, raw.Errors); Assert.Equal(1, raw.Closed); script.AssertComplete();
    }
    [Theory]
    [InlineData(0)] [InlineData(1)] [InlineData(2)]
    public async Task UnknownInjectedCacheDoesNotConvertArbitraryIoExceptionToAcceptedWrite(int family)
    {
        var a = Aula(); var t = new KeyboardTransactionsTransport([Open(a), Write(family == 2 ? AtkRequest() : SonixRequest()) with { Failure = new IOException("raw transport failure") }, Close()]); t.Caps.Set(a, 33, 33); IHidTransport cached = new HidEnumerationCache(t, Substitute.For<IHidPresenceSource>());
        Assert.Null(await Query(family, cached, t.Clock, t.Caps, a)); t.Complete();
    }
    private static async Task<int?> Query(int family, IHidTransport t, HaloBattery.Core.Abstractions.IClock clock, IGenericHidReportCaps caps, HidDeviceInfo a, bool? native = null, CancellationToken token = default)
    {
        if (family == 0) return await new AulaF108Provider(t, clock, caps, native).QueryAsync(a.Path, token);
        if (family == 1) return await new AttackSharkX66Provider(t, clock, native).AskAsync(a.Path, token);
        using var p = new AtkKeyboardProvider(t, clock, new MchoseFakeActivity(), () => clock.UnixSeconds, nativeWriteErrorsAsNegative: native); var r = await p.ReadAsync(a.Path, token); return r?.Level;
    }
    private sealed class RawApi(MockHidTransport script) : IHidApi
    {
        private IHidDevice? device; public int Closed, Errors;
        public nint OpenPath(byte[] path) { Assert.Equal(0, path[^1]); device = script.OpenPath(path[..^1]); return 1; }
        public void Close(nint handle) { Closed++; device!.Dispose(); }
        public int Write(nint handle, byte[] request) => device!.Write(request);
        public int ReadTimeout(nint handle, byte[] buffer, int timeoutMilliseconds) { var r = device!.Read(buffer.Length, timeoutMilliseconds); r.CopyTo(buffer, 0); return r.Length; }
        public string Error(nint handle) { Errors++; return "arbitrary native failure text"; }
        public int SendFeatureReport(nint handle, byte[] request) => throw new InvalidOperationException("No feature send sourced.");
        public int GetFeatureReport(nint handle, byte[] buffer) => throw new InvalidOperationException("No feature read sourced.");
        public nint Enumerate(ushort vendorId, ushort productId) => throw new InvalidOperationException("Direct helpers must not enumerate.");
        public void FreeEnumeration(nint head) => throw new InvalidOperationException("No enumeration owned.");
        public int SetNonBlocking(nint handle, int nonBlocking) => throw new InvalidOperationException("No mode switch sourced.");
        public int? GetReportDescriptor(nint handle, byte[] buffer) => throw new InvalidOperationException("No descriptor query sourced.");
    }
}
