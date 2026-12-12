using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Core.Transport;
using NSubstitute;
using Xunit;
using static HaloBattery.Tests.TurtleBeachTestWire;

namespace HaloBattery.Tests;

public sealed class TurtleBeachNativeTests
{
    [Theory]
    [InlineData(-1)] [InlineData(0)] [InlineData(61)] [InlineData(62)]
    public void NativeSessionPreservesRawSignedWriteCountAndUsesSameHandleForControlInput(int count)
    {
        var raw = new NativeFake { WriteResult = count };
        raw.OnInput = (handle, buffer) => { Assert.Equal(7, buffer[0]); Assert.Equal(62, buffer.Length); Assert.All(buffer.Skip(1), b => Assert.Equal(0, b)); new byte[] { 7, 1, 0, 65 }.CopyTo(buffer, 0); return 4; };
        var factory = new NativeTurtleBeachSessionFactory(raw, raw); var session = factory.Open("fixture"u8.ToArray());
        Assert.Equal(count, session.Write(SInf())); Assert.Equal(new byte[] { 7, 1, 0, 65 }, session.GetInputReport(7, 62));
        Assert.Equal(SInf(), Assert.Single(raw.Writes).Bytes); Assert.Equal(Assert.Single(raw.Writes).Handle, Assert.Single(raw.InputHandles));
        Assert.Equal("fixture\0"u8.ToArray(), Assert.Single(raw.OpenedPaths)); Assert.Equal(0, raw.Errors);
        session.Dispose(); session.Dispose(); Assert.Single(raw.ClosedHandles);
        Assert.Throws<ObjectDisposedException>(() => session.GetInputReport(7, 62));
        Assert.Throws<ObjectDisposedException>(() => session.Write(SInf()));
    }
    [Theory]
    [InlineData(0)] [InlineData(-1)]
    public void NativeZeroInputIsEmptyAndNegativeInputThrowsWithoutLosingHandle(int count)
    {
        var raw = new NativeFake { OnInput = (_, _) => count }; var factory = new NativeTurtleBeachSessionFactory(raw, raw);
        using (var session = factory.Open("fixture"u8.ToArray()))
        {
            if (count < 0) Assert.Throws<IOException>(() => session.GetInputReport(7, 62));
            else Assert.Empty(session.GetInputReport(7, 62));
        }
        Assert.Single(raw.ClosedHandles); Assert.Equal(count < 0 ? 1 : 0, raw.Errors);
    }
    [Fact]
    public void NativeOpenFailureDoesNotCreateOrCloseAnUnownedHandle()
    {
        var raw = new NativeFake { FailOpen = true }; var factory = new NativeTurtleBeachSessionFactory(raw, raw);
        Assert.Throws<IOException>(() => factory.Open("fixture"u8.ToArray())); Assert.Empty(raw.ClosedHandles); Assert.Equal(1, raw.Errors);
    }
    [Fact]
    public void NativeInputCannotReturnMoreBytesThanAllocatedBuffer()
    {
        var raw = new NativeFake { OnInput = (_, buffer) => buffer.Length + 1 }; var factory = new NativeTurtleBeachSessionFactory(raw, raw);
        using (var session = factory.Open("fixture"u8.ToArray())) Assert.Throws<IOException>(() => session.GetInputReport(7, 62));
        Assert.Single(raw.ClosedHandles);
    }
    [Fact]
    public void TwoNativeSessionsOwnSeparateHandlesWithoutFeatureOrInterruptReadFallback()
    {
        var raw = new NativeFake { OnInput = (_, buffer) => { buffer[0] = 7; return 1; } }; var factory = new NativeTurtleBeachSessionFactory(raw, raw);
        using (var a = factory.Open("a"u8.ToArray()))
        using (var b = factory.Open("b"u8.ToArray())) { a.Write(SInf()); b.Write(Gsi()); a.GetInputReport(7, 62); b.GetInputReport(7, 62); }
        Assert.Equal(2, raw.ClosedHandles.Distinct().Count()); Assert.Equal(raw.Writes.Select(w => w.Handle), raw.InputHandles);
    }
    [Fact]
    public async Task DisposeWaitsForInFlightControlInputBeforeClosingNativeHandle()
    {
        using var entered = new ManualResetEventSlim(); using var release = new ManualResetEventSlim(); using var disposeStarted = new ManualResetEventSlim();
        int inInput = 0;
        var raw = new NativeFake(); raw.OnInput = (_, _) => { Interlocked.Exchange(ref inInput, 1); entered.Set(); Assert.True(release.Wait(TimeSpan.FromSeconds(5))); Interlocked.Exchange(ref inInput, 0); return 0; };
        raw.OnClose = _ => Assert.Equal(0, Volatile.Read(ref inInput)); var session = new NativeTurtleBeachSessionFactory(raw, raw).Open("fixture"u8.ToArray());
        var read = Task.Run(() => session.GetInputReport(7, 62)); Task? dispose = null;
        try
        {
            Assert.True(entered.Wait(TimeSpan.FromSeconds(5)));
            dispose = Task.Run(() => { disposeStarted.Set(); session.Dispose(); }); Assert.True(disposeStarted.Wait(TimeSpan.FromSeconds(5)));
            Assert.NotSame(dispose, await Task.WhenAny(dispose, Task.Delay(20))); Assert.Empty(raw.ClosedHandles);
        }
        finally { release.Set(); await read; if (dispose is not null) await dispose; session.Dispose(); }
        Assert.Single(raw.ClosedHandles);
    }
    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task ActualNativeNegativeWriteKeepsSinfAndCoapDifferentSourceSemantics(bool coap)
    {
        var raw = new NativeFake { WriteResult = -1, OnInput = (_, _) => 0 }; var factory = new NativeTurtleBeachSessionFactory(raw, raw);
        var clock = new TurtleBeachTestClock(); var p = new TurtleBeachProvider(Substitute.For<IHidTransport>(), clock, factory);
        var result = coap ? await p.ReadCoapAsync("fixture"u8.ToArray()) : await p.ReadSinfAsync("fixture"u8.ToArray());
        Assert.Equal(((int?)null, (string?)null, (bool?)null), result);
        if (coap) { Assert.Equal(CoapEnable(), Assert.Single(raw.Writes).Bytes); Assert.Equal(5, raw.InputHandles.Count); }
        else { Assert.Equal(new[] { SInf(), Gsi(), Gsi(true) }, raw.Writes.Select(w => w.Bytes)); Assert.Empty(raw.InputHandles); }
        Assert.Empty(clock.Delays); Assert.Single(raw.ClosedHandles); Assert.Equal(0, raw.Errors);
    }
    [Fact]
    public async Task ActualNativeZeroCoapWritesCanReturnLevelWithoutClaimingCharging()
    {
        var raw = new NativeFake { WriteResult = 0 }; int reads = 0; var response = Status(100, true)[0];
        raw.OnInput = (_, buffer) => { if (++reads <= 10) return 0; response.CopyTo(buffer, 0); return response.Length; };
        var clock = new TurtleBeachTestClock(); var p = new TurtleBeachProvider(Substitute.For<IHidTransport>(), clock, new NativeTurtleBeachSessionFactory(raw, raw));
        var result = await p.ReadCoapAsync("fixture"u8.ToArray()); Assert.Equal(100, result.Level); Assert.Null(result.Charging);
        Assert.Equal(new[] { CoapEnable(), CoapGet() }, raw.Writes.Select(w => w.Bytes)); Assert.Equal(11, reads); Assert.Single(raw.ClosedHandles);
    }
    private sealed class NativeFake : IHidApi, ITurtleBeachInputReportApi
    {
        private nint next;
        public bool FailOpen;
        public int WriteResult = 62, Errors;
        public Func<nint, byte[], int>? OnInput;
        public Action<nint>? OnClose;
        public List<byte[]> OpenedPaths { get; } = [];
        public List<(nint Handle, byte[] Bytes)> Writes { get; } = [];
        public List<nint> InputHandles { get; } = [];
        public List<nint> ClosedHandles { get; } = [];
        public nint OpenPath(byte[] path) { OpenedPaths.Add(path.ToArray()); return FailOpen ? 0 : ++next; }
        public void Close(nint handle) { OnClose?.Invoke(handle); ClosedHandles.Add(handle); }
        public int Write(nint handle, byte[] data) { Writes.Add((handle, data.ToArray())); return WriteResult; }
        public int GetInputReport(nint handle, byte[] buffer) { InputHandles.Add(handle); return OnInput?.Invoke(handle, buffer) ?? 0; }
        public string Error(nint handle) { Errors++; return "arbitrary raw native error"; }
        public nint Enumerate(ushort vendorId, ushort productId) => throw new InvalidOperationException("Session must not enumerate.");
        public void FreeEnumeration(nint head) => throw new InvalidOperationException("Session has no enumeration.");
        public int SendFeatureReport(nint handle, byte[] data) => throw new InvalidOperationException("Feature report is not GET_INPUT_REPORT.");
        public int GetFeatureReport(nint handle, byte[] buffer) => throw new InvalidOperationException("Feature read is not GET_INPUT_REPORT.");
        public int ReadTimeout(nint handle, byte[] buffer, int timeoutMilliseconds) => throw new InvalidOperationException("Interrupt read is not GET_INPUT_REPORT.");
        public int SetNonBlocking(nint handle, int nonBlocking) => throw new InvalidOperationException("No mode change is sourced.");
        public int? GetReportDescriptor(nint handle, byte[] buffer) => throw new InvalidOperationException("No descriptor query is sourced.");
    }
    [Fact]
    public void FromTransportKeepsInjectedNativeApiAndItsControlInputCapabilityTogether()
    {
        var raw = new NativeFake { OnInput = (_, buffer) => { buffer[0] = 7; buffer[1] = 0x55; return 2; } };
        var factory = NativeTurtleBeachSessionFactory.FromTransport(new HidApiNative(raw));
        using (var session = factory.Open("fixture"u8.ToArray()))
        { Assert.Equal(62, session.Write(SInf())); Assert.Equal(new byte[] { 7, 0x55 }, session.GetInputReport(7, 62)); }
        Assert.Single(raw.OpenedPaths); Assert.Single(raw.Writes); Assert.Single(raw.InputHandles); Assert.Single(raw.ClosedHandles);
        Assert.Equal(raw.Writes[0].Handle, raw.InputHandles[0]); Assert.Equal(raw.InputHandles[0], raw.ClosedHandles[0]);
    }
    [Fact]
    public void FromTransportNeverInventsRealBackendForUnknownNativeApiOrOpaqueCache()
    {
        var unknown = new WithoutInput(); var native = new HidApiNative(unknown);
        Assert.Throws<IOException>(() => NativeTurtleBeachSessionFactory.FromTransport(native).Open("fixture"u8.ToArray())); Assert.Equal(0, unknown.Calls);
        var raw = new NativeFake(); var opaque = new HidEnumerationCache(new HidApiNative(raw), Substitute.For<IHidPresenceSource>());
        Assert.Throws<IOException>(() => NativeTurtleBeachSessionFactory.FromTransport(opaque).Open("fixture"u8.ToArray()));
        Assert.Empty(raw.OpenedPaths); Assert.Empty(raw.Writes); Assert.Empty(raw.InputHandles); Assert.Empty(raw.ClosedHandles); Assert.Equal(0, raw.Errors);
    }
    private sealed class WithoutInput : IHidApi
    {
        public int Calls;
        private T Unexpected<T>() { Calls++; throw new InvalidOperationException("Unknown native backend must remain untouched."); }
        public nint OpenPath(byte[] path) => Unexpected<nint>();
        public void Close(nint handle) { Unexpected<int>(); }
        public int Write(nint handle, byte[] data) => Unexpected<int>();
        public string Error(nint handle) => Unexpected<string>();
        public nint Enumerate(ushort vendorId, ushort productId) => Unexpected<nint>();
        public void FreeEnumeration(nint head) { Unexpected<int>(); }
        public int SendFeatureReport(nint handle, byte[] data) => Unexpected<int>();
        public int GetFeatureReport(nint handle, byte[] buffer) => Unexpected<int>();
        public int ReadTimeout(nint handle, byte[] buffer, int timeoutMilliseconds) => Unexpected<int>();
        public int SetNonBlocking(nint handle, int nonBlocking) => Unexpected<int>();
        public int? GetReportDescriptor(nint handle, byte[] buffer) => Unexpected<int?>();
    }
}
