using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Core.Transport;
using HaloBattery.Tests.Golden;
using NSubstitute;
using Xunit;
using static HaloBattery.Tests.KeyboardTransactionsWire;

namespace HaloBattery.Tests;

public sealed class KeyboardTransactionsNativeTests
{
    [Theory]
    [InlineData(0, false)] [InlineData(0, true)] [InlineData(1, false)] [InlineData(1, true)] [InlineData(2, false)] [InlineData(2, true)]
    [InlineData(3, false)] [InlineData(3, true)] [InlineData(4, false)] [InlineData(4, true)]
    public async Task NativeSignedNegativeIsPreservedOnlyAtKnownNativeBoundaryIncludingExplicitOpaqueCache(int family, bool cached)
    {
        var a = Info(0x3434, 0xd028, page: 0xffc1, usage: 1); var s = new List<HidReplayStep> { Open(a) };
        if (family == 0) { s.Add(Send(KeyRequest(), result: -1)); s.Add(Write(KeyRequest())); s.Add(Read(64, 500, KeyReply(72))); }
        else if (family == 1) { s.Add(Write(CherryRequest(), result: -1)); s.Add(Read(64, 250, CherryReply(72))); }
        else if (family == 2)
        {
            Transaction(s, 0xaa, 1); Transaction(s, 0x1a, 72);
            for (int i = 1; i < s.Count; i++) if (s[i].Operation == HidReplayOperation.Write) s[i] = s[i] with { Result = -1 };
        }
        else { s.Add(Send(F7Request(family == 4), result: -1)); s.Add(Feature(family == 3 ? MonsReply(72) : RoyuanReply(72))); }
        s.Add(Close()); var script = new MockHidTransport(s); var raw = new RawApi(script); IHidTransport t = new HidApiNative(raw); if (cached) t = new HidEnumerationCache(t, Substitute.For<IHidPresenceSource>());
        var clock = new KeyboardTransactionsClock(); bool? known = cached ? true : null;
        if (family == 0) Assert.Equal((72, false), await new KeychronProvider(t, clock, known).QueryAsync(a));
        else if (family == 1) Assert.Equal((72, false), await new CherryProvider(t, clock, nativeWriteErrorsAsNegative: known).QueryAsync(a.Path, 0xea));
        else if (family == 2) Assert.Equal(72, await new LofreeProvider(t, clock, nativeWriteErrorsAsNegative: known).QueryAsync(a.Path));
        else if (family == 3) Assert.Equal((72, 100, 1), await new MonsgeekProvider(t, clock, known).QueryAsync(a.Path, 0x5026));
        else Assert.Equal((72, true), await new RoyuanProvider(t, clock, known).QueryAsync(a.Path));
        Assert.Equal(family == 2 ? 6 : 1, raw.Errors); Assert.Equal(1, raw.Closed); script.AssertComplete();
    }
    [Theory]
    [InlineData(0)] [InlineData(1)] [InlineData(2)] [InlineData(3)] [InlineData(4)]
    public async Task UnprovenInjectedWriteExceptionUsesSourceSpecificExceptionPolicyInsteadOfNativeNegativePolicy(int family)
    {
        var a = Info(0x3434, 0xd028, page: 0xffc1, usage: 1); var s = new List<HidReplayStep> { Open(a) };
        s.Add((family is 0 or 3 or 4 ? Send(family == 0 ? KeyRequest() : F7Request(family == 4)) : Write(family == 1 ? CherryRequest() : LofreeFrame(1))) with { Failure = new IOException("raw injected error") });
        if (family == 0) { s.Add(Write(KeyRequest())); s.Add(Read(64, 500, KeyReply(72))); }
        if (family == 1) { s.Add(Write(CherryRequest())); s.Add(Read(64, 250, CherryReply(72))); }
        s.Add(Close()); var t = new KeyboardTransactionsTransport(s); IHidTransport cache = new HidEnumerationCache(t, Substitute.For<IHidPresenceSource>());
        if (family == 0) Assert.Equal((72, false), await new KeychronProvider(cache, t.Clock).QueryAsync(a));
        else if (family == 1) Assert.Equal((72, false), await new CherryProvider(cache, t.Clock, t.Caps).QueryAsync(a.Path, 0xea));
        else if (family == 2) Assert.Null(await new LofreeProvider(cache, t.Clock, t.Caps).QueryAsync(a.Path));
        else if (family == 3) Assert.Null(await new MonsgeekProvider(cache, t.Clock).QueryAsync(a.Path, 0x5026));
        else Assert.Null(await new RoyuanProvider(cache, t.Clock).QueryAsync(a.Path)); t.Complete();
    }
    private sealed class RawApi(MockHidTransport script) : IHidApi
    {
        private IHidDevice? device;
        public int Closed, Errors;
        public nint OpenPath(byte[] path) { Assert.Equal(0, path[^1]); device = script.OpenPath(path[..^1]); return 1; }
        public void Close(nint handle) { Closed++; device!.Dispose(); }
        public int Write(nint handle, byte[] request) => device!.Write(request);
        public int SendFeatureReport(nint handle, byte[] request) => device!.SendFeatureReport(request);
        public int GetFeatureReport(nint handle, byte[] buffer) { var r = device!.GetFeatureReport(buffer[0], buffer.Length); r.CopyTo(buffer, 0); return r.Length; }
        public int ReadTimeout(nint handle, byte[] buffer, int timeoutMilliseconds) { var r = device!.Read(buffer.Length, timeoutMilliseconds); r.CopyTo(buffer, 0); return r.Length; }
        public string Error(nint handle) { Errors++; return "arbitrary native failure; never infer protocol from this text"; }
        public nint Enumerate(ushort vendorId, ushort productId) => throw new InvalidOperationException("No enumeration sourced by query helper.");
        public void FreeEnumeration(nint head) => throw new InvalidOperationException("No enumeration owned.");
        public int SetNonBlocking(nint handle, int nonBlocking) => throw new InvalidOperationException("No mode switch sourced.");
        public int? GetReportDescriptor(nint handle, byte[] buffer) => throw new InvalidOperationException("No descriptor query sourced.");
    }
}
