using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Core.Transport;
using HaloBattery.Tests.Golden;
using NSubstitute;
using Xunit;
using static HaloBattery.Tests.CompxBatchOneWire;

namespace HaloBattery.Tests;

public sealed class CompxBatchOneNativeTests
{
    [Theory]
    [InlineData(0, false)] [InlineData(0, true)] [InlineData(1, false)] [InlineData(1, true)] [InlineData(2, false)] [InlineData(2, true)]
    public async Task ActualNativeNegativeWriteKeepsThreeSourceSendPoliciesDistinct(int family, bool cached)
    {
        var cmd = Info(family == 1 ? 0xfa7c : 0xfa07); var rep = ReplyInfo(); var r11 = R11(); var steps = new List<HidReplayStep>();
        if (family == 0) { steps.Add(Open(rep, "rep")); steps.Add(Open(cmd, "cmd")); steps.Add(Feature(result: -1)); steps.Add(Read(Areson())); steps.Add(Close("cmd")); steps.Add(Close("rep")); }
        else if (family == 1) { steps.Add(Open(cmd, "cmd")); steps.Add(Feature(result: -1)); steps.Add(Close("cmd")); }
        else { steps.Add(Open(r11, "r11")); steps.Add(Read(id: "r11", length: 17, timeout: 30)); steps.Add(Write(-1)); steps.Add(Read(Power(85, true), "r11", 17)); steps.Add(Close("r11")); }
        var script = new MockHidTransport(steps); var raw = new RawApi(script); IHidTransport transport = new HidApiNative(raw);
        if (cached) transport = new HidEnumerationCache(transport, Substitute.For<IHidPresenceSource>());
        var clock = new CompxBatchOneClock(); var caps = new CompxBatchOneCaps(); caps.Set(cmd, input: 6, feature: 17); bool? known = cached ? true : null;
        if (family == 0) Assert.Equal((80, false), await new AresonProvider(transport, clock, caps, known).ReadAsync(cmd.Path, rep.Path));
        else if (family == 1) Assert.Null(await new FantechProvider(transport, clock, caps, known).ReadAsync(cmd, [cmd]));
        else Assert.Equal((85, true), await new AttackSharkR11Provider(transport, clock, caps, known).QueryAsync(r11.Path));
        Assert.Equal(1, raw.Errors); Assert.Equal(family == 0 ? 2 : 1, raw.Closed); script.AssertComplete();
    }
    [Theory]
    [InlineData(false, false)] [InlineData(false, true)] [InlineData(true, false)] [InlineData(true, true)]
    public async Task RawInjectedExceptionAbortsRatherThanBeingNormalizedInsideOpaqueCache(bool r11, bool cached)
    {
        var cmd = Info(); var rep = ReplyInfo(); var a = R11(); var steps = new List<HidReplayStep>();
        if (r11) { steps.Add(Open(a, "r11")); steps.Add(Read(id: "r11", length: 17, timeout: 30)); steps.Add(Write() with { Failure = new IOException("raw") }); steps.Add(Close("r11")); }
        else { steps.Add(Open(rep, "rep")); steps.Add(Open(cmd, "cmd")); steps.Add(Feature() with { Failure = new IOException("raw") }); steps.Add(Close("cmd")); steps.Add(Close("rep")); }
        var script = new MockHidTransport(steps); IHidTransport transport = cached ? new HidEnumerationCache(script, Substitute.For<IHidPresenceSource>()) : script;
        if (r11) Assert.Null(await new AttackSharkR11Provider(transport).QueryAsync(a.Path));
        else Assert.Null(await new AresonProvider(transport).ReadAsync(cmd.Path, rep.Path)); script.AssertComplete();
    }
    private sealed class RawApi(MockHidTransport script) : IHidApi
    {
        private readonly Dictionary<nint, IHidDevice> handles = []; private nint next;
        public int Closed, Errors;
        public nint OpenPath(byte[] path) { Assert.Equal(0, path[^1]); var device = script.OpenPath(path[..^1]); handles[++next] = device; return next; }
        public void Close(nint handle) { var device = handles[handle]; handles.Remove(handle); Closed++; device.Dispose(); }
        public int Write(nint handle, byte[] request) => handles[handle].Write(request);
        public int SendFeatureReport(nint handle, byte[] request) => handles[handle].SendFeatureReport(request);
        public int GetFeatureReport(nint handle, byte[] buffer) { var r = handles[handle].GetFeatureReport(buffer[0], buffer.Length); r.CopyTo(buffer, 0); return r.Length; }
        public int ReadTimeout(nint handle, byte[] buffer, int timeoutMilliseconds) { var r = handles[handle].Read(buffer.Length, timeoutMilliseconds); r.CopyTo(buffer, 0); return r.Length; }
        public string Error(nint handle) { Errors++; return "arbitrary native failure text must never select protocol branches"; }
        public nint Enumerate(ushort vendorId, ushort productId) => throw new InvalidOperationException("Direct helpers must not enumerate.");
        public void FreeEnumeration(nint head) => throw new InvalidOperationException("No enumeration owned.");
        public int SetNonBlocking(nint handle, int nonBlocking) => throw new InvalidOperationException("No mode switch sourced.");
        public int? GetReportDescriptor(nint handle, byte[] buffer) => throw new InvalidOperationException("No descriptor query sourced.");
    }
}
