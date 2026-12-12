using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers;
using HaloBattery.Core.Providers.Generic;
using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Core.Transport;
using HaloBattery.Core.Scheduling;
using HaloBattery.Tests.Golden;
using NSubstitute;
using Xunit;
using static HaloBattery.Tests.AudioLinkTestWire;
using static HaloBattery.Tests.KeyboardTransactionsWire;

namespace HaloBattery.Tests;

public sealed class JblTests
{
    [Theory]
    [InlineData(0, 0)] [InlineData(100, 100)] [InlineData(101, null)]
    public void OnlyReportEightHasALevelAndMutePowerOrShortFramesNeverDo(byte raw, int? expected)
    { Assert.Equal(expected, JblProvider.ParseLevel([8, raw])); Assert.Null(JblProvider.ParseLevel([8])); Assert.Null(JblProvider.ParseLevel([9, 1])); Assert.Null(JblProvider.ParseLevel([0x2f, 100])); }
    [Fact]
    public void VendorCollectionWinsRegardlessInterfaceButSourceFallbackStillUsesFirstCollection()
    {
        var a = Jbl() with { UsagePage = 1, Usage = 6 }; var b = Jbl("b") with { InterfaceNumber = 9 }; Assert.Equal(b, JblProvider.Pick([a, b])); Assert.Equal(a, JblProvider.Pick([a])); Assert.Null(JblProvider.Pick([]));
    }
    [Fact]
    public async Task ActualReaderKeepsNewestLevelAndIndependentPowerAndTakeDrainsNotifications()
    {
        var t = new JblQueueTransport { OpenError = new IOException("pure-helper fixture") }; using var reader = new JblReader(t, Jbl().Path); await reader.Completion.WaitAsync(TimeSpan.FromSeconds(2)); reader.Handle([0x2f, 1]); reader.Handle([8, 60]); reader.Handle([8, 59]); reader.Handle([9, 0]); var got = reader.Take(); Assert.Equal(59, got.Level); Assert.False(got.Power); Assert.Contains(got.Lines, l => l.Contains("mute report")); var empty = reader.Take(); Assert.Null(empty.Level); Assert.Null(empty.Power); Assert.Empty(empty.Lines);
        reader.Restore(got); reader.Handle([8, 61]); var recovered = reader.Take(); Assert.Equal(61, recovered.Level); Assert.False(recovered.Power); Assert.True(recovered.Lines.Count > got.Lines.Count);
    }
    [Fact]
    public async Task ScopedHeadlessPollJoinsActualPassiveWorkerBeforeReturningAndNeverReadsOnCallerThread()
    {
        var t = new JblQueueTransport(); t.Send([8, 88]); var readers = new List<JblReader>(); int caller = Environment.CurrentManagedThreadId; await using var p = new JblProvider(t, listenFirst: 1, readerFactory: path => { var r = new JblReader(t, path); readers.Add(r); return r; }); var r = Assert.Single(await p.PollAsync()); Assert.Equal(88, r.Level); Assert.True(r.Online); Assert.False(r.Charging); Assert.All(readers, worker => { Assert.True(worker.Completion.IsCompleted); Assert.False(worker.Alive); }); Assert.Equal(t.Opens, t.Closes); Assert.True(t.Opens > 0); Assert.Empty(p.SnapshotState().Readers); Assert.NotEmpty(t.ReadThreads); Assert.DoesNotContain(caller, t.ReadThreads);
    }
    [Fact]
    public async Task QuietRemovalRetainsLevelAndPowerMapsButRetiresReaderEveryScopedPoll()
    {
        var a = Jbl(); var t = new KeyboardTransactionsTransport([Enum(0x0ecb, a), Enum(0x0ecb, a), Enum(0x0ecb), Enum(0x0ecb, a)]); var made = new Queue<JblUnitReader>([new(95, false), new(), new()]); var all = made.ToArray(); await using var p = new JblProvider(t, readerFactory: _ => made.Dequeue()); var first = Assert.Single(await p.PollAsync()); Assert.True(first.Online); var grey = Assert.Single(await p.PollAsync()); Assert.Equal(95, grey.Level); Assert.False(grey.Online); Assert.Empty(await p.PollAsync()); Assert.Equal(95, Assert.Single(await p.PollAsync()).Level); Assert.Single(p.SnapshotState().Last); Assert.False(Assert.Single(p.SnapshotState().Power).Value); Assert.All(all, r => Assert.True(r.Completion.IsCompleted)); t.Complete();
    }
    [Fact]
    public async Task DeadReaderIsRetiredAndReplacedWithoutReadingInventedDataOrRepeatingFirstWait()
    {
        var a = Jbl(); var t = new KeyboardTransactionsTransport([Enum(0x0ecb, a)]); var dead = new JblUnitReader(alive: false); dead.Stop(); var next = new JblUnitReader(); var made = new Queue<IJblReader>([dead, next]); await using var p = new JblProvider(t, listenFirst: 1, readerFactory: _ => made.Dequeue()); Assert.Empty(await p.PollAsync()); Assert.Equal(1, dead.Waits); Assert.Equal(0, next.Waits); Assert.Equal(1, dead.Takes); Assert.Equal(0, next.Takes); Assert.True(dead.Completion.IsCompleted); Assert.True(next.Completion.IsCompleted); t.Complete();
    }
    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task CancelAfterTakeOrRetirementRestoresMapsAndUncommittedTakeAndClosesReaders(bool duringStop)
    {
        var a = Jbl(); var t = new KeyboardTransactionsTransport([Enum(0x0ecb, a)]); using var c = new CancellationTokenSource(); var r = new JblUnitReader(90, false); if (duringStop) r.AfterStop = c.Cancel; else r.AfterTake = c.Cancel; await using var p = new JblProvider(t, readerFactory: _ => r);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => p.PollAsync(c.Token)); Assert.Empty(p.SnapshotState().Last); Assert.Empty(p.SnapshotState().Power); Assert.Empty(p.SnapshotState().Readers); Assert.Equal(1, r.Restores); Assert.True(r.Completion.IsCompleted); Assert.True(r.Stops > 0); t.Complete();
    }
    [Fact]
    public async Task CancellationDuringActualReadJoinsWorkerAndDoesNotPublishLateLevel()
    {
        var t = new JblQueueTransport(); using var c = new CancellationTokenSource(); t.AfterDataRead = c.Cancel; t.Send([8, 90]); var readers = new List<JblReader>(); await using var p = new JblProvider(t, listenFirst: 1, readerFactory: path => { var r = new JblReader(t, path); readers.Add(r); return r; }); await Assert.ThrowsAnyAsync<OperationCanceledException>(() => p.PollAsync(c.Token)); Assert.Empty(p.SnapshotState().Last); Assert.Empty(p.SnapshotState().Readers); Assert.Equal(t.Opens, t.Closes); Assert.All(readers, r => Assert.True(r.Completion.IsCompleted));
    }
    [Fact]
    public async Task WatchKeepsActualReaderAcrossUpdatesThenCancellationRetiresAllWorkers()
    {
        var t = new JblQueueTransport(); var readers = new List<JblReader>(); await using var p = new JblProvider(t, readerFactory: path => { var r = new JblReader(t, path); readers.Add(r); return r; }); using var c = new CancellationTokenSource();
        var channel = System.Threading.Channels.Channel.CreateUnbounded<BackgroundDeviceUpdate>(); var watch = p.WatchAsync(update => channel.Writer.TryWrite(update), c.Token);
        try
        {
            var initial = await channel.Reader.ReadAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(2)); Assert.Empty(initial.Statuses); await t.Settle(); t.Send([0x2f, 1], [8, 60], [8, 59], [9, 0]); await t.Settle(); p.RequestBackgroundRefresh(); var fresh = await channel.Reader.ReadAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(2)); Assert.Equal(59, Assert.Single(fresh.Statuses).Level); Assert.True(Assert.Single(fresh.Statuses).Online); Assert.Contains("jbl:2088", fresh.FreshKeys); Assert.Equal(1, t.Opens); Assert.Equal(0, t.Closes); Assert.Equal(59, Assert.Single(await p.PollAsync()).Level);
            p.RequestBackgroundRefresh(); var grey = await channel.Reader.ReadAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(2)); Assert.False(Assert.Single(grey.Statuses).Online); Assert.Empty(grey.FreshKeys); Assert.Equal(1, t.Opens); c.Cancel(); await Assert.ThrowsAnyAsync<OperationCanceledException>(() => watch); Assert.Equal(1, t.Closes); Assert.All(readers, r => Assert.True(r.Completion.IsCompleted)); Assert.Empty(p.SnapshotState().Readers);
        }
        finally { c.Cancel(); try { await watch; } catch (OperationCanceledException) { } }
    }
    [Fact]
    public async Task FailedOpenDoesNotCreateAnUnboundedWatchRestartLoopBeforeNextHeartbeat()
    {
        var t = new JblQueueTransport { OpenError = new IOException("disconnected") }; await using var p = new JblProvider(t); using var c = new CancellationTokenSource(); var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously); var watch = p.WatchAsync(_ => ready.TrySetResult(), c.Token);
        try { await ready.Task.WaitAsync(TimeSpan.FromSeconds(2)); await Task.Delay(100); Assert.InRange(t.OpenAttempts, 1, 2); c.Cancel(); await Assert.ThrowsAnyAsync<OperationCanceledException>(() => watch); Assert.Empty(p.SnapshotState().Readers); Assert.Equal(0, t.Opens); Assert.Equal(0, t.Closes); } finally { c.Cancel(); try { await watch; } catch (OperationCanceledException) { } }
    }
    [Fact]
    public void SourceNameRemainsIndependentFromBothGenericJblRegistrations()
    {
        var t = Substitute.For<IHidTransport>(); var ps = ProviderRegistry.Create(new ProviderRegistryOptions { BluetoothEnabled = false }, t); Assert.Equal(2, ps.OfType<GenericHidProtocolProvider>().Count(p => p.Name == "jbl")); Assert.Equal("jbl", Assert.Single(ps.OfType<JblProvider>()).Name); Assert.Empty(t.ReceivedCalls()); foreach (var p in ps.OfType<IDisposable>()) p.Dispose();
    }
    [Fact]
    public async Task WatchPublicationCanDisposeProviderReentrantlyWithoutJoiningItselfOrLeavingWorker()
    {
        var a = Jbl(); var t = new KeyboardTransactionsTransport([Enum(0x0ecb, a)]); var r = new JblUnitReader(90); var p = new JblProvider(t, readerFactory: _ => r);
        try { var watch = p.WatchAsync(_ => p.Dispose(), CancellationToken.None); await Assert.ThrowsAnyAsync<OperationCanceledException>(() => watch.WaitAsync(TimeSpan.FromSeconds(2))); Assert.True(r.Completion.IsCompleted); Assert.Empty(p.SnapshotState().Readers); Assert.True(r.Disposals > 0); t.Complete(); }
        finally { await p.DisposeAsync(); }
    }
    [Fact]
    public async Task RemovalDuringWatchRetiresReaderButKeepsSourceLastMap()
    {
        var a = Jbl(); var t = new KeyboardTransactionsTransport([Enum(0x0ecb, a), Enum(0x0ecb)]); var r = new JblUnitReader(90); await using var p = new JblProvider(t, readerFactory: _ => r); using var c = new CancellationTokenSource(); var channel = System.Threading.Channels.Channel.CreateUnbounded<BackgroundDeviceUpdate>(); var watch = p.WatchAsync(update => channel.Writer.TryWrite(update), c.Token);
        try { Assert.Equal(90, Assert.Single((await channel.Reader.ReadAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(2))).Statuses).Level); p.RequestBackgroundRefresh(); Assert.Empty((await channel.Reader.ReadAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(2))).Statuses); Assert.True(r.Completion.IsCompleted); Assert.Empty(p.SnapshotState().Readers); Assert.Single(p.SnapshotState().Last); c.Cancel(); await Assert.ThrowsAnyAsync<OperationCanceledException>(() => watch); t.Complete(); }
        finally { c.Cancel(); try { await watch; } catch (OperationCanceledException) { } }
    }
    [Fact]
    public async Task ActualPassiveReadDisappearanceClosesHandleAndRecordsError()
    {
        var t = new JblQueueTransport(); using var r = new JblReader(t, Jbl().Path); await t.Settle(); t.ReadError = new IOException("receiver disappeared"); t.Send([0x2f, 1]); await r.Completion.WaitAsync(TimeSpan.FromSeconds(2)); Assert.False(r.Alive); Assert.Equal(1, t.Opens); Assert.Equal(1, t.Closes); Assert.Contains(r.Take().Lines, line => line.Contains("receiver disappeared"));
    }
    [Fact]
    public async Task DirectReaderChangedCallbackCanDisposeItsOwnWorkerWithoutSelfJoin()
    {
        var t = new JblQueueTransport(); JblReader? r = null; r = new JblReader(t, Jbl().Path, () => r!.Dispose()); using (r) { await t.Settle(); t.Send([8, 88]); await r.Completion.WaitAsync(TimeSpan.FromSeconds(2)); Assert.Equal(1, t.Opens); Assert.Equal(1, t.Closes); Assert.False(r.Alive); }
    }
    [Fact]
    public async Task CoordinatorKeepsPassiveJblAndTwoSameNamedOwnersStatusesAndErrorsIndependent()
    {
        var first = Substitute.For<IDeviceProvider>(); var second = Substitute.For<IDeviceProvider>(); first.Name.Returns("jbl"); second.Name.Returns("jbl"); first.PollAsync(Arg.Any<CancellationToken>()).Returns(Task.FromException<IReadOnlyList<DeviceStatus>>(new IOException("hidv3 fixture failure"))); second.PollAsync(Arg.Any<CancellationToken>()).Returns(Task.FromException<IReadOnlyList<DeviceStatus>>(new IOException("quantum350 fixture failure")));
        var a = Jbl(); var t = new KeyboardTransactionsTransport([Enum(0x0ecb, a)]); var r = new JblUnitReader(90); await using var passive = new JblProvider(t, readerFactory: _ => r); using var scheduler = new PollingCoordinator([new(passive), new(first), new(second)]); var snapshot = await scheduler.PollOnceAsync().WaitAsync(TimeSpan.FromSeconds(3));
        var status = Assert.Single(snapshot.Statuses); Assert.Equal("jbl:2088", status.Key); Assert.Equal(90, status.Level); Assert.True(status.Online); Assert.Equal(2, snapshot.Errors.Count); Assert.Contains("hidv3 fixture failure", snapshot.Errors["jbl:1"]); Assert.Contains("quantum350 fixture failure", snapshot.Errors["jbl:2"]); _ = first.Received(1).PollAsync(Arg.Any<CancellationToken>()); _ = second.Received(1).PollAsync(Arg.Any<CancellationToken>()); scheduler.Dispose(); await passive.CloseAsync(); Assert.True(r.Completion.IsCompleted); Assert.Empty(passive.SnapshotState().Readers); t.Complete();
    }
}
