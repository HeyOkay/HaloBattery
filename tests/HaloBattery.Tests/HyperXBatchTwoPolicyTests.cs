using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Core.Transport;
using NSubstitute;
using Xunit;
using static HaloBattery.Tests.HyperXTestWire;

namespace HaloBattery.Tests;

public sealed class HyperXBatchTwoPolicyTests
{
    [Theory]
    [InlineData(0, 2)] [InlineData(1, 1)] [InlineData(2, 1)] [InlineData(3, 2)]
    public async Task AuthoritativeAbsenceOfEveryTargetVidSkipsNativeAndSessionOpens(int kind, int expectedSkips)
    {
        var native = Substitute.For<IHidTransport>(); var sessions = Substitute.For<IHyperXSessionFactory>(); var presence = Substitute.For<IHidPresenceSource>();
        presence.InterfacePaths().Returns(new HashSet<string> { @"\\?\hid#vid_dead&pid_beef#fixture" }); var cache = new HidEnumerationCache(native, presence);
        IDeviceProvider p = kind switch { 0 => new HyperXProvider(cache, sessions: sessions), 1 => new HyperXCloud3Provider(cache, sessions: sessions), 2 => new HyperXCloud3SProvider(cache, sessions: sessions), _ => new HyperXCloudCoreProvider(cache, sessions: sessions) };
        Assert.Empty(await p.PollAsync()); Assert.Empty(native.ReceivedCalls()); Assert.Empty(sessions.ReceivedCalls()); Assert.Equal(0, cache.NativeEnumerations); Assert.Equal(expectedSkips, cache.AbsentSkips);
    }
    [Fact]
    public async Task CoreStandardCollectionsAndCloud3UnknownPidNeverOpen()
    {
        var f = new HyperXTestFixture([Enum(0x03f0, Info(0x173f, page: 0xc)), Enum(0x0951, Info(0x1740, vid: 0x0951, page: 0xb)), Enum(0x03f0, Info(0xffff))]);
        Assert.Empty(await new HyperXCloudCoreProvider(f, f.Clock, f, () => f.Clock.MonotonicSeconds).PollAsync()); Assert.Empty(await new HyperXCloud3Provider(f, f.Clock, f).PollAsync()); f.Complete();
    }
    [Fact]
    public void PlainInjectedTransportIsBridgedAndCannotAcquireAnUnrelatedRealControlBackend()
    {
        var a = Info(0x1718); var transport = Substitute.For<IHidTransport>(); var device = Substitute.For<IHidDevice>(); transport.OpenPath(a.Path).Returns(device);
        using var session = NativeHyperXSessionFactory.FromTransport(transport).Open(a.Path);
        Assert.False(session.CanGetInputReport); Assert.Throws<IOException>(() => session.GetInputReport(6, 62)); Assert.Empty(device.ReceivedCalls());
    }
}
