using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Core.Transport;
using HaloBattery.Tests.Golden;
using NSubstitute;
using Xunit;
using static HaloBattery.Tests.SteelSeriesTestWire;

namespace HaloBattery.Tests;

public sealed class SteelSeriesNativeTests
{
    [Theory]
    [InlineData(0, false)] [InlineData(0, true)]
    [InlineData(1, false)] [InlineData(1, true)]
    [InlineData(2, false)] [InlineData(2, true)]
    public async Task ActualNativeNegativeWriteKeepsMainSourceReadAfterIgnoredReturn(int family, bool cached)
    {
        var a = Info(); var steps = new List<HidReplayStep> { Open(a) };
        if (family == 0) { steps.Add(Write([0, 0xb0], -1)); steps.Add(Read([0xb0, 3, 64, 3], timeout: 100)); }
        else if (family == 1) { steps.Add(Write(Packet(64, 0, 0xd2), -1)); steps.Add(Read([0xd2, 0x95], timeout: 100)); }
        else { steps.Add(Write([6, 0x12], -1)); steps.Add(Read([6, 0x12, 0, 51], timeout: 100)); }
        steps.Add(Close()); var script = new MockHidTransport(steps); var raw = new RawApi(script); IHidTransport transport = new HidApiNative(raw);
        if (cached) transport = new HidEnumerationCache(transport, Substitute.For<IHidPresenceSource>());
        var p = new SteelSeriesProvider(transport, nativeWriteErrorsAsNegative: cached ? true : null);
        if (family == 0) Assert.Equal(new byte[] { 0xb0, 3, 64, 3 }, await p.ReadAsync(a.Path));
        else if (family == 1) Assert.Equal(new byte[] { 0xd2, 0x95 }, await p.ReadMouseAsync(a.Path, SteelSeriesParser.Aerox3, new([0, 0xd2], 0xd2)));
        else Assert.Equal(((int?)51, false, true), (await p.RunExchangeAsync(a.Path, SteelSeriesClassicExchange.Arctis1)).Reading);
        Assert.Equal(1, raw.Errors); Assert.Equal(1, raw.Closed); script.AssertComplete();
    }
    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task ActualNativeRefusedEliteCollectionFallsThroughAndZeroWriteIsAccepted(bool cached)
    {
        var a = Info(); var b = Info(page: 0xff00, path: "b");
        var script = new MockHidTransport([Open(a), Mode(), Open(b, "b"), Mode("b"), Write(Packet(64, 1, 0xb0), -1), Write(Packet(64, 1, 0xb0), 0, "b"), Read(Direct()), Read(id: "b"), Close(), Close("b")]);
        var raw = new RawApi(script); IHidTransport transport = new HidApiNative(raw);
        if (cached) transport = new HidEnumerationCache(transport, Substitute.For<IHidPresenceSource>());
        var p = new SteelSeriesEliteProvider(transport); var handles = await p.OpenAsync([b, a]);
        try
        {
            Assert.Equal(b.Path, await p.SendAsync(0x2244, handles)); var result = await p.ListenAsync(handles);
            Assert.Equal((31, false), result.Level); Assert.Equal(8, result.Power);
        }
        finally { SteelSeriesEliteProvider.Close(handles); }
        Assert.Equal(1, raw.Errors); Assert.Equal(2, raw.Closed); script.AssertComplete();
    }
    private sealed class RawApi(MockHidTransport script) : IHidApi
    {
        private readonly Dictionary<nint, IHidDevice> devices = []; private nint next;
        public int Closed, Errors;
        public nint Enumerate(ushort vid, ushort pid) => throw new InvalidOperationException("Direct queries must not enumerate.");
        public void FreeEnumeration(nint head) => throw new InvalidOperationException("No enumeration owned.");
        public nint OpenPath(byte[] path) { Assert.Equal(0, path[^1]); var device = script.OpenPath(path[..^1]); devices[++next] = device; return next; }
        public void Close(nint handle) { var device = devices[handle]; devices.Remove(handle); Closed++; device.Dispose(); }
        public int Write(nint handle, byte[] request) => devices[handle].Write(request);
        public int SendFeatureReport(nint handle, byte[] request) => throw new InvalidOperationException("No feature command sourced.");
        public int GetFeatureReport(nint handle, byte[] buffer) => throw new InvalidOperationException("No feature read sourced.");
        public int ReadTimeout(nint handle, byte[] buffer, int timeout) { var r = devices[handle].Read(buffer.Length, timeout); r.CopyTo(buffer, 0); return r.Length; }
        public int SetNonBlocking(nint handle, int value) { devices[handle].SetNonBlocking(value != 0); return 0; }
        public string Error(nint handle) { Errors++; return "arbitrary native failure text must not affect decisions"; }
        public int? GetReportDescriptor(nint handle, byte[] buffer) => throw new InvalidOperationException("No descriptor query sourced.");
    }
}
