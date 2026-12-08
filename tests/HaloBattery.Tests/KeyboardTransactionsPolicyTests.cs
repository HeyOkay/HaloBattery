using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers.Generic;
using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Core.Transport;
using HaloBattery.Tests.Golden;
using NSubstitute;
using Xunit;
using static HaloBattery.Tests.KeyboardTransactionsWire;

namespace HaloBattery.Tests;

public sealed class KeyboardTransactionsPolicyTests
{
    [Theory]
    [InlineData(0, 1)] [InlineData(1, 1)] [InlineData(2, 4)] [InlineData(3, 1)] [InlineData(4, 1)]
    public async Task AuthoritativeAbsenceOfAllTargetVidsDoesNotTouchHidApiOrReadOnlyMetadata(int family, int absent)
    {
        var raw = Substitute.For<IHidTransport>(); var caps = Substitute.For<IGenericHidReportCaps>(); var presence = Substitute.For<IHidPresenceSource>();
        presence.InterfacePaths().Returns(new HashSet<string> { @"\\?\hid#vid_dead&pid_beef#fixture" }); var cache = new HidEnumerationCache(raw, presence);
        IDeviceProvider p = family switch { 0 => new KeychronProvider(cache), 1 => new CherryProvider(cache, caps: caps), 2 => new LofreeProvider(cache, caps: caps), 3 => new MonsgeekProvider(cache), _ => new RoyuanProvider(cache) };
        Assert.Empty(await p.PollAsync()); Assert.Empty(raw.ReceivedCalls()); Assert.Empty(caps.ReceivedCalls()); Assert.Equal(absent, cache.AbsentSkips); Assert.Equal(0, cache.NativeEnumerations);
    }
    [Theory]
    [InlineData(0)] [InlineData(1)] [InlineData(2)] [InlineData(3)] [InlineData(4)]
    public async Task CancellationImmediatelyAfterAcquiringHandleClosesItBeforeAnyCommand(int family)
    {
        var a = Info(0x3434, 0xd028, page: 0xffc1, usage: 1); var t = new KeyboardTransactionsTransport([Open(a), Close()]); using var c = new CancellationTokenSource(); t.AfterOpen = c.Cancel;
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Query(family, t, a, c.Token)); t.Complete();
    }
    [Theory]
    [InlineData(0)] [InlineData(1)] [InlineData(2)] [InlineData(3)] [InlineData(4)]
    public async Task PreCancelledQueriesNeverOpenOrQueryMetadata(int family)
    {
        var a = Info(0x3434, 0xd028); var t = new KeyboardTransactionsTransport([]); using var c = new CancellationTokenSource(); c.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Query(family, t, a, c.Token)); Assert.Empty(t.Caps.Calls); t.Complete();
    }
    private static async Task Query(int family, KeyboardTransactionsTransport t, HidDeviceInfo a, CancellationToken token)
    {
        switch (family)
        {
            case 0: await new KeychronProvider(t, t.Clock).QueryAsync(a, token); break;
            case 1: await new CherryProvider(t, t.Clock, t.Caps).QueryAsync(a.Path, a.ProductId, token); break;
            case 2: await new LofreeProvider(t, t.Clock, t.Caps).QueryAsync(a.Path, token); break;
            case 3: await new MonsgeekProvider(t, t.Clock).QueryAsync(a.Path, 0x5026, token); break;
            default: await new RoyuanProvider(t, t.Clock).QueryAsync(a.Path, token); break;
        }
    }
    [Fact]
    public void MetadataCancellationCannotEraseAnotherOwnersCapsOrExistingEntries()
    {
        var a = Info(0x3554, 0xfa0a); var b = a with { Path = "b"u8.ToArray() }; var t = new KeyboardTransactionsTransport([]); t.Caps.Set(a, output: 17); t.Caps.Set(b, output: 17);
        var first = new LofreeProvider(t, t.Clock, t.Caps); var second = new LofreeProvider(t, t.Clock, t.Caps); Assert.Equal(17, first.FlowOutputLength(a.Path)); Assert.Equal(17, second.FlowOutputLength(b.Path));
        using var c = new CancellationTokenSource(); t.Caps.AfterGet = c.Cancel; Assert.ThrowsAny<OperationCanceledException>(() => second.FlowOutputLength(a.Path, c.Token));
        Assert.Single(first.SnapshotState().Caps); Assert.Single(second.SnapshotState().Caps); Assert.Equal(17, first.SnapshotState().Caps[Convert.ToHexString(a.Path)]); Assert.Equal(17, second.SnapshotState().Caps[Convert.ToHexString(b.Path)]); t.Complete();
    }
}
