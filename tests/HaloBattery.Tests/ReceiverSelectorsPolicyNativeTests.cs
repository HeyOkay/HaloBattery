using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers.Generic;
using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Core.Transport;
using HaloBattery.Tests.Golden;
using NSubstitute;
using Xunit;
using static HaloBattery.Tests.KeyboardTransactionsWire;
using static HaloBattery.Tests.ReceiverSelectorsTestWire;

namespace HaloBattery.Tests;

public sealed class ReceiverSelectorsPolicyNativeTests
{
    [Theory]
    [InlineData(0)] [InlineData(1)] [InlineData(2)] [InlineData(3)]
    public async Task AuthoritativeVidAbsenceAvoidsEveryHidApiAndMetadataCall(int family)
    {
        var raw = Substitute.For<IHidTransport>(); var caps = Substitute.For<IGenericHidReportCaps>(); var presence = Substitute.For<IHidPresenceSource>(); presence.InterfacePaths().Returns(new HashSet<string> { @"\\?\hid#vid_dead&pid_beef#fixture" }); var t = new HidEnumerationCache(raw, presence);
        IDeviceProvider p = family switch { 0 => new DareuProvider(t, caps: caps), 1 => new IRocksProvider(t, caps: caps), 2 => new InphicProvider(t), _ => new RapooProvider(t) }; Assert.Empty(await p.PollAsync()); Assert.Empty(raw.ReceivedCalls()); Assert.Empty(caps.ReceivedCalls()); Assert.Equal(1, t.AbsentSkips); Assert.Equal(0, t.NativeEnumerations);
    }
    [Theory]
    [InlineData(0)] [InlineData(1)] [InlineData(2)] [InlineData(3)]
    public async Task CancellationImmediatelyAfterAcquiringFirstHandleClosesItBeforeAnyIo(int family)
    {
        var a = family switch { 0 => Dareu("r", reply: true), 1 => IRocks("r", reply: true), 2 => Inphic(), _ => Rapoo() }; var t = new KeyboardTransactionsTransport([Open(a, family < 2 ? "r" : "a"), Close(family < 2 ? "r" : "a")]); using var token = new CancellationTokenSource(); t.AfterOpen = token.Cancel;
        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () => { if (family == 0) await new DareuProvider(t, t.Clock, t.Caps).QueryAsync(Dareu().Path, a.Path, token.Token); else if (family == 1) await new IRocksProvider(t, t.Clock, t.Caps).QueryAsync([IRocks(), a], true, token.Token); else if (family == 2) await new InphicProvider(t, t.Clock).ListenAsync(a, 1, new int[] { 0x95 }, 0xfa65, token.Token); else await new RapooProvider(t, t.Clock).ListenAsync(a.Path, cancellationToken: token.Token); }); t.Complete();
    }
    [Theory]
    [InlineData(0, false)] [InlineData(0, true)] [InlineData(1, false)] [InlineData(1, true)] [InlineData(2, false)] [InlineData(2, true)]
    public async Task ActualNativeNegativeFeatureIsIgnoredByDareuButRefusedByIRocksOnlineAndPower(int family, bool cached)
    {
        var c = family == 0 ? Dareu() : IRocks(); var r = family == 0 ? Dareu("r", reply: true) : IRocks("r", reply: true); var s = new List<HidReplayStep> { Open(r, "r"), Open(c, "c"), Read(17, 30, id: "r"), Send(CompxRequest(family == 1 ? (byte)3 : (byte)4), "c", -1) }; if (family == 0) s.Add(Read(17, 250, CompxReply(), "r")); s.Add(Close("r")); s.Add(Close("c"));
        var script = new MockHidTransport(s); var raw = new RawApi(script); IHidTransport t = new HidApiNative(raw); if (cached) t = new HidEnumerationCache(t, Substitute.For<IHidPresenceSource>()); var caps = new KeyboardTransactionsCaps(); bool? known = cached ? true : null;
        if (family == 0) Assert.Equal((55, false), await new DareuProvider(t, new KeyboardTransactionsClock(), caps, known).QueryAsync(c.Path, r.Path)); else { var got = await new IRocksProvider(t, new KeyboardTransactionsClock(), caps, known).QueryAsync([c, r], family == 1); Assert.Equal(family == 1 ? false : (bool?)null, got.Online); Assert.Null(got.Reply); }
        Assert.Empty(caps.Calls); Assert.Equal(1, raw.Errors); Assert.Equal(2, raw.Closed); script.AssertComplete();
    }
    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task ArbitraryRawInjectedFeatureExceptionAbortsAndDoesNotBecomeIgnoredDareuNativeNegative(bool irocks)
    {
        var c = irocks ? IRocks() : Dareu(); var r = irocks ? IRocks("r", reply: true) : Dareu("r", reply: true); var t = new KeyboardTransactionsTransport([Open(r, "r"), Open(c, "c"), Read(17, 30, id: "r"), Send(CompxRequest(irocks ? (byte)3 : (byte)4), "c") with { Failure = new IOException("raw injected error") }, Close("r"), Close("c")]); IHidTransport cached = new HidEnumerationCache(t, Substitute.For<IHidPresenceSource>());
        if (irocks) { var got = await new IRocksProvider(cached, t.Clock, t.Caps).QueryAsync([c, r], true); Assert.False(got.Online); Assert.Null(got.Reply); } else Assert.Null(await new DareuProvider(cached, t.Clock, t.Caps).QueryAsync(c.Path, r.Path)); t.Complete();
    }
    [Fact]
    public async Task CompXOwnersNeverQueryMetadataAndCrossCancellationPreservesOtherLastAndEmptyCaps()
    {
        var dc = Dareu(); var dr = Dareu("dr", reply: true); var ic = IRocks("ic"); var ir = IRocks("ir", reply: true); var s = new List<HidReplayStep> { Enum(0x260d, dc, dr) }; DareuQuery(s, dc, dr, CompxReply(90)); s.Add(Enum(0x14a5, ic, ir)); IRocksQuery(s, ic, ir, power: CompxReply(55)); s.Add(Enum(0x14a5, ic, ir)); IRocksQuery(s, ic, ir, power: CompxReply(99));
        var t = new KeyboardTransactionsTransport(s); var caps = Substitute.For<IGenericHidReportCaps>(); caps.Get(Arg.Any<byte[]>()).Returns(_ => throw new InvalidOperationException("Neither source queries report metadata")); var d = new DareuProvider(t, t.Clock, caps); var i = new IRocksProvider(t, t.Clock, caps); await d.PollAsync(); await i.PollAsync(); var oldD = d.SnapshotState(); var oldI = i.SnapshotState(); using var token = new CancellationTokenSource(); t.AfterClose = token.Cancel;
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => i.PollAsync(token.Token)); Assert.Equal(oldD.Last, d.SnapshotState().Last); Assert.Equal(oldI.Last, i.SnapshotState().Last); Assert.Empty(d.SnapshotState().Caps); Assert.Empty(i.SnapshotState().Caps); Assert.Empty(caps.ReceivedCalls()); t.Complete();
    }
    private sealed class RawApi(MockHidTransport script) : IHidApi
    {
        private readonly Dictionary<nint, IHidDevice> handles = []; private int sequence; public int Closed, Errors;
        public nint OpenPath(byte[] path) { Assert.Equal(0, path[^1]); nint h = ++sequence; handles[h] = script.OpenPath(path[..^1]); return h; }
        public void Close(nint handle) { Closed++; handles[handle].Dispose(); handles.Remove(handle); }
        public int SendFeatureReport(nint handle, byte[] request) => handles[handle].SendFeatureReport(request);
        public int ReadTimeout(nint handle, byte[] buffer, int timeoutMilliseconds) { var r = handles[handle].Read(buffer.Length, timeoutMilliseconds); r.CopyTo(buffer, 0); return r.Length; }
        public string Error(nint handle) { Errors++; return "arbitrary native failure text"; }
        public int Write(nint handle, byte[] request) => throw new InvalidOperationException("No output write sourced.");
        public int GetFeatureReport(nint handle, byte[] buffer) => throw new InvalidOperationException("No feature GET sourced.");
        public nint Enumerate(ushort vendorId, ushort productId) => throw new InvalidOperationException("Direct helpers do not enumerate.");
        public void FreeEnumeration(nint head) => throw new InvalidOperationException("No enumeration owned.");
        public int SetNonBlocking(nint handle, int nonBlocking) => throw new InvalidOperationException("No mode switch sourced.");
        public int? GetReportDescriptor(nint handle, byte[] buffer) => throw new InvalidOperationException("No descriptor query sourced.");
    }
}
