using HaloBattery.Core.Providers.Generic;
using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Core.Transport;
using HaloBattery.Tests.Golden;
using NSubstitute;
using static HaloBattery.Tests.AsusTestWire;

namespace HaloBattery.Tests;

public sealed class AsusNativeTests
{
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task ActualHidApiNativeNegativeOutputOrFeatureResultPreservesIgnoredReturnSemantics(bool feature, bool cached)
    {
        var info = Info(feature ? 0x18d6 : 0x1a72); var steps = new List<HidReplayStep> { Open(info) };
        if (feature) { steps.Add(SendFeature() with { Result = -1 }); steps.Add(Feature(Headset(3831))); }
        else { steps.Add(Mode(true)); steps.Add(Read(65, 0)); steps.Add(Mode(false)); steps.Add(Write(Packet(65, 0, 0x12, 7)) with { Result = -1 }); steps.Add(Read(65, 300, Mouse(55))); }
        steps.Add(Close()); var script = new MockHidTransport(steps); var raw = new RawApi(script); IHidTransport transport = new HidApiNative(raw);
        if (cached) transport = new HidEnumerationCache(transport, Substitute.For<IHidPresenceSource>());
        var caps = Substitute.For<IGenericHidReportCaps>(); var clock = new AsusTestClock(); var provider = new AsusProvider(transport, clock, caps, nativeWriteErrorsAsNegative: cached ? true : null);
        if (feature) Assert.Equal(75, (await provider.ReadHeadsetAsync(info.Path))?.Level);
        else Assert.Equal(55, (await provider.ReadMouseAsync(info.Path, 1))?.Level);
        Assert.Equal(1, raw.Errors); Assert.Equal(1, raw.Closed); Assert.Empty(caps.ReceivedCalls()); script.AssertComplete();
    }

    private sealed class RawApi(MockHidTransport script) : IHidApi
    {
        private IHidDevice? device;
        public int Closed, Errors;
        public nint Enumerate(ushort vid, ushort pid) => throw new InvalidOperationException("Direct helper must not enumerate.");
        public void FreeEnumeration(nint head) => throw new InvalidOperationException("No enumeration owned.");
        public nint OpenPath(byte[] path) { Assert.Equal(0, path[^1]); device = script.OpenPath(path[..^1]); return 1; }
        public void Close(nint handle) { Closed++; device!.Dispose(); }
        public int Write(nint handle, byte[] request) => device!.Write(request);
        public int SendFeatureReport(nint handle, byte[] request) => device!.SendFeatureReport(request);
        public int GetFeatureReport(nint handle, byte[] buffer) { var response = device!.GetFeatureReport(buffer[0], buffer.Length); response.CopyTo(buffer, 0); return response.Length; }
        public int ReadTimeout(nint handle, byte[] buffer, int timeout) { var response = device!.Read(buffer.Length, timeout); response.CopyTo(buffer, 0); return response.Length; }
        public int SetNonBlocking(nint handle, int value) { device!.SetNonBlocking(value != 0); return 0; }
        public string Error(nint handle) { Errors++; return "arbitrary native failure text must never select protocol branches"; }
        public int? GetReportDescriptor(nint handle, byte[] buffer) => throw new InvalidOperationException("No descriptor query sourced.");
    }
}
