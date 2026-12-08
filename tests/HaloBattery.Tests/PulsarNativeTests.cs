using HaloBattery.Core.Providers.Generic;
using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Core.Providers.Vendors.Pulsar;
using HaloBattery.Core.Transport;
using HaloBattery.Tests.Golden;
using NSubstitute;
using Xunit;
using static HaloBattery.Tests.PulsarTestWire;

namespace HaloBattery.Tests;

public sealed class PulsarNativeTests
{
    [Theory]
    [InlineData(0, false)] [InlineData(0, true)] [InlineData(1, false)] [InlineData(1, true)] [InlineData(2, false)] [InlineData(2, true)]
    public async Task RealNativeNegativeWriteKeepsCompXAndBitReadingButRefusesSonixFeature(int family, bool cached)
    {
        var a = Info(); var steps = new List<HidReplayStep> { Open(a) };
        if (family == 0) { steps.Add(Read(timeout: 30)); steps.Add(Write(PowerRequest(), count: -1)); steps.Add(Read(reply: Power(42))); }
        else if (family == 1)
        {
            steps.Add(Read(64, 30)); steps.Add(Write(BitRequest(), count: -1)); steps.Add(Read(64, 100, BitReply(90)));
            steps.Add(Write(BitRequest(true), count: -1)); steps.Add(Read(64, 100, BitReply(1, 15)));
        }
        else steps.Add(FeatureSend(count: -1));
        steps.Add(Close()); var script = new MockHidTransport(steps); var raw = new RawApi(script); IHidTransport transport = new HidApiNative(raw);
        if (cached) transport = new HidEnumerationCache(transport, Substitute.For<IHidPresenceSource>());
        var caps = Substitute.For<IGenericHidReportCaps>(); var clock = new PulsarTestClock(); bool? known = cached ? true : null;
        if (family == 0) Assert.Equal(Power(42), await new PulsarProvider(transport, clock, caps, known).QueryAsync(a.Path));
        else if (family == 1) Assert.Equal((90, true), await new BitMouseProtocol(transport, clock, known).ReadPowerAsync(a.Path));
        else Assert.Null(await new PulsarProvider(transport, clock, caps, known).QuerySonixAsync(a.Path));
        Assert.Equal(family == 1 ? 2 : 1, raw.Errors); Assert.Equal(1, raw.Closed); Assert.Empty(caps.ReceivedCalls()); Assert.Empty(clock.Delays); script.AssertComplete();
    }
    [Theory]
    [InlineData(false, false)] [InlineData(false, true)] [InlineData(true, false)] [InlineData(true, true)]
    public async Task RawInjectedWriteExceptionAndOpaqueCallerCacheAreNotMistakenForNativeNegative(bool bit, bool cached)
    {
        var a = Info(); var script = new MockHidTransport([Open(a), Read(bit ? 64 : 17, 30), Write(bit ? BitRequest() : PowerRequest()) with { Failure = new IOException("arbitrary raw transport failure") }, Close()]);
        IHidTransport transport = cached ? new HidEnumerationCache(script, Substitute.For<IHidPresenceSource>()) : script;
        if (bit) Assert.Null(await new BitMouseProtocol(transport).ReadPowerAsync(a.Path));
        else Assert.Null(await new PulsarProvider(transport, caps: Substitute.For<IGenericHidReportCaps>()).QueryAsync(a.Path));
        script.AssertComplete();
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
        public string Error(nint handle) { Errors++; return "arbitrary native failure text must never select protocol branches"; }
        public nint Enumerate(ushort vendorId, ushort productId) => throw new InvalidOperationException("Direct helpers must not enumerate.");
        public void FreeEnumeration(nint head) => throw new InvalidOperationException("No enumeration owned.");
        public int SetNonBlocking(nint handle, int nonBlocking) => throw new InvalidOperationException("No mode switch sourced.");
        public int? GetReportDescriptor(nint handle, byte[] buffer) => throw new InvalidOperationException("No descriptor query sourced.");
    }
}
