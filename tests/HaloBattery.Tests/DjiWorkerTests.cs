using System.Threading.Channels;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Core.Transport;
using NSubstitute;
using Xunit;
using static HaloBattery.Tests.ControllerStreamWire;

namespace HaloBattery.Tests;

public sealed class DjiWorkerTests
{
    private static IHidPresenceSource Present(){var p=Substitute.For<IHidPresenceSource>();p.InterfacePaths().Returns(new HashSet<string>{@"\\?\hid#vid_2ca3&pid_4011&mi_03#fixture"});return p;}
    [Fact]
    public async Task ActualWorkerReassemblesSplitIdentityStatusAndStopsWithSessionReleased()
    {
        var f=new DjiQueueFactory();var status=DjiStatus();f.Send(DjiIdentity()[..40],[..DjiIdentity()[40..],..status[..20]],status[20..]);var cache=new DjiReceiverCache(new KeyboardTransactionsClock());using var receiver=new DjiReceiver(f,cache);int caller=Environment.CurrentManagedThreadId;receiver.Start();await receiver.WaitSettledAsync(TimeSpan.FromSeconds(3));receiver.Stop();await receiver.Completion.WaitAsync(TimeSpan.FromSeconds(3));Assert.Equal(2,cache.SnapshotState().State.Count);Assert.Equal(1,cache.SnapshotState().Counts["identity"]);Assert.Equal(1,cache.SnapshotState().Counts["status"]);Assert.Equal("B3MTP6J014889X",cache.SnapshotState().Info["tx1"]["serial"]);Assert.Equal(1,f.Opens);Assert.Equal(f.Opens,f.Closes);Assert.DoesNotContain(caller,f.ReadThreads);Assert.False(cache.SnapshotState().Opened);
    }
    [Fact]
    public async Task FailedOpenSettlesFirstWaitAndStopInterruptsFiveSecondRetryWithoutBusyLoop()
    {
        var f=new DjiQueueFactory{OpenFailure=new IOException("interface6 unavailable")};var cache=new DjiReceiverCache();using var receiver=new DjiReceiver(f,cache);receiver.Start();await receiver.WaitSettledAsync(TimeSpan.FromSeconds(2));Assert.True(cache.IsSettled);Assert.Contains("interface6 unavailable",cache.SnapshotState().Error);Assert.False(cache.SnapshotState().Opened);Assert.Equal(1,f.OpenAttempts);receiver.Stop();await receiver.Completion.WaitAsync(TimeSpan.FromSeconds(1));Assert.Equal(1,f.OpenAttempts);Assert.Equal(0,f.Closes);
    }
    [Fact]
    public async Task ReadUnplugKeepsLastSnapshotButClosesSessionBeforeSettlingErrorAndRetry()
    {
        var f=new DjiQueueFactory();f.Send(DjiStatus());f.Fail(new IOException("USB unplug"));var cache=new DjiReceiverCache(new KeyboardTransactionsClock());using var receiver=new DjiReceiver(f,cache);receiver.Start();await receiver.WaitSettledAsync(TimeSpan.FromSeconds(3));Assert.True(await Task.Run(()=>SpinWait.SpinUntil(()=>Volatile.Read(ref f.Closes)==1,TimeSpan.FromSeconds(3))));receiver.Stop();await receiver.Completion.WaitAsync(TimeSpan.FromSeconds(3));Assert.Equal(2,cache.SnapshotState().State.Count);Assert.False(cache.SnapshotState().Opened);Assert.Equal(1,f.Closes);Assert.Equal(1,f.OpenAttempts);
    }
    [Fact]
    public async Task ScopedProviderPollJoinsReadOnlyWorkerAndClosesBeforeReturningSnapshot()
    {
        var f=new DjiQueueFactory();f.Send([..DjiIdentity(),..DjiStatus()]);var hid=Substitute.For<IHidTransport>();await using var p=new DjiProvider(hid,new KeyboardTransactionsClock(),f,Present());var r=await p.PollAsync();Assert.Equal(2,r.Count);Assert.Equal(1,f.Opens);Assert.Equal(f.Opens,f.Closes);Assert.Empty(hid.ReceivedCalls());Assert.False(p.SnapshotState().Opened);
    }
    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task CancelAfterUsbReadOrCloseRejectsLatePublishAndRestoresCache(bool close)
    {
        var f=new DjiQueueFactory();f.Send([..DjiIdentity(),..DjiStatus()]);using var c=new CancellationTokenSource();if(close)f.AfterClose=c.Cancel;else f.AfterDataRead=c.Cancel;var cache=new DjiReceiverCache(new KeyboardTransactionsClock());await using var p=new DjiProvider(Substitute.For<IHidTransport>(),new KeyboardTransactionsClock(),f,Present(),cache:cache);await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>p.PollAsync(c.Token));Assert.Equal(f.Opens,f.Closes);Assert.Empty(cache.SnapshotState().State);Assert.Empty(cache.SnapshotState().Info);Assert.Empty(cache.SnapshotState().Counts);
    }
    [Fact]
    public async Task CancellationWhileWaitingForFirstPushStopsAndJoinsQuietWorker()
    {
        var f=new DjiQueueFactory();using var c=new CancellationTokenSource();await using var p=new DjiProvider(Substitute.For<IHidTransport>(),sessions:f,presence:Present());var poll=p.PollAsync(c.Token);await f.Settle();c.Cancel();await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>poll);Assert.True(f.Reads>0);Assert.Equal(f.Opens,f.Closes);Assert.Empty(p.SnapshotState().State);
    }
    [Fact]
    public async Task WatchKeepsOneReaderUntilLeaseCancellationThenJoinsAndClosesIt()
    {
        var f=new DjiQueueFactory();f.Send(DjiStatus());await using var p=new DjiProvider(Substitute.For<IHidTransport>(),new KeyboardTransactionsClock(),f,Present(),watchInterval:TimeSpan.FromHours(1));using var c=new CancellationTokenSource();var updates=Channel.CreateUnbounded<BackgroundDeviceUpdate>();var watch=p.WatchAsync(u=>updates.Writer.TryWrite(u),c.Token);
        try{var first=await updates.Reader.ReadAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(3));Assert.Equal(2,first.Statuses.Count);Assert.Equal(1,f.Opens);Assert.Equal(0,f.Closes);f.Send(DjiTx2Off(),DjiTx2Off(),DjiTx2Off());await f.Settle();p.RequestBackgroundRefresh();BackgroundDeviceUpdate next;do{next=await updates.Reader.ReadAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(3));}while(next.Statuses.Count!=1);Assert.Equal(1,f.Opens);c.Cancel();await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>watch);Assert.Equal(1,f.Closes);}
        finally{c.Cancel();try{await watch;}catch(OperationCanceledException){}}
    }
    [Fact]
    public async Task CancelledSnapshotAfterPollGateAdmissionCannotRetireAnotherWatchLease()
    {
        var clock=new KeyboardTransactionsClock();var cache=new DjiReceiverCache(clock);var f=new DjiQueueFactory();f.Send(DjiStatus());await using var p=new DjiProvider(Substitute.For<IHidTransport>(),clock,f,Present(),cache:cache,watchInterval:TimeSpan.FromHours(1));using var watchCancel=new CancellationTokenSource();using var snapshotCancel=new CancellationTokenSource();var updates=Channel.CreateUnbounded<BackgroundDeviceUpdate>();var watch=p.WatchAsync(u=>updates.Writer.TryWrite(u),watchCancel.Token);using var entered=new ManualResetEventSlim();using var release=new ManualResetEventSlim();Task? holder=null;Thread? caller=null;Task<IReadOnlyList<DeviceStatus>>? snapshot=null;
        try
        {
            await updates.Reader.ReadAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(3));await f.Settle();int blockOnce=1;clock.OnTimeRead=()=>{if(Interlocked.Exchange(ref blockOnce,0)==1){entered.Set();Assert.True(release.Wait(TimeSpan.FromSeconds(5)));}};holder=Task.Run(()=>cache.Absorb(DjiIdentity()));Assert.True(await Task.Run(()=>entered.Wait(TimeSpan.FromSeconds(3))));
            // Cache.Absorb owns its public cache lock while observing the injected
            // clock. The snapshot caller has already acquired the free poll gate
            // when it blocks on that cache snapshot; no private-field seam is used.
            caller=new Thread(()=>snapshot=p.PollAsync(snapshotCancel.Token)){IsBackground=true};caller.Start();Assert.True(SpinWait.SpinUntil(()=>caller.ThreadState.HasFlag(ThreadState.WaitSleepJoin),TimeSpan.FromSeconds(3)));snapshotCancel.Cancel();release.Set();Assert.True(caller.Join(TimeSpan.FromSeconds(3)));await holder;Assert.NotNull(snapshot);await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>snapshot!);Assert.Equal(1,f.Opens);Assert.Equal(0,f.Closes);Assert.True(p.Started);p.RequestBackgroundRefresh();Assert.Equal(2,(await updates.Reader.ReadAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(3))).Statuses.Count);
        }
        finally
        {
            release.Set();if(caller is not null)Assert.True(caller.Join(TimeSpan.FromSeconds(3)));if(holder is not null)await holder;clock.OnTimeRead=null;watchCancel.Cancel();try{await watch;}catch(OperationCanceledException){}
        }
        Assert.Equal(1,f.Closes);
    }    [Fact]
    public async Task IdleWatchCancellationAtReadCompletionCannotAbsorbLateGaugeIntoCommittedCache()
    {
        var clock=new KeyboardTransactionsClock();var cache=new DjiReceiverCache(clock);var f=new DjiQueueFactory();f.Send(DjiStatus());await using var p=new DjiProvider(Substitute.For<IHidTransport>(),clock,f,Present(),cache:cache,watchInterval:TimeSpan.FromHours(1));using var c=new CancellationTokenSource();var updates=Channel.CreateUnbounded<BackgroundDeviceUpdate>();var watch=p.WatchAsync(u=>updates.Writer.TryWrite(u),c.Token);
        try{await updates.Reader.ReadAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(3));await f.Settle();Assert.Equal(1,cache.SnapshotState().Counts["status"]);f.AfterDataRead=c.Cancel;f.Send(DjiTests.WithGauge(7,true));await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>watch);Assert.Equal(1,f.Closes);Assert.Equal(1,cache.SnapshotState().Counts["status"]);Assert.Equal(1,cache.SnapshotState().State["tx1"].Gauge);Assert.False(cache.SnapshotState().State["tx1"].Charging);Assert.False(cache.SnapshotState().Opened);}
        finally{c.Cancel();try{await watch;}catch(OperationCanceledException){}}
    }}
