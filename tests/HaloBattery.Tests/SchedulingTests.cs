using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Scheduling;

namespace HaloBattery.Tests;

public sealed class SchedulingTests
{
    private sealed class Clock : TimeProvider
    {
        public long Seconds = 100;
        public override long TimestampFrequency => 1;
        public override long GetTimestamp() => Seconds;
    }
    private sealed class Provider(string name, Func<CancellationToken, Task<IReadOnlyList<DeviceStatus>>> poll) : IDeviceProvider, IProviderHealth, IRefreshIntervalProvider
    {
        public int Calls;
        public string Name => name;
        public IReadOnlyList<string> Diagnostics => [];
        public IReadOnlyList<string> ReadErrors { get; set; } = [];
        public double? RefreshInterval { get; set; }
        public Task<IReadOnlyList<DeviceStatus>> PollAsync(CancellationToken cancellationToken = default)
        { Interlocked.Increment(ref Calls); return poll(cancellationToken); }
    }
    private static Provider Value(string name = "good", int level = 50) => new(name, _ => Task.FromResult<IReadOnlyList<DeviceStatus>>([new(name, name, level)]));
    private static TaskCompletionSource<IReadOnlyList<DeviceStatus>> Gate() => new(TaskCreationOptions.RunContinuationsAsynchronously);

    [Fact]
    public async Task HangingNativeCallDoesNotBlockHealthyPublicationOrSpawnReplacementCalls()
    {
        var hanging = Gate();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var bad = new Provider("bad", _ => { entered.SetResult(); return hanging.Task; });
        var good = Value();
        using var scheduler = new PollingCoordinator([new(bad, Timeout: TimeSpan.FromMilliseconds(100)), new(good)]);
        var published = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        scheduler.Updated += snapshot => { if (snapshot.Statuses.Any(s => s.Key == "good")) published.TrySetResult(); };
        Task<PollSnapshot> poll = scheduler.PollOnceAsync();
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(2));
        await published.Task.WaitAsync(TimeSpan.FromSeconds(2));
        var result = await poll.WaitAsync(TimeSpan.FromSeconds(2));
        Assert.Single(result.Errors);
        Assert.Single(result.Statuses);
        for (int i = 0; i < 10; i++) await scheduler.PollOnceAsync(force: true);
        Assert.Equal(1, bad.Calls);
        hanging.SetResult([new("late", "Late stale native result", 99)]);
        await Task.Delay(20);
        Assert.DoesNotContain(scheduler.Snapshot.Statuses, s => s.Key == "late");
    }

    [Fact]
    public async Task EachProviderPublicationMarksOnlyItsOwnNewMeasurementsFresh()
    {
        var second = Gate();
        var slow = new Provider("second", _ => second.Task);
        var firstPublished = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        List<PollSnapshot> events = [];
        using var scheduler = new PollingCoordinator([new(Value("first")), new(slow)]);
        scheduler.Updated += snapshot =>
        {
            lock (events) events.Add(snapshot);
            if (snapshot.FreshKeys.Contains("first")) firstPublished.TrySetResult();
        };
        var poll = scheduler.PollOnceAsync();
        await firstPublished.Task.WaitAsync(TimeSpan.FromSeconds(2));
        second.SetResult([new("second", "Second", 50)]);
        await poll;
        PollSnapshot[] snapshots;
        lock (events) snapshots = events.ToArray();
        Assert.Equal(2, snapshots.Length);
        Assert.Equal(new[] { "first" }, snapshots[0].FreshKeys);
        Assert.Equal(new[] { "second" }, snapshots[1].FreshKeys);
        Assert.Equal(2, snapshots[1].Statuses.Count);
        Assert.True(snapshots[1].Revision > snapshots[0].Revision);
    }

    [Fact]
    public async Task SynchronousNativeBlockingBeforeFirstAwaitStillHasIndependentDeadline()
    {
        using var release = new ManualResetEventSlim();
        var bad = new Provider("sync", _ =>
        {
            release.Wait(TimeSpan.FromSeconds(5));
            return Task.FromResult<IReadOnlyList<DeviceStatus>>([]);
        });
        using var scheduler = new PollingCoordinator([new(bad, Timeout: TimeSpan.FromMilliseconds(30)), new(Value())]);
        try
        {
            var result = await scheduler.PollOnceAsync().WaitAsync(TimeSpan.FromSeconds(2));
            Assert.Single(result.Errors);
            Assert.Single(result.Statuses);
        }
        finally { release.Set(); }
    }

    [Fact]
    public async Task RateLimitForceAndExponentialFailureBackoffAreIndependent()
    {
        var clock = new Clock();
        var healthy = Value();
        var bad = new Provider("bad", _ => throw new IOException("fake native failure"));
        using var scheduler = new PollingCoordinator([new(healthy, TimeSpan.FromSeconds(30)), new(bad)], clock);
        await scheduler.PollOnceAsync();
        await scheduler.PollOnceAsync();
        Assert.Equal(1, healthy.Calls);
        Assert.Equal(1, bad.Calls);
        await scheduler.PollOnceAsync(force: true);
        Assert.Equal(2, healthy.Calls);
        Assert.Equal(1, bad.Calls); // force cannot hammer a failed receiver
        clock.Seconds += 5;
        await scheduler.PollOnceAsync();
        Assert.Equal(2, bad.Calls);
        clock.Seconds += 9;
        await scheduler.PollOnceAsync();
        Assert.Equal(2, bad.Calls);
        clock.Seconds++;
        await scheduler.PollOnceAsync();
        Assert.Equal(3, bad.Calls);
        clock.Seconds += 59;
        await scheduler.PollOnceAsync();
        Assert.Equal(3, bad.Calls);
        clock.Seconds++;
        await scheduler.PollOnceAsync();
        Assert.Equal(4, bad.Calls);
    }

    [Fact]
    public async Task CircuitRecoveryNeedsObservedBatteryAndKeepsBoundedStaleCache()
    {
        var clock = new Clock();
        int mode = 0;
        var provider = new Provider("p", _ => mode switch
        {
            0 => Task.FromResult<IReadOnlyList<DeviceStatus>>([new("p", "P", 80)]),
            1 => throw new IOException("failed"),
            2 => Task.FromResult<IReadOnlyList<DeviceStatus>>([new("p", "Unknown", null)]),
            _ => Task.FromResult<IReadOnlyList<DeviceStatus>>([new("p", "Recovered", 40)])
        });
        using var scheduler = new PollingCoordinator([new(provider)], clock);
        await scheduler.PollOnceAsync();
        mode = 1;
        await scheduler.PollOnceAsync(force: true);
        clock.Seconds += 5;
        await scheduler.PollOnceAsync();
        clock.Seconds += 10;
        await scheduler.PollOnceAsync();
        mode = 2;
        clock.Seconds += 60;
        await scheduler.PollOnceAsync();
        Assert.Equal(80, Assert.Single(scheduler.Snapshot.Statuses).Level);
        Assert.True(Assert.Single(scheduler.Snapshot.Statuses).PollingStale);
        Assert.Empty(scheduler.Snapshot.FreshKeys);
        Assert.Single(scheduler.Snapshot.Errors);
        mode = 3;
        clock.Seconds += 60;
        await scheduler.PollOnceAsync();
        Assert.Equal(40, Assert.Single(scheduler.Snapshot.Statuses).Level);
        Assert.False(Assert.Single(scheduler.Snapshot.Statuses).PollingStale);
        Assert.Empty(scheduler.Snapshot.Errors);
    }

    [Fact]
    public async Task TimeoutGreysCachedReadingAndRejectsLateNativeResult()
    {
        var gate = Gate();
        bool hang = false;
        var provider = new Provider("mouse", _ => hang ? gate.Task : Task.FromResult<IReadOnlyList<DeviceStatus>>([new("mouse", "Mouse", 75, Charging: true)]));
        using var scheduler = new PollingCoordinator([new(provider, Timeout: TimeSpan.FromMilliseconds(30))]);
        await scheduler.PollOnceAsync();
        hang = true;
        await scheduler.PollOnceAsync(force: true);
        var stale = Assert.Single(scheduler.Snapshot.Statuses);
        Assert.Equal(75, stale.Level);
        Assert.False(stale.Online);
        Assert.False(stale.ChargingKnown);
        Assert.True(stale.PollingStale);
        Assert.Empty(scheduler.Snapshot.FreshKeys);
        gate.SetResult([new("mouse", "Wrong late result", 100)]);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ReadFailureGreysCachedBatteryButSuccessfulSnapshotCanRemoveIt(bool unknown)
    {
        var clock = new Clock();
        IReadOnlyList<DeviceStatus> values = [new("mouse", "Mouse", 75, Charging: true, Full: true)];
        var provider = new Provider("mouse", _ => Task.FromResult(values));
        using var scheduler = new PollingCoordinator([new(provider)], clock);
        await scheduler.PollOnceAsync();
        provider.ReadErrors = ["receiver busy: native read error 32"];
        values = [];
        var failed = await scheduler.PollOnceAsync(force: true);
        Assert.Contains("receiver busy", Assert.Single(failed.Errors).Value);
        Assert.Contains(failed.Diagnostics.Single().Lines, line => line.Contains("native read error 32", StringComparison.Ordinal));
        var stale = Assert.Single(failed.Statuses);
        Assert.Equal(75, stale.Level);
        Assert.False(stale.Online);
        Assert.False(stale.ChargingKnown);
        Assert.False(stale.Charging);
        Assert.False(stale.Full);
        Assert.False(stale.Asleep);
        Assert.True(stale.PollingStale);
        Assert.Empty(failed.FreshKeys);
        provider.ReadErrors = [];
        values = unknown ? [new("mouse", "Mouse", null)] : [];
        clock.Seconds += 5;
        var retry = await scheduler.PollOnceAsync();
        Assert.Empty(retry.Errors);
        if (unknown) Assert.Null(Assert.Single(retry.Statuses).Level);
        else Assert.Empty(retry.Statuses); // A clean missing-device result respects keep_disconnected=false.
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ExplicitRefreshOrResumeResetsBackoffAndPermitsAnImmediateRetry(bool resume)
    {
        var clock = new Clock();
        int mode = 0;
        var provider = new Provider("mouse", _ => mode switch
        {
            0 => Task.FromResult<IReadOnlyList<DeviceStatus>>([new("mouse", "Mouse", 75)]),
            1 => throw new IOException("receiver busy"),
            _ => Task.FromResult<IReadOnlyList<DeviceStatus>>([new("mouse", "Mouse", 40)])
        });
        provider.RefreshInterval = 2.5;
        using var scheduler = new PollingCoordinator([new(provider)], clock);
        await scheduler.PollOnceAsync();
        mode = 1;
        await scheduler.PollOnceAsync(force: true);
        clock.Seconds += 5;
        await scheduler.PollOnceAsync();
        clock.Seconds += 10;
        await scheduler.PollOnceAsync();
        void Reset()
        {
            if (resume) { scheduler.Suspend(); scheduler.Resume(); }
            else scheduler.RequestRefresh(); // Also used by device-arrival/reconnect notifications.
        }
        Reset();
        var retried = await scheduler.PollOnceAsync();
        Assert.Equal(5, provider.Calls); // No sixty-second circuit wait after explicit recovery.
        Assert.Equal(75, Assert.Single(retried.Statuses).Level);
        Assert.True(Assert.Single(retried.Statuses).PollingStale);
        Assert.Single(retried.Errors);
        clock.Seconds += 4;
        await scheduler.PollOnceAsync();
        Assert.Equal(5, provider.Calls);
        clock.Seconds++;
        mode = 2;
        var recovered = await scheduler.PollOnceAsync();
        Assert.Equal(6, provider.Calls); // New failure starts at five seconds again.
        Assert.Equal(40, Assert.Single(recovered.Statuses).Level);
        Assert.False(Assert.Single(recovered.Statuses).PollingStale);
        Assert.Empty(recovered.Errors);
        Assert.Equal("mouse", Assert.Single(recovered.FreshKeys));
    }

    [Fact]
    public async Task TimedOutReaderKeepsItsConcurrencyLeaseWhileDeferredPeersProgress()
    {
        var gate = Gate();
        var blocked = new Provider("blocked", _ => gate.Task);
        var first = Value("first");
        var deferred = Value("deferred");
        using var scheduler = new PollingCoordinator([new(blocked, Timeout: TimeSpan.FromMilliseconds(30)), new(first), new(deferred)], maxConcurrentReaders: 2);
        try
        {
            var initial = await scheduler.PollOnceAsync().WaitAsync(TimeSpan.FromSeconds(2));
            Assert.Single(initial.Errors);
            Assert.Contains(initial.Statuses, status => status.Key == "first");
            // #816: the lease "first" frees admits "deferred" at once (it used to wait for the next
            // pump); the timed-out "blocked" lease is still held, so only one other reader runs.
            for (int i = 0; i < 200 && deferred.Calls == 0; i++) await Task.Delay(10);
            Assert.Equal(1, deferred.Calls);
            var next = await scheduler.PollOnceAsync().WaitAsync(TimeSpan.FromSeconds(2));
            Assert.Equal(1, blocked.Calls);
            Assert.Equal(1, deferred.Calls);
            Assert.Equal(2, next.Statuses.Count);
            scheduler.RequestRefresh();
            await scheduler.PollOnceAsync().WaitAsync(TimeSpan.FromSeconds(2));
            Assert.Equal(1, blocked.Calls); // Manual refresh never replaces a timed-out native lease.
        }
        finally { gate.TrySetResult([]); }
    }

    [Fact]
    public async Task SuspendInvalidatesOldGenerationAndResumeRefreshes()
    {
        var gate = Gate();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var oldReturned = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        int invocations = 0, active = 0, overlapped = 0;
        var provider = new Provider("p", async _ =>
        {
            int invocation = Interlocked.Increment(ref invocations);
            if (Interlocked.Increment(ref active) > 1) Interlocked.Exchange(ref overlapped, 1);
            try
            {
                if (invocation == 1)
                {
                    entered.TrySetResult();
                    return await gate.Task; // Simulate native code that ignores cancellation.
                }
                return [new("fresh", "Resumed reading", 75)];
            }
            finally
            {
                Interlocked.Decrement(ref active);
                if (invocation == 1) oldReturned.TrySetResult();
            }
        });
        using var scheduler = new PollingCoordinator([new(provider)]);
        var poll = scheduler.PollOnceAsync();
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(2));
        scheduler.Suspend();
        await poll.WaitAsync(TimeSpan.FromSeconds(2));
        Assert.Empty(scheduler.Snapshot.Statuses);
        Assert.Empty(scheduler.Snapshot.FreshKeys);
        Assert.Empty(scheduler.Snapshot.Errors);
        Assert.Equal(0, scheduler.Snapshot.Revision);

        scheduler.Resume();
        await scheduler.PollOnceAsync();
        Assert.Equal(1, provider.Calls); // Resume cannot overlap the retained native lease.
        Assert.Empty(scheduler.Snapshot.Statuses);
        gate.SetResult([new("old", "Superseded", 50)]);
        await oldReturned.Task.WaitAsync(TimeSpan.FromSeconds(2));
        Assert.Empty(scheduler.Snapshot.Statuses);
        Assert.Empty(scheduler.Snapshot.FreshKeys);
        Assert.Equal(0, scheduler.Snapshot.Revision);

        // Logical cancellation completes before detached lease retirement. Retry normal admission,
        // yielding to that cleanup instead of assuming it finished when the old poll returned.
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        while (Volatile.Read(ref provider.Calls) < 2)
        {
            await scheduler.PollOnceAsync(cancellationToken: deadline.Token);
            await Task.Yield();
        }
        Assert.Equal(2, provider.Calls);
        Assert.Equal(0, Volatile.Read(ref active));
        Assert.Equal(0, Volatile.Read(ref overlapped));
        var snapshot = scheduler.Snapshot;
        var fresh = Assert.Single(snapshot.Statuses);
        Assert.Equal("fresh", fresh.Key);
        Assert.Equal("Resumed reading", fresh.Name);
        Assert.Equal(75, fresh.Level);
        Assert.Equal("fresh", Assert.Single(snapshot.FreshKeys));
        Assert.Empty(snapshot.Errors);
        Assert.Equal(1, snapshot.Revision);
    }

    [Fact]
    public async Task DeviceReceiverLeaseAndProviderConflictPreventConcurrentOpens()
    {
        var gate = Gate();
        var first = new Provider("razer", _ => gate.Task);
        var second = Value("barracuda");
        var third = Value("independent");
        var sameDevice = Value("same-device");
        using var scheduler = new PollingCoordinator([new(first, Timeout: TimeSpan.FromMilliseconds(30), DeviceKey: "USB1"), new(second), new(third), new(sameDevice, DeviceKey: "USB1")]);
        await scheduler.PollOnceAsync();
        Assert.Equal(0, second.Calls);
        Assert.Equal(0, sameDevice.Calls);
        Assert.Equal(1, third.Calls);
        gate.SetResult([]);
    }

    // Python #724 (#660): there, a poll whose transport calls were all refused at admission
    // ("native transport busy or at capacity") was counted as a failure, so three refusals
    // during a device's setup paused the reader for a minute. Here a reader that cannot be
    // admitted (reader cap reached, or a conflicting reader / the same receiver still holds
    // its lease) is simply not started: no failure, no backoff, no greyed icon, however
    // long it waits. Once the lease frees, the very next pump reads it. The HID list itself
    // never refuses either: callers join or run in parallel (HidCacheIsolationTests).
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AReaderTurnedAwayAtAdmissionNeverCountsAsAFailure(bool conflict)
    {
        var clock = new Clock();
        var gate = Gate();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var holder = new Provider(conflict ? "gwolves" : "holder", _ => { entered.TrySetResult(); return gate.Task; });
        var mouse = new Provider("pulsar", _ => Task.FromResult<IReadOnlyList<DeviceStatus>>([new("pulsar:wired", "Pulsar (wired)", 31, Charging: true)]));
        using var scheduler = new PollingCoordinator([new(holder, Timeout: TimeSpan.FromMinutes(5)), new(mouse)], clock,
            maxConcurrentReaders: conflict ? 8 : 1);
        var held = scheduler.PollOnceAsync();
        try
        {
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(2));
            // Well past Python's three-refusal breaker and its twelve-refusal limit.
            for (int pump = 0; pump < 20; pump++)
            {
                clock.Seconds += 5;
                var waiting = await scheduler.PollOnceAsync(force: pump % 2 == 0).WaitAsync(TimeSpan.FromSeconds(2));
                Assert.Empty(waiting.Errors);
                Assert.Empty(waiting.Statuses);
            }
            Assert.Equal(0, mouse.Calls);
        }
        finally { gate.TrySetResult([]); }
        await held.WaitAsync(TimeSpan.FromSeconds(2));
        // The holder's lease retires on a detached observer; the clock no longer moves, so
        // the reader is admitted without any backoff as soon as the lease is free.
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        while (Volatile.Read(ref mouse.Calls) == 0)
        {
            await scheduler.PollOnceAsync(cancellationToken: deadline.Token);
            await Task.Yield();
        }
        var read = scheduler.Snapshot;
        Assert.Equal(1, mouse.Calls);
        Assert.Empty(read.Errors);
        var status = Assert.Single(read.Statuses, s => s.Key == "pulsar:wired");
        Assert.Equal((31, true, false), (status.Level, status.Charging, status.PollingStale));
        Assert.Contains("pulsar:wired", read.FreshKeys);
    }

    [Fact]
    public async Task InvalidMeasurementLosesDerivedTextButOtherProviderSurvives()
    {
        var invalid = new Provider("invalid", _ => Task.FromResult<IReadOnlyList<DeviceStatus>>([new("x", "X", 101, Approx: "101%", UiMessage: "invalid")]));
        using var scheduler = new PollingCoordinator([new(invalid), new(Value())]);
        var result = await scheduler.PollOnceAsync();
        var value = result.Statuses.Single(s => s.Key == "x");
        Assert.Null(value.Level);
        Assert.Equal("", value.Approx);
        Assert.Equal("", value.UiMessage);
        Assert.Contains(result.Statuses, s => s.Key == "good");
    }

    [Fact]
    public async Task DisposalDoesNotWaitForUncooperativeNativeCode()
    {
        var gate = Gate();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var provider = new Provider("p", _ => { entered.SetResult(); return gate.Task; });
        var scheduler = new PollingCoordinator([new(provider)]);
        var poll = scheduler.PollOnceAsync();
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(2));
        scheduler.Dispose();
        await poll.WaitAsync(TimeSpan.FromSeconds(2));
        gate.SetResult([new("late", "Late", 80)]);
        Assert.Empty(scheduler.Snapshot.Statuses);
        await Assert.ThrowsAsync<ObjectDisposedException>(() => scheduler.PollOnceAsync());
    }

    [Theory]
    [InlineData(129)]
    [InlineData(257)]
    public async Task LargeRegistryPollsEverySlotWithinTheDefaultReaderBudget(int count)
    {
        var providers = Enumerable.Range(0, count).Select(i => Value($"device-{i}")).ToArray();
        using var scheduler = new PollingCoordinator(providers.Select(p => new PollRegistration(p)), new Clock());

        // #816: one pump starts 8 readers and every freed lease starts the next waiting one, so
        // the whole registry is polled without further pumps (it used to take count / 8 pumps,
        // which starved the last readers when the tray pumped once a second).
        var first = await scheduler.PollOnceAsync();
        Assert.Empty(first.Errors);
        for (int i = 0; i < 500 && scheduler.Snapshot.Statuses.Count < count; i++) await Task.Delay(10);
        Assert.Empty(scheduler.Snapshot.Errors);
        Assert.Equal(count, scheduler.Snapshot.Statuses.Count);
        Assert.All(providers, p => Assert.Equal(1, p.Calls));
        Assert.Equal(count, scheduler.Snapshot.Diagnostics.Count);
        Assert.Contains(scheduler.Snapshot.Statuses, s => s.Key == providers[^1].Name);
    }

    [Fact]
    public void LargeRegistryAllowsSameFamilyButRejectsRepeatedInstances()
    {
        var slots = Enumerable.Range(0, 257).Select(i => new PollRegistration(Value(), DeviceKey: $"receiver-{i}")).ToArray();
        using var scheduler = new PollingCoordinator(slots);
        Assert.Equal(slots.Length, scheduler.Snapshot.Diagnostics.Count);
        var duplicate = new PollRegistration(slots[0].Provider, DeviceKey: "another-receiver");
        Assert.Throws<ArgumentException>("registrations", () => new PollingCoordinator(slots.Append(duplicate)));
    }

    [Fact]
    public void ReusingStatefulProviderInstanceAndInvalidOptionsAreRejected()
    {
        var provider = Value();
        Assert.Throws<ArgumentException>(() => new PollingCoordinator([new(provider), new(provider)]));
        Assert.Throws<ArgumentException>(() => new PollingCoordinator([new(provider, Timeout: TimeSpan.Zero)]));
        Assert.Throws<ArgumentOutOfRangeException>(() => new PollingCoordinator([new(provider)], maxConcurrentReaders: 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => new PollingCoordinator([new(provider)], maxConcurrentReaders: 129));
    }

    [Theory]
    [InlineData(true, false, 75, 1)]
    [InlineData(false, false, 75, 2)]
    [InlineData(true, true, 75, 2)]
    [InlineData(true, false, null, 2)]
    public void BluetoothHeadsetCopyOnlyLosesToLiveHid(bool online, bool stale, int? level, int expected)
    {
        DeviceStatus hid = new("hid:x", "Audeze Maxwell Headset", level, Online: online, Source: "audeze", PollingStale: stale);
        DeviceStatus bt = new("bt:x", "Audeze Maxwell BT", 80, Source: "bluetooth");
        Assert.Equal(expected, DeviceDeduplicator.Merge([hid, bt]).Count);
    }

    [Fact]
    public void BluetoothControllerWinsButDistinctNumberedControllersNeverCollapse()
    {
        DeviceStatus first = new("xinput:1", "Xbox controller 1", 55, Source: "xinput");
        DeviceStatus second = new("bt:x", "Xbox controller 2", 80, Source: "bluetooth", Kind: "gamepad");
        Assert.Equal(2, DeviceDeduplicator.Merge([first, second]).Count);
        Assert.Single(DeviceDeduplicator.Merge([first with { Name = "Xbox controller 2" }, second]));
        Assert.Single(DeviceDeduplicator.Merge([first with { Via = "bluetooth" }, second]));
    }

    [Fact]
    public void ProvenWiredDongleIdentityPrefersCableThenChargingReceiverWithoutMergingOtherDevices()
    {
        DeviceStatus cable = new("cable", "Same model", 75, Source: "vaxee");
        DeviceStatus radio = new("radio", "Same model", 80, Source: "vaxee");
        var merged = DeviceDeduplicator.MergeWiredAndDongle([new(radio, "serial1", false), new(cable, "serial1", true)]);
        Assert.Equal("cable", Assert.Single(merged).Key);
        merged = DeviceDeduplicator.MergeWiredAndDongle([new(cable, "serial1", true), new(radio with { Charging = true }, "serial1", false)]);
        Assert.Equal("radio", Assert.Single(merged).Key);
        merged = DeviceDeduplicator.MergeWiredAndDongle([new(cable, "serial1", true), new(radio, "serial2", false)]);
        Assert.Equal(2, merged.Count);
        merged = DeviceDeduplicator.MergeWiredAndDongle([new(cable with { PollingStale = true }, "serial1", true), new(radio, "serial1", false)]);
        Assert.Equal("radio", Assert.Single(merged).Key);
        Assert.Throws<ArgumentException>(() => DeviceDeduplicator.MergeWiredAndDongle([new(cable, "", true)]));
    }

    [Fact]
    public async Task RefreshRequestedDuringAnActiveReadIsHonouredWhenThatReadCompletes()
    {
        var clock = new Clock();
        var gate = Gate();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        int reads = 0;
        var provider = new Provider("mouse", _ =>
        {
            if (Interlocked.Increment(ref reads) > 1) return Task.FromResult<IReadOnlyList<DeviceStatus>>([new("mouse", "Mouse", 40)]);
            entered.SetResult();
            return gate.Task;
        });
        using var scheduler = new PollingCoordinator([new(provider, Interval: TimeSpan.FromSeconds(60))], clock);
        Task<PollSnapshot> first = scheduler.PollOnceAsync();
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(2));
        scheduler.RequestRefresh(); // The receiver arrives after this read enumerated.
        gate.SetResult([]);
        Assert.Empty((await first.WaitAsync(TimeSpan.FromSeconds(2))).Statuses);
        // The clock never advances: only the pending request can admit the second read, once the
        // first read's lease has retired.
        for (int i = 0; i < 200 && provider.Calls < 2; i++)
        {
            await scheduler.PollOnceAsync().WaitAsync(TimeSpan.FromSeconds(2));
            if (provider.Calls < 2) await Task.Delay(10);
        }
        Assert.Equal(2, provider.Calls);
        // The re-read may have been started by the retiring lease rather than by a pump above.
        for (int i = 0; i < 200 && scheduler.Snapshot.Statuses.Count == 0; i++) await Task.Delay(10);
        Assert.Equal(40, Assert.Single(scheduler.Snapshot.Statuses).Level);
        for (int i = 0; i < 5; i++)
        {
            await Task.Delay(10);
            await scheduler.PollOnceAsync().WaitAsync(TimeSpan.FromSeconds(2));
        }
        Assert.Equal(2, provider.Calls); // One extra read per request; the interval applies again.
        clock.Seconds += 60;
        await scheduler.PollOnceAsync().WaitAsync(TimeSpan.FromSeconds(2));
        Assert.Equal(3, provider.Calls);
    }

    [Fact]
    public async Task RefreshHonouredByAReadStartsItsReReadWithoutAnotherPumpAndStartsNoOtherFamily()
    {
        // While quiet the tray pumps only on a refresh request or every five minutes. The request's
        // own pump has already skipped the busy slot, so the re-read must not depend on a later one.
        var clock = new Clock();
        var gate = Gate();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        int reads = 0;
        var provider = new Provider("mouse", _ =>
        {
            if (Interlocked.Increment(ref reads) > 1) return Task.FromResult<IReadOnlyList<DeviceStatus>>([new("mouse", "Mouse", 40)]);
            entered.SetResult();
            return gate.Task;
        });
        var other = Value("keyboard");
        using var scheduler = new PollingCoordinator([new(provider, Interval: TimeSpan.FromSeconds(60)), new(other, Interval: TimeSpan.FromSeconds(60))], clock);
        Task<PollSnapshot> first = scheduler.PollOnceAsync();
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(2));
        for (int i = 0; i < 200 && other.Calls < 1; i++) await Task.Delay(10);
        scheduler.RequestRefresh();
        // The request's own pump: the busy slot is skipped, the idle family is read once more.
        Task<PollSnapshot> requested = scheduler.PollOnceAsync();
        for (int i = 0; i < 200 && other.Calls < 2; i++) await Task.Delay(10);
        Assert.Equal(2, other.Calls);
        clock.Seconds += 120; // Every family is overdue by the time the long read returns.
        gate.SetResult([]);
        await Task.WhenAll(first, requested).WaitAsync(TimeSpan.FromSeconds(2));
        for (int i = 0; i < 200 && provider.Calls < 2; i++) await Task.Delay(10); // No pump from here on.
        Assert.Equal(2, provider.Calls);
        for (int i = 0; i < 200 && !scheduler.Snapshot.Statuses.Any(status => status.Key == "mouse"); i++) await Task.Delay(10);
        Assert.Equal(40, scheduler.Snapshot.Statuses.Single(status => status.Key == "mouse").Level);
        await Task.Delay(50);
        Assert.Equal(2, provider.Calls); // One re-read for one request.
        Assert.Equal(2, other.Calls); // The overdue idle family still waits for the caller's pump.
    }

    [Fact]
    public async Task RefreshDuringATimedOutLeaseGivesExactlyOneNewRead()
    {
        // The read was already observed (timed out) but its native call still holds the lease.
        // RequestRefresh sets Due = 0 itself then; admission must clear the pending flag, or the
        // next read would also end with Due = 0 and one request would cost two reads.
        var clock = new Clock();
        var gate = Gate();
        int reads = 0;
        var provider = new Provider("mouse", _ => Interlocked.Increment(ref reads) == 1
            ? gate.Task : Task.FromResult<IReadOnlyList<DeviceStatus>>([new("mouse", "Mouse", 40)]));
        using var scheduler = new PollingCoordinator([new(provider, Interval: TimeSpan.FromSeconds(60), Timeout: TimeSpan.FromMilliseconds(30))], clock);
        Assert.Single((await scheduler.PollOnceAsync().WaitAsync(TimeSpan.FromSeconds(2))).Errors); // Timed out, lease kept.
        scheduler.RequestRefresh();
        gate.SetResult([]);
        for (int i = 0; i < 200 && provider.Calls < 2; i++)
        {
            await scheduler.PollOnceAsync().WaitAsync(TimeSpan.FromSeconds(2));
            if (provider.Calls < 2) await Task.Delay(10);
        }
        Assert.Equal(2, provider.Calls);
        for (int i = 0; i < 10; i++)
        {
            await Task.Delay(10);
            await scheduler.PollOnceAsync().WaitAsync(TimeSpan.FromSeconds(2));
        }
        Assert.Equal(2, provider.Calls);
    }

    [Fact]
    public async Task RefreshDuringATimedOutLeaseStartsItsReadWhenTheLeaseRetiresWithoutAnotherPump()
    {
        // Quiet mode: after the request's own pump nothing pumps for up to five minutes. The read
        // was already observed, so only the retiring lease can start the one the request asked for.
        var clock = new Clock();
        var gate = Gate();
        int reads = 0;
        var provider = new Provider("mouse", _ => Interlocked.Increment(ref reads) == 1
            ? gate.Task : Task.FromResult<IReadOnlyList<DeviceStatus>>([new("mouse", "Mouse", 40)]));
        using var scheduler = new PollingCoordinator([new(provider, Interval: TimeSpan.FromSeconds(60), Timeout: TimeSpan.FromMilliseconds(30))], clock);
        Assert.Single((await scheduler.PollOnceAsync().WaitAsync(TimeSpan.FromSeconds(2))).Errors); // Timed out, lease kept.
        scheduler.RequestRefresh();
        await scheduler.PollOnceAsync().WaitAsync(TimeSpan.FromSeconds(2)); // The request's pump skips the busy slot.
        Assert.Equal(1, provider.Calls);
        gate.SetResult([]); // The native call returns. No pump from here on.
        for (int i = 0; i < 200 && provider.Calls < 2; i++) await Task.Delay(10);
        Assert.Equal(2, provider.Calls);
        for (int i = 0; i < 200 && scheduler.Snapshot.Statuses.Count == 0; i++) await Task.Delay(10);
        Assert.Equal(40, Assert.Single(scheduler.Snapshot.Statuses).Level);
        await Task.Delay(50);
        Assert.Equal(2, provider.Calls); // Exactly one new read.
    }

    [Fact]
    public async Task RefreshRequestedDuringAFailingReadRetriesOnceAndThenBacksOff()
    {
        var clock = new Clock();
        var gate = Gate();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        int reads = 0;
        var provider = new Provider("mouse", _ =>
        {
            if (Interlocked.Increment(ref reads) > 1) throw new IOException("receiver busy");
            entered.SetResult();
            return gate.Task;
        });
        using var scheduler = new PollingCoordinator([new(provider, Interval: TimeSpan.FromSeconds(60))], clock);
        Task<PollSnapshot> first = scheduler.PollOnceAsync();
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(2));
        scheduler.RequestRefresh();
        gate.SetException(new IOException("receiver gone"));
        Assert.Single((await first.WaitAsync(TimeSpan.FromSeconds(2))).Errors);
        for (int i = 0; i < 200 && provider.Calls < 2; i++)
        {
            await scheduler.PollOnceAsync().WaitAsync(TimeSpan.FromSeconds(2));
            if (provider.Calls < 2) await Task.Delay(10);
        }
        Assert.Equal(2, provider.Calls); // The single retry the request asked for.
        for (int i = 0; i < 5; i++)
        {
            await Task.Delay(10);
            await scheduler.PollOnceAsync().WaitAsync(TimeSpan.FromSeconds(2));
        }
        Assert.Equal(2, provider.Calls); // The second failure waits out its backoff.
        clock.Seconds += 9;
        await scheduler.PollOnceAsync().WaitAsync(TimeSpan.FromSeconds(2));
        Assert.Equal(2, provider.Calls);
        clock.Seconds++;
        await scheduler.PollOnceAsync().WaitAsync(TimeSpan.FromSeconds(2));
        Assert.Equal(3, provider.Calls);
    }

    [Fact]
    public void ShortModelFragmentsNeverHideUnrelatedDevice()
    {
        DeviceStatus hid = new("hid:x", "Razer", 50, Source: "razer");
        DeviceStatus bt = new("bt:x", "Razer Barracuda Pro", 80, Source: "bluetooth");
        Assert.Equal(2, DeviceDeduplicator.Merge([hid, bt]).Count);
    }
}
