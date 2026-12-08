using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Core.Transport;
using Xunit;
using static HaloBattery.Tests.HyperXTestWire;

namespace HaloBattery.Tests;

public sealed class HyperXNativeTests
{
    [Theory]
    [InlineData("Incorrect function.", true)] [InlineData("WriteFile 0x00000001", true)] [InlineData("Access is denied", false)]
    public async Task InjectedNativeApiNegativeOutputUsesItsOwnErrorForSourceFeatureFallback(string text, bool fallback)
    {
        var a = Info(0x05b7); var s = new List<HyperXTestStep> { Open(a), Write(Cloud3Request(0x89), -1), Error(text) };
        if (fallback) { s.Add(Send(Cloud3Request(0x89))); s.Add(Read(64, 200, Cloud3Battery())); } s.Add(Close());
        var f = new HyperXTestFixture(s); var raw = new RawApi(f); var transport = new HidApiNative(raw);
        var r = await new HyperXCloud3Provider(transport, f.Clock).QueryAsync(a.Path, 0x89, [0x89, 0x0d]);
        if (fallback) Assert.Equal(Cloud3Battery(), r); else Assert.Null(r); Assert.Equal(1, raw.Errors); Assert.Single(raw.Closed); Assert.Single(raw.HandlesUsed.Distinct()); f.Complete();
    }
    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task NativeKingstonControlPrepareSharesWriteReadAndCloseHandleAndMayFail(bool negativePrepare)
    {
        var a = Info(0x1718); var s = new List<HyperXTestStep> { Open(a), Input() };
        if (negativePrepare) s.Add(Error("prepare failed")); s.Add(Write(KingstonRequest(2))); s.Add(Read(64, 1000, KingstonReply(100))); s.Add(Close());
        var f = new HyperXTestFixture(s); var raw = new RawApi(f) { NegativeInput = negativePrepare };
        Assert.Equal(KingstonReply(100), await new HyperXProvider(new HidApiNative(raw), f.Clock).QueryKingstonAsync(a.Path, 2));
        Assert.Equal(1, raw.InputCalls); Assert.Equal(negativePrepare ? 1 : 0, raw.Errors); Assert.Single(raw.HandlesUsed.Distinct()); Assert.Single(raw.Closed); f.Complete();
    }
    [Fact]
    public async Task NativeCloud3SRefusesOutputThenTriesOtherCollectionWithoutAnyFeatureOrErrorLookup()
    {
        var a = Info(0x02cc); var b = Info(0x02cc, "b", page: 0xffc0);
        var f = new HyperXTestFixture([Open(a), Mode(), Open(b, "b"), Mode("b"), Write(Cloud3SRequest(6), -1), Write(Cloud3SRequest(6), 0, "b"), Read(64, 0, Note(90)), Close(), Close("b")]);
        var raw = new RawApi(f); var factory = NativeHyperXSessionFactory.FromTransport(new HidApiNative(raw));
        var sa = factory.Open(a.Path); sa.SetNonBlocking(true); var sb = factory.Open(b.Path); sb.SetNonBlocking(true);
        try
        {
            var p = new HyperXCloud3SProvider(f, f.Clock, factory); var result = await p.AskAsync(0x02cc, [(a, sa), (b, sb)], 6, "battery");
            Assert.Equal((true, (int?)90), result); Assert.Equal(b.Path, p.SnapshotPaths()[0x02cc]);
        }
        finally { sa.Dispose(); sb.Dispose(); }
        Assert.Equal(0, raw.Errors); Assert.Equal(2, raw.Closed.Count); f.Complete();
    }
    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task NativeCoreNegativeFeatureRefusesWhileZeroCountCanSupplyFeatureAnswer(bool zero)
    {
        var a = Info(0x173f); var s = new List<HyperXTestStep> { Open(a), Send(CoreRequest(), zero ? 0 : -1) }; if (zero) s.Add(Feature(CoreReply(3441))); s.Add(Close());
        var f = new HyperXTestFixture(s); var raw = new RawApi(f); var p = new HyperXCloudCoreProvider(new HidApiNative(raw), f.Clock);
        var r = await p.QueryAsync(a.Path); if (zero) Assert.Equal((3441, (bool?)false), r); else Assert.Null(r);
        Assert.Equal(0, raw.Errors); Assert.Single(raw.Closed); f.Complete();
    }
    [Fact]
    public async Task NativeRawWriteExceptionDoesNotLookUpErrorOrInventFallback()
    {
        var a = Info(0x05b7); var f = new HyperXTestFixture([Open(a), Write(Cloud3Request(0x89)) with { Failure = new IOException("device disconnected") }, Close()]); var raw = new RawApi(f);
        Assert.Null(await new HyperXCloud3Provider(new HidApiNative(raw), f.Clock).QueryAsync(a.Path, 0x89, [0x89, 0x0d])); Assert.Equal(0, raw.Errors); f.Complete();
    }
    [Fact]
    public void NativeSessionKeepsSignedCountAndThrowsForUseAfterCloseWithoutAdditionalCalls()
    {
        var a = Info(0x0696); var f = new HyperXTestFixture([Open(a), Write(Cloud2Request(2), -1), Close()]); var raw = new RawApi(f); var session = new NativeHyperXSessionFactory(raw, raw).Open(a.Path);
        Assert.Equal(-1, session.Write(Cloud2Request(2))); Assert.Equal(0, raw.Errors); session.Dispose(); session.Dispose();
        Assert.Throws<ObjectDisposedException>(() => session.Read(20, 1000)); Assert.Throws<ObjectDisposedException>(() => session.Error()); Assert.Single(raw.Closed); f.Complete();
    }
    private sealed class RawApi(HyperXTestFixture fixture) : IHidApi, IHyperXInputReportApi
    {
        private readonly Dictionary<nint, IHyperXSession> sessions = []; private nint next;
        public bool NegativeInput;
        public int InputCalls, Errors;
        public List<nint> HandlesUsed { get; } = [];
        public List<nint> Closed { get; } = [];
        private IHyperXSession Get(nint handle) { HandlesUsed.Add(handle); return sessions[handle]; }
        public nint OpenPath(byte[] path) { Assert.Equal(0, path[^1]); var session = fixture.Open(path[..^1]); sessions[++next] = session; return next; }
        public void Close(nint handle) { var session = Get(handle); sessions.Remove(handle); Closed.Add(handle); session.Dispose(); }
        public int Write(nint handle, byte[] request) => Get(handle).Write(request);
        public int SendFeatureReport(nint handle, byte[] request) => Get(handle).SendFeatureReport(request);
        public int ReadTimeout(nint handle, byte[] buffer, int timeoutMilliseconds) { var r = Get(handle).Read(buffer.Length, timeoutMilliseconds); r.CopyTo(buffer, 0); return r.Length; }
        public int GetFeatureReport(nint handle, byte[] buffer) { var r = Get(handle).GetFeatureReport(buffer[0], buffer.Length); r.CopyTo(buffer, 0); return r.Length; }
        public int GetInputReport(nint handle, byte[] buffer)
        {
            Assert.Equal(6, buffer[0]); Assert.Equal(62, buffer.Length); Assert.All(buffer.Skip(1), b => Assert.Equal(0, b)); InputCalls++;
            var r = Get(handle).GetInputReport(buffer[0], buffer.Length); r.CopyTo(buffer, 0); return NegativeInput ? -1 : r.Length;
        }
        public string Error(nint handle) { Errors++; return Get(handle).Error(); }
        public int SetNonBlocking(nint handle, int value) { Get(handle).SetNonBlocking(value != 0); return 0; }
        public nint Enumerate(ushort vendorId, ushort productId) => throw new InvalidOperationException("Direct native tests must not enumerate.");
        public void FreeEnumeration(nint head) => throw new InvalidOperationException("No enumeration owned.");
        public int? GetReportDescriptor(nint handle, byte[] buffer) => throw new InvalidOperationException("No descriptor query sourced.");
    }
}
