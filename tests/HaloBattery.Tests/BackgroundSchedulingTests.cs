using System.Threading.Channels;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers;
using HaloBattery.Core.Scheduling;
using HaloBattery.Core.Transport;

namespace HaloBattery.Tests;

public sealed class BackgroundSchedulingTests
{
    private static HashSet<string> Keys(params string[] values) => new(values, StringComparer.Ordinal);
    private sealed class Time : TimeProvider
    {
        public long Seconds = 100;
        public override long TimestampFrequency => 1;
        public override long GetTimestamp() => Seconds;
    }
    private sealed class Provider : IBackgroundDeviceProvider
    {
        public string Name => "fixture-background";
        public IReadOnlyList<string> Diagnostics => [];
        public int Watches, Polls, Refreshes, Forgets;
        public TimeSpan StallTimeout = TimeSpan.FromMinutes(3);
        public TimeSpan BackgroundStallTimeout => StallTimeout;
        public Func<Action<BackgroundDeviceUpdate>, CancellationToken, Task>? Body;
        public Action<BackgroundDeviceUpdate>? Emit;
        public Task<IReadOnlyList<DeviceStatus>> PollAsync(CancellationToken token = default)
        {
            Interlocked.Increment(ref Polls); return Task.FromResult<IReadOnlyList<DeviceStatus>>([new("one", "Fallback", 50)]);
        }
        public Task WatchAsync(Action<BackgroundDeviceUpdate> publish, CancellationToken token)
        {
            Interlocked.Increment(ref Watches); Emit = publish;
            return Body is not null ? Body(publish, token) : Watch(publish, token);
        }
        private static async Task Watch(Action<BackgroundDeviceUpdate> publish, CancellationToken token)
        {
            publish(new([new("one", "Initial", 75)], Keys("one")));
            await Task.Delay(Timeout.Infinite, token);
        }
        public void RequestBackgroundRefresh() => Interlocked.Increment(ref Refreshes);
        public void ForgetReadings() => Interlocked.Increment(ref Forgets);
        public bool Forgetting;
        public bool ForgetsReadings => Forgetting;
    }
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task SleepDropsAFinishedFallbacksRowsOnlyForAReaderThatForgets(bool forgetting)
    {
        // Review on #747: Suspend told the provider to forget, but its rows already published
        // here stayed in the snapshot after resume until the next publication. A background
        // reader that keeps its readings across sleep (the default) keeps its rows.
        var provider = new Provider { Body = (_, _) => throw new IOException("fixture"), Forgetting = forgetting }; var time = new Time();
        using var scheduler = new PollingCoordinator([new(provider)], time);
        for (int watches = 1; watches <= 3; watches++)
        { time.Seconds += 61; await UntilAsync(async () => { await scheduler.PollOnceAsync(); return provider.Watches == watches; }); }
        time.Seconds += 61; await UntilAsync(async () => { await scheduler.PollOnceAsync(); return provider.Polls == 1 && scheduler.Snapshot.Statuses.Count == 1; });
        long before = scheduler.Snapshot.Revision;
        scheduler.Suspend(); scheduler.Resume();                    // no poll after resume yet
        var resumed = scheduler.Snapshot;
        if (forgetting) { Assert.Empty(resumed.Statuses); Assert.Equal(before + 1, resumed.Revision); Assert.NotNull(scheduler.SnapshotIfNewerThan(before)); }
        else { Assert.Equal("one", Assert.Single(resumed.Statuses).Key); Assert.Equal(before, resumed.Revision); }
        // The first watch after resume fails: an opted-in reader's old row does not come back as stale.
        await UntilAsync(async () => { await scheduler.PollOnceAsync(); return provider.Watches == 4 && scheduler.Snapshot.Errors.Count == 1; });
        Assert.Equal(forgetting ? 0 : 1, scheduler.Snapshot.Statuses.Count);
    }
    [Fact]
    public async Task TurningATypeOffOrSleepingTellsAFinishedBackgroundProviderToForget()
    {
        // Review on #747: after a finished one-shot fallback there is no token left to cancel.
        var provider = new Provider { Body = (_, _) => throw new IOException("fixture") }; var time = new Time();
        using var scheduler = new PollingCoordinator([new(provider)], time);
        for (int watches = 1; watches <= 3; watches++)
        { time.Seconds += 61; await UntilAsync(async () => { await scheduler.PollOnceAsync(); return provider.Watches == watches; }); }
        time.Seconds += 61; await UntilAsync(async () => { await scheduler.PollOnceAsync(); return provider.Polls == 1 && scheduler.Snapshot.Statuses.Count == 1; });
        Assert.Equal(0, provider.Forgets);
        scheduler.SetProviderEnabled(provider.Name, false); Assert.Equal(1, provider.Forgets);
        scheduler.SetProviderEnabled(provider.Name, false); Assert.Equal(1, provider.Forgets);   // already off
        scheduler.SetProviderEnabled(provider.Name, true); Assert.Equal(1, provider.Forgets);
        scheduler.Suspend(); Assert.Equal(2, provider.Forgets);
    }
    [Fact]
    public async Task WatchStartsLazilyOnWorkerAndPollOnceWaitsOnlyForFirstPublication()
    {
        int callingThread = Environment.CurrentManagedThreadId, watchedThread = 0;
        var provider = new Provider { Body = async (publish, token) =>
        {
            watchedThread = Environment.CurrentManagedThreadId;
            publish(new([new("one", "Initial", 75)], Keys("one")));
            await Task.Delay(Timeout.Infinite, token);
        } };
        using var scheduler = new PollingCoordinator([new(provider)]);
        Assert.Equal(0, provider.Watches);
        var snapshot = await scheduler.PollOnceAsync().WaitAsync(TimeSpan.FromSeconds(2));
        Assert.Single(snapshot.Statuses); Assert.Equal("one", Assert.Single(snapshot.FreshKeys));
        Assert.NotEqual(callingThread, watchedThread); Assert.Equal(1, provider.Watches); Assert.Equal(0, provider.Polls);
        await scheduler.PollOnceAsync(force: true); scheduler.RequestRefresh();
        Assert.Equal(1, provider.Watches); Assert.Equal(0, provider.Polls); Assert.Equal(2, provider.Refreshes);
    }
    [Fact]
    public async Task ChangedSnapshotsAndPresentationExpiryReachPipelineWithoutAnotherPoll()
    {
        var provider = new Provider(); var time = new Time();
        using var scheduler = new PollingCoordinator([new(provider)], time);
        await scheduler.PollOnceAsync(); long first = scheduler.Snapshot.Revision;
        provider.Emit!(new([new("one", "Changed", 20)], Keys("one")));
        Assert.Equal(20, Assert.Single(scheduler.Snapshot.Statuses).Level); Assert.Equal(first + 1, scheduler.Snapshot.Revision);
        provider.Emit(new([new("one", "Grace", 20, ChargingKnown: false)], Keys()));
        Assert.True(Assert.Single(scheduler.Snapshot.Statuses).Online); Assert.Empty(scheduler.Snapshot.FreshKeys);
        provider.Emit(new([new("one", "Expired", 20, Online: false, PollingStale: true)], Keys(), IsSnapshot: false));
        Assert.False(Assert.Single(scheduler.Snapshot.Statuses).Online); Assert.Empty(scheduler.Snapshot.FreshKeys);
        Assert.Equal(100, time.Seconds); Assert.Equal(1, provider.Watches); Assert.Equal(0, provider.Polls);
    }
    [Fact]
    public async Task BackgroundValidationCopiesParametersAndRefusesInventedFreshKeys()
    {
        var provider = new Provider(); using var scheduler = new PollingCoordinator([new(provider)]);
        await scheduler.PollOnceAsync();
        var parameters = new Dictionary<string, object?> { ["number"] = 1 };
        provider.Emit!(new([new("one", "Invalid", 101, Approx: "101%", UiMessage: "wrong", UiParams: parameters)], Keys("one")));
        parameters["number"] = 2;
        var invalid = Assert.Single(scheduler.Snapshot.Statuses); Assert.Null(invalid.Level); Assert.Equal("", invalid.Approx); Assert.Equal("", invalid.UiMessage); Assert.Empty(invalid.UiParams); Assert.Empty(scheduler.Snapshot.FreshKeys);
        provider.Emit(new([new("one", "Kept", 50, UiParams: parameters)], Keys("one"))); parameters["number"] = 3;
        Assert.Equal(2, Assert.Single(scheduler.Snapshot.Statuses).UiParams["number"]);
        provider.Emit(new([new("one", "Wrong freshness", 50)], Keys("foreign")));
        Assert.Single(scheduler.Snapshot.Errors); Assert.True(Assert.Single(scheduler.Snapshot.Statuses).PollingStale);
        provider.Emit(new([new("one", "Presentation only", 50, Online: false)], Keys(), IsSnapshot: false));
        Assert.Single(scheduler.Snapshot.Errors); Assert.Empty(scheduler.Snapshot.FreshKeys);
        provider.Emit(new([new("one", "Wrong freshness", 50)], Keys("foreign")));
        provider.Emit(new([new("one", "Wrong freshness", 50)], Keys("foreign")));
        provider.Emit(new([new("one", "Cached grace cannot recover", 50)], Keys()));
        Assert.Single(scheduler.Snapshot.Errors); Assert.Empty(scheduler.Snapshot.FreshKeys);
        provider.Emit(new([new("one", "Observed recovery", 20)], Keys("one")));
        Assert.Empty(scheduler.Snapshot.Errors); Assert.Equal(20, Assert.Single(scheduler.Snapshot.Statuses).Level);
    }
    [Fact]
    public async Task SuspendResumeCancelsSessionAndDiscardsOldCallbacks()
    {
        var stopped = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var provider = new Provider { Body = async (publish, token) =>
        {
            publish(new([new("one", "Session", 75)], Keys("one")));
            try { await Task.Delay(Timeout.Infinite, token); } finally { stopped.TrySetResult(); }
        } };
        using var scheduler = new PollingCoordinator([new(provider)]);
        await scheduler.PollOnceAsync(); var retired = provider.Emit!; long revision = scheduler.Snapshot.Revision;
        scheduler.Suspend(); await stopped.Task.WaitAsync(TimeSpan.FromSeconds(2));
        retired(new([new("old", "Late", 99)], Keys("old")));
        Assert.Equal(revision, scheduler.Snapshot.Revision); Assert.DoesNotContain(scheduler.Snapshot.Statuses, status => status.Key == "old");
        scheduler.Resume();
        await UntilAsync(async () => { await scheduler.PollOnceAsync(); return provider.Watches == 2; });
        retired(new([new("old", "Still late", 100)], Keys("old")));
        Assert.DoesNotContain(scheduler.Snapshot.Statuses, status => status.Key == "old"); Assert.Equal(0, provider.Polls);
    }
    [Fact]
    public async Task InitialWatchTimeoutKeepsHungLeaseUntilItsActualReturn()
    {
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var provider = new Provider { Body = (_, _) => { entered.TrySetResult(); return release.Task; } };
        using var scheduler = new PollingCoordinator([new(provider, Timeout: TimeSpan.FromMilliseconds(30))]);
        var pending = scheduler.PollOnceAsync(); await entered.Task.WaitAsync(TimeSpan.FromSeconds(2));
        Assert.Single((await pending.WaitAsync(TimeSpan.FromSeconds(2))).Errors);
        var retired = provider.Emit!;
        scheduler.Suspend(); scheduler.Resume();
        for (int attempt = 0; attempt < 8; attempt++) await scheduler.PollOnceAsync(force: true);
        Assert.Equal(1, provider.Watches); Assert.Equal(0, provider.Polls);
        retired(new([new("old", "Late", 99)], Keys("old"))); Assert.Empty(scheduler.Snapshot.Statuses);
        provider.Body = async (publish, token) => { publish(new([new("one", "Resumed", 10)], Keys("one"))); await Task.Delay(Timeout.Infinite, token); };
        release.TrySetResult();
        await UntilAsync(async () => { await scheduler.PollOnceAsync(force: true); return provider.Watches == 2; });
        Assert.Equal(10, Assert.Single(scheduler.Snapshot.Statuses).Level);
    }
    [Fact]
    public async Task WatchFailuresUseBackoffThenBoundedOneShotFallback()
    {
        var provider = new Provider { Body = (_, _) => throw new IOException("fixture") }; var time = new Time();
        using var scheduler = new PollingCoordinator([new(provider)], time);
        await scheduler.PollOnceAsync(); await scheduler.PollOnceAsync(force: true); Assert.Equal(1, provider.Watches);
        time.Seconds += 5; await UntilAsync(async () => { await scheduler.PollOnceAsync(); return provider.Watches == 2; });
        time.Seconds += 10; await UntilAsync(async () => { await scheduler.PollOnceAsync(); return provider.Watches == 3; });
        time.Seconds += 59; await scheduler.PollOnceAsync(force: true); Assert.Equal(0, provider.Polls);
        time.Seconds++; await UntilAsync(async () => { await scheduler.PollOnceAsync(); return provider.Polls == 1; });
        Assert.Equal(50, Assert.Single(scheduler.Snapshot.Statuses).Level); Assert.Empty(scheduler.Snapshot.Errors);
    }
    [Fact]
    public async Task DisposalRejectsLateBackgroundPublicationWithoutWaitingForHungWatch()
    {
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var provider = new Provider { Body = (publish, _) => { publish(new([new("one", "Live", 75)], Keys("one"))); return release.Task; } };
        var scheduler = new PollingCoordinator([new(provider)]);
        await scheduler.PollOnceAsync(); long revision = scheduler.Snapshot.Revision;
        scheduler.Dispose(); provider.Emit!(new([new("late", "Late", 100)], Keys("late")));
        Assert.Equal(revision, scheduler.Snapshot.Revision); Assert.DoesNotContain(scheduler.Snapshot.Statuses, status => status.Key == "late");
        await Assert.ThrowsAsync<ObjectDisposedException>(() => scheduler.PollOnceAsync());
        release.TrySetResult();
    }
    [Fact]
    public async Task StalledWatchAfterFirstSnapshotGreysStateButRetainsHungLease()
    {
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var provider = new Provider { StallTimeout = TimeSpan.FromMilliseconds(30), Body = (publish, _) =>
        {
            publish(new([new("one", "Initially live", 75)], Keys("one"))); return release.Task;
        } };
        using var scheduler = new PollingCoordinator([new(provider)]);
        await scheduler.PollOnceAsync();
        await UntilAsync(() => Task.FromResult(scheduler.Snapshot.Errors.Count == 1));
        Assert.True(Assert.Single(scheduler.Snapshot.Statuses).PollingStale); Assert.Empty(scheduler.Snapshot.FreshKeys);
        for (int attempt = 0; attempt < 8; attempt++) await scheduler.PollOnceAsync(force: true);
        Assert.Equal(1, provider.Watches); Assert.Equal(0, provider.Polls);
        release.TrySetResult();
    }
    private sealed class AdvancingClock : IClock
    {
        public double UnixSeconds { get; set; } = 1000;
        public ValueTask DelayAsync(TimeSpan delay, CancellationToken token = default) { token.ThrowIfCancellationRequested(); UnixSeconds += delay.TotalSeconds; return ValueTask.CompletedTask; }
    }
    private sealed class NoConnections : IBluetoothConnectionSource
    {
        public Task<BluetoothConnection> ReadAsync(string address, bool le, CancellationToken token) => throw new InvalidOperationException("Blocked PnP read has not returned.");
    }
    [Fact]
    public async Task BluetoothWatchRestartReusesGuardWhileCancelledNativeWorkerIsStillBlocked()
    {
        using var release = new ManualResetEventSlim();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var returned = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        int nativeReads = 0;
        var native = new BluetoothNativeSource(_ =>
        {
            Interlocked.Increment(ref nativeReads); entered.TrySetResult();
            try { release.Wait(); return []; } finally { returned.TrySetResult(); }
        }, new NoConnections());
        var provider = new BluetoothPnpProvider(native, new AdvancingClock()); var time = new Time();
        using var scheduler = new PollingCoordinator([new(provider, Timeout: TimeSpan.FromMilliseconds(30))], time);
        try
        {
            var first = scheduler.PollOnceAsync(); await entered.Task.WaitAsync(TimeSpan.FromSeconds(2)); await first;
            Assert.Single(scheduler.Snapshot.Errors);
            // Cancelled native WaitAsync has returned and the first watcher can retire, while
            // cfgmgr32 still holds its shared source guard on the original worker.
            time.Seconds += 5;
            await UntilAsync(async () => { await scheduler.PollOnceAsync(); return scheduler.Snapshot.Revision >= 2; });
            Assert.Equal(1, Volatile.Read(ref nativeReads));
            Assert.Single(scheduler.Snapshot.Errors); Assert.Empty(scheduler.Snapshot.Statuses);
        }
        finally { release.Set(); await returned.Task.WaitAsync(TimeSpan.FromSeconds(2)); }
    }
    private static async Task UntilAsync(Func<Task<bool>> condition)
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        while (!await condition().WaitAsync(deadline.Token)) await Task.Delay(1, deadline.Token);
    }
    private sealed class Clock : IClock
    {
        public double UnixSeconds { get; set; } = 1000;
        public readonly Channel<TaskCompletionSource> Delays = Channel.CreateUnbounded<TaskCompletionSource>();
        public async ValueTask DelayAsync(TimeSpan delay, CancellationToken token = default)
        {
            var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            await Delays.Writer.WriteAsync(release, token); await release.Task.WaitAsync(token);
        }
        public async Task AdvanceAsync(double seconds)
        {
            var release = await Delays.Reader.ReadAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(2));
            UnixSeconds = 1000 + seconds; release.TrySetResult();
        }
    }
    private sealed class BluetoothSource(Clock clock) : IBluetoothWatchSource
    {
        public bool WinRtAvailable => true;
        public readonly List<double> Reads = [];
        public readonly TaskCompletionSource Closed = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private bool Connected => clock.UnixSeconds < 1002;
        private BluetoothConnection Connection => new("AABBCCDDEEFF", Connected, Class: 0x020C);
        public Task<BluetoothSnapshot> ReadAsync(CancellationToken token)
        {
            lock (Reads) Reads.Add(clock.UnixSeconds - 1000);
            return Task.FromResult(new BluetoothSnapshot([new("BTHENUM\\DEV_AABBCCDDEEFF\\1", "Phone", "OK", 75, Connected)], [Connection]));
        }
        public Task<IReadOnlyList<BluetoothConnection>> ReadConnectionsAsync(IReadOnlyList<(string Address, bool LowEnergy)> roots, CancellationToken token) => Task.FromResult<IReadOnlyList<BluetoothConnection>>([Connection]);
        public ValueTask DisposeAsync() { Closed.TrySetResult(); return ValueTask.CompletedTask; }
    }
    [Fact]
    public async Task RealBluetoothWatcherPublishesGraceExpiryAtThirtyTwoSecondsWithoutFreshHistoryOrExtraSnapshot()
    {
        var clock = new Clock(); var source = new BluetoothSource(clock); var provider = new BluetoothPnpProvider(source, clock);
        var publications = Channel.CreateUnbounded<PollSnapshot>();
        var scheduler = new PollingCoordinator([new(provider)]); scheduler.Updated += snapshot => publications.Writer.TryWrite(snapshot);
        try
        {
            await scheduler.PollOnceAsync(); var first = await publications.Reader.ReadAsync(); Assert.Single(first.FreshKeys);
            for (int second = 2; second <= 32; second += 2)
            {
                await clock.AdvanceAsync(second);
                if (second is 2 or 6 or 10 or 18 or 32)
                {
                    var update = await publications.Reader.ReadAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(2));
                    Assert.Empty(update.FreshKeys);
                    var phone = Assert.Single(update.Statuses);
                    if (second == 32) { Assert.False(phone.Online); Assert.True(phone.PollingStale); }
                    else Assert.True(phone.Online);
                }
            }
            lock (source.Reads) Assert.Equal(new double[] { 0, 2, 6, 10, 18 }, source.Reads);
            Assert.Empty(scheduler.Snapshot.FreshKeys); Assert.Equal(6, scheduler.Snapshot.Revision);
        }
        finally { scheduler.Dispose(); await source.Closed.Task.WaitAsync(TimeSpan.FromSeconds(2)); }
    }
}
