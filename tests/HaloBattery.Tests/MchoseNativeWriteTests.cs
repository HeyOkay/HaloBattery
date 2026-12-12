using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Core.Transport;
using HaloBattery.Tests.Golden;
using NSubstitute;
using static HaloBattery.Tests.MchoseTestWire;

namespace HaloBattery.Tests;

public sealed class MchoseNativeWriteTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task K99IgnoresNativeNegativeWriteAsPythonWrapperDoesAndStillReadsTheReply(bool cached)
    {
        var info = Info(0x3837, 0x3033, 1, 0); var script = new MockHidTransport([Open(info), Mode(), Send(GlwRequest()) with { Result = -1 }, Read(65, 250, GlwReply(88)), Close()]);
        var raw = new RawApi(script); IHidTransport transport = new HidApiNative(raw);
        if (cached) transport = new HidEnumerationCache(transport, Substitute.For<IHidPresenceSource>());
        using var provider = new MchoseK99Provider(transport, activity: new MchoseFakeActivity(), nativeWriteErrorsAsNegative: cached ? true : null);
        Assert.Equal(88, (await provider.ReadAsync(info.Path))?.Level); Assert.Equal(1, raw.Closed); Assert.Equal(1, raw.Errors); script.AssertComplete();
    }

    [Fact]
    public async Task K99RawInjectedWriteExceptionRetriesWithoutReadingAsInThePythonExceptionBranch()
    {
        var info = Info(0x3837, 0x3033, 1, 0); var steps = new List<HidReplayStep> { Open(info), Mode() };
        steps.AddRange(Enumerable.Range(0, 3).Select(_ => Send(GlwRequest()) with { Failure = new IOException("raw injected write failed") })); steps.Add(Close());
        var script = new MockHidTransport(steps); using var provider = new MchoseK99Provider(script, activity: new MchoseFakeActivity());
        Assert.Null(await provider.ReadAsync(info.Path)); script.AssertComplete();
    }

    [Fact]
    public async Task K99CancellationDuringNativeRefusalClosesWithoutConsumingAStaleRead()
    {
        var info = Info(0x3837, 0x3033, 1, 0); var script = new MockHidTransport([Open(info), Mode(), Send(GlwRequest()) with { Result = -1 }, Close()]);
        using var cancel = new CancellationTokenSource(); var raw = new RawApi(script) { AfterWrite = cancel.Cancel };
        using var provider = new MchoseK99Provider(new HidApiNative(raw), activity: new MchoseFakeActivity());
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => provider.ReadAsync(info.Path, cancel.Token));
        Assert.Equal(1, raw.Closed); script.AssertComplete();
    }

    private sealed class RawApi(MockHidTransport script) : IHidApi
    {
        private IHidDevice? device;
        public int Closed, Errors;
        public Action? AfterWrite { get; set; }
        public nint Enumerate(ushort vid, ushort pid) => throw new InvalidOperationException("Direct query must not enumerate.");
        public void FreeEnumeration(nint head) => throw new InvalidOperationException("No enumeration owned.");
        public nint OpenPath(byte[] path) { Assert.Equal(0, path[^1]); device = script.OpenPath(path[..^1]); return 1; }
        public void Close(nint handle) { Closed++; device!.Dispose(); }
        public int Write(nint handle, byte[] report) { int result = device!.Write(report); AfterWrite?.Invoke(); return result; }
        public int ReadTimeout(nint handle, byte[] buffer, int timeout) { var response = device!.Read(buffer.Length, timeout); response.CopyTo(buffer, 0); return response.Length; }
        public int SetNonBlocking(nint handle, int value) { device!.SetNonBlocking(value != 0); return 0; }
        public string Error(nint handle) { Errors++; return "arbitrary native failure text must not decide protocol behavior"; }
        public int SendFeatureReport(nint handle, byte[] report) => throw new InvalidOperationException("No feature write sourced.");
        public int GetFeatureReport(nint handle, byte[] buffer) => throw new InvalidOperationException("No feature read sourced.");
        public int? GetReportDescriptor(nint handle, byte[] buffer) => throw new InvalidOperationException("No descriptor query sourced.");
    }
}
