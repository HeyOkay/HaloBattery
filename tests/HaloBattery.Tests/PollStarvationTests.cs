using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers;
using HaloBattery.Core.Scheduling;
using HaloBattery.Core.Transport;

namespace HaloBattery.Tests;

// #816: the tray pumps PollingCoordinator once a second and the coordinator lets 8 ordinary readers
// run at once. Each pump admitted at most 8 readers, so with more than 8 x 15 readers due every 15 s
// the readers registered last were never polled at all (the EWEADN X87 reader, last in the registry,
// read the keyboard under --probe and never in the tray; ATK N9, Endgame, ROCCAT, the generic HID
// battery reader and others were starved the same way). A freed lease now admits the waiting readers
// at once, and the most overdue reader goes first.
public sealed class PollStarvationTests
{
    private sealed class Time : TimeProvider
    {
        public long Milliseconds = 100_000;
        public override long TimestampFrequency => 1000;
        public override long GetTimestamp() => Interlocked.Read(ref Milliseconds);
        public void Advance(double seconds) => Interlocked.Add(ref Milliseconds, (long)Math.Round(seconds * 1000));
    }

    private sealed class Reader(string name) : IDeviceProvider
    {
        public int Calls;
        public TaskCompletionSource<IReadOnlyList<DeviceStatus>>? Gate;
        public string Name => name;
        public IReadOnlyList<string> Diagnostics => [];
        public Task<IReadOnlyList<DeviceStatus>> PollAsync(CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref Calls);
            return Gate?.Task ?? Task.FromResult<IReadOnlyList<DeviceStatus>>([]);
        }
    }

    // Admissions after a freed lease run on the thread pool; wait until nothing more changes.
    private static async Task Settle(Func<int> total)
    {
        int last = -1;
        for (int i = 0, stable = 0; i < 300 && stable < 5; i++)
        {
            int now = total();
            stable = now == last ? stable + 1 : 0;
            last = now;
            await Task.Delay(10);
        }
    }

    // A pump that leaves a gated reader running is not awaited: PollOnceAsync waits for its reads,
    // and a gated read would end only at the 20 s timeout (real time) and count as a failure.
    private static async Task Pump(PollingCoordinator coordinator, Func<int> total, bool force = false, CancellationToken token = default)
    {
        _ = coordinator.PollOnceAsync(force, token);
        await Settle(total);
    }

    // The tray: one pump per second, 8 leases, a 15 s interval.
    private static async Task RunLikeTheTray(PollingCoordinator coordinator, Time time, Reader[] readers, int seconds)
    {
        for (int second = 0; second < seconds; second++)
        {
            await coordinator.PollOnceAsync();
            await Settle(() => readers.Sum(r => Volatile.Read(ref r.Calls)));
            time.Advance(1);
        }
    }

    [Fact]
    public async Task EveryOneOf160ReadersIsPolledWithTheTraysOncePerSecondPump()
    {
        var time = new Time();
        var readers = Enumerable.Range(0, 160).Select(i => new Reader($"reader{i:000}")).ToArray();
        using var coordinator = new PollingCoordinator(readers.Select(r => new PollRegistration(r, TimeSpan.FromSeconds(15))), time);

        await RunLikeTheTray(coordinator, time, readers, 2);
        Assert.All(readers, r => Assert.Equal(1, r.Calls));    // the first pump reaches the last reader too

        await RunLikeTheTray(coordinator, time, readers, 60);
        Assert.All(readers, r => Assert.InRange(r.Calls, 4, 6)); // every 15 s, none starved
    }

    [Fact]
    public async Task TheAppsOwnRegistryIsPolledToTheLastReader()
    {
        var presence = NSubstitute.Substitute.For<IHidPresenceSource>();
        NSubstitute.SubstituteExtensions.Returns(presence.InterfacePaths(), new HashSet<string>());
        var providers = ProviderRegistry.Create(new() { BluetoothEnabled = false }, new HidEnumerationCache(new ScriptedHidTransport(), presence));
        var time = new Time();
        var counted = providers.Where(p => p is not IBackgroundDeviceProvider).Select(p => new Counted(p)).ToArray();
        using var coordinator = new PollingCoordinator(counted.Select(p => new PollRegistration(p, TimeSpan.FromSeconds(15))), time);

        for (int second = 0; second < 40; second++)
        {
            await coordinator.PollOnceAsync();
            await Settle(() => counted.Sum(c => Volatile.Read(ref c.Calls)));
            time.Advance(1);
        }

        Assert.True(counted.Length > 120, $"only {counted.Length} readers");
        Assert.All(counted, c => Assert.True(c.Calls >= 2, $"{c.Name} was polled {c.Calls} time(s) in 40 s"));
        Assert.Contains(counted, c => c.Name == "hid_battery");
    }

    private sealed class Counted(IDeviceProvider inner) : IDeviceProvider
    {
        public int Calls;
        public string Name => inner.Name;
        public IReadOnlyList<string> Diagnostics => inner.Diagnostics;
        public Task<IReadOnlyList<DeviceStatus>> PollAsync(CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref Calls);
            return inner.PollAsync(cancellationToken);
        }
    }

    [Fact]
    public async Task AFreedLeaseGoesToTheMostOverdueReaderNotTheFirstRegistered()
    {
        var time = new Time();
        Reader a = new("a") { Gate = new() }, b = new("b") { Gate = new() }, c = new("c") { Gate = new() };
        using var coordinator = new PollingCoordinator(new[] { a, b, c }.Select(r => new PollRegistration(r, TimeSpan.FromSeconds(1))), time, maxConcurrentReaders: 1);

        await Pump(coordinator, () => a.Calls + b.Calls + c.Calls); // a takes the only lease; b and c wait
        Assert.Equal((1, 0, 0), (a.Calls, b.Calls, c.Calls));

        a.Gate.SetResult([]); a.Gate = new();                    // a frees it at t=0 and is due again at t=1
        await Settle(() => a.Calls + b.Calls + c.Calls);
        Assert.Equal((1, 1, 0), (a.Calls, b.Calls, c.Calls));     // b, waiting since t=0, goes first

        time.Advance(5);                                        // a is due since t=1, c since t=0
        b.Gate.SetResult([]); b.Gate = new();
        await Settle(() => a.Calls + b.Calls + c.Calls);
        Assert.Equal((1, 1, 1), (a.Calls, b.Calls, c.Calls));     // c, the most overdue, before a

        c.Gate.SetResult([]);
        await Settle(() => a.Calls + b.Calls + c.Calls);
        Assert.Equal((2, 1, 1), (a.Calls, b.Calls, c.Calls));
    }

    // Review of #837: the pass a freed lease starts is not forced, so a reader that a forced refresh
    // left waiting for the only lease was skipped until its ordinary interval came round.
    [Fact]
    public async Task AForcedRefreshStillReachesTheReaderItLeftWaitingForALease()
    {
        var time = new Time();
        Reader a = new("a") { Gate = new() }, b = new("b");
        using var coordinator = new PollingCoordinator(new[] { a, b }.Select(r => new PollRegistration(r, TimeSpan.FromSeconds(15))), time, maxConcurrentReaders: 1);

        int Total() => a.Calls + b.Calls;

        await Pump(coordinator, Total);                          // a takes the lease, b waits
        a.Gate.SetResult([]); a.Gate = new();                    // b starts on the freed lease
        await Settle(Total);
        Assert.Equal((1, 1), (a.Calls, b.Calls));                // both next due at t+15

        await Pump(coordinator, Total, force: true);             // before either is due: a runs, b waits
        Assert.Equal((2, 1), (a.Calls, b.Calls));
        await Pump(coordinator, Total);                          // the tray's ordinary pump: lease still taken
        Assert.Equal((2, 1), (a.Calls, b.Calls));

        a.Gate.SetResult([]);                                    // a retires; the clock has not moved
        await Settle(Total);
        Assert.Equal((2, 2), (a.Calls, b.Calls));                // b is read now, a is not started again

        await Pump(coordinator, Total);                          // the forced read was used up
        Assert.Equal((2, 2), (a.Calls, b.Calls));
        time.Advance(15);
        await Pump(coordinator, Total);
        Assert.Equal((3, 3), (a.Calls, b.Calls));                // and the ordinary interval goes on
    }

    // Review of #837: the deferred force kept only a bool, so a force whose caller had cancelled it
    // still started b before it was due, under the next ordinary pump's token. 1 lease, a and b
    // polled; a cancellable force runs a and leaves b waiting; the force is cancelled while a runs.
    private static async Task<(Reader a, Reader b, PollingCoordinator coordinator, Func<int> total)> TwoReadersPolledOnce(Time time)
    {
        Reader a = new("a") { Gate = new() }, b = new("b");
        var coordinator = new PollingCoordinator(new[] { a, b }.Select(r => new PollRegistration(r, TimeSpan.FromSeconds(15))), time, maxConcurrentReaders: 1);
        int Total() => a.Calls + b.Calls;
        await Pump(coordinator, Total);                          // a takes the lease, b waits
        a.Gate.SetResult([]); a.Gate = new();                    // b starts on the freed lease
        await Settle(Total);
        Assert.Equal((1, 1), (a.Calls, b.Calls));                // both next due at t+15
        return (a, b, coordinator, Total);
    }

    [Fact]
    public async Task ACancelledForcedRefreshNoLongerStartsTheReaderItLeftWaiting()
    {
        var time = new Time();
        var (a, b, coordinator, total) = await TwoReadersPolledOnce(time);
        using var owned = coordinator;
        using var force = new CancellationTokenSource();

        await Pump(coordinator, total, force: true, force.Token); // before either is due: a runs, b waits
        Assert.Equal((2, 1), (a.Calls, b.Calls));
        force.Cancel();                                          // the caller cancels while a is in flight
        await Settle(total);
        await Pump(coordinator, total);                          // an ordinary pump with its own token
        Assert.Equal((2, 1), (a.Calls, b.Calls));

        a.Gate!.SetResult([]);                                   // a's lease frees; the clock has not moved
        await Settle(total);
        Assert.Equal((2, 1), (a.Calls, b.Calls));                // b is not due and no longer forced
        await Pump(coordinator, total);
        Assert.Equal((2, 1), (a.Calls, b.Calls));

        time.Advance(15);
        await Pump(coordinator, total);
        Assert.Equal((3, 2), (a.Calls, b.Calls));                // b keeps its ordinary interval
    }

    [Fact]
    public async Task AForcedRefreshCancelledAfterTheNextPumpDoesNotStartTheReaderItLeftWaiting()
    {
        var time = new Time();
        var (a, b, coordinator, total) = await TwoReadersPolledOnce(time);
        using var owned = coordinator;
        using var force = new CancellationTokenSource();

        await Pump(coordinator, total, force: true, force.Token);
        await Pump(coordinator, total);                          // b, still forced, waits again: the refill is armed
        Assert.Equal((2, 1), (a.Calls, b.Calls));
        force.Cancel();                                          // cancelled before the lease frees
        await Settle(total);

        a.Gate!.SetResult([]);                                   // the refill runs under the ordinary token
        await Settle(total);
        Assert.Equal((2, 1), (a.Calls, b.Calls));                // and finds the force cancelled
    }

    [Fact]
    public async Task ALiveForcedRefreshStillStartsTheReaderWhenALaterForceIsCancelled()
    {
        var time = new Time();
        var (a, b, coordinator, total) = await TwoReadersPolledOnce(time);
        using var owned = coordinator;
        using var first = new CancellationTokenSource();
        using var second = new CancellationTokenSource();

        await Pump(coordinator, total, force: true, first.Token); // a runs, b waits
        await Pump(coordinator, total, force: true, second.Token); // a still runs, b waits again
        Assert.Equal((2, 1), (a.Calls, b.Calls));
        second.Cancel();                                         // the first force is still live
        await Settle(total);
        await Pump(coordinator, total);                          // the ordinary pump arms the refill
        Assert.Equal((2, 1), (a.Calls, b.Calls));

        a.Gate!.SetResult([]);
        await Settle(total);
        Assert.Equal((2, 2), (a.Calls, b.Calls));                // b is read on the freed lease, before it is due
        await Pump(coordinator, total);
        Assert.Equal((2, 2), (a.Calls, b.Calls));                // the force was used up
    }

    [Fact]
    public async Task AReaderAForcedRefreshLeftWaitingGoesBeforeAnOverdueOne()
    {
        var time = new Time();
        Reader o = new("o") { Gate = new() }, l = new("l"), p = new("p");
        var registrations = new[] { new PollRegistration(o, TimeSpan.FromSeconds(5)), new PollRegistration(l, TimeSpan.FromSeconds(60)), new PollRegistration(p, TimeSpan.FromSeconds(60)) };
        using var coordinator = new PollingCoordinator(registrations, time, maxConcurrentReaders: 1);
        int Total() => o.Calls + l.Calls + p.Calls;

        await Pump(coordinator, Total);                          // t=100: o, then l and p on the freed lease
        o.Gate.SetResult([]); o.Gate = new();
        await Settle(Total);
        Assert.Equal((1, 1, 1), (o.Calls, l.Calls, p.Calls));    // due: o at 105, l and p at 160

        await Pump(coordinator, Total, force: true);             // o (due first) runs; l and p wait, forced
        Assert.Equal((2, 1, 1), (o.Calls, l.Calls, p.Calls));
        l.Gate = new();
        o.Gate.SetResult([]); o.Gate = new();                    // o due again at 105; l takes the lease
        await Settle(Total);
        Assert.Equal((2, 2, 1), (o.Calls, l.Calls, p.Calls));

        time.Advance(10);                                        // t=110: o is overdue, p is not due before 160
        p.Gate = new();
        l.Gate.SetResult([]);
        await Settle(Total);
        Assert.Equal((2, 2, 2), (o.Calls, l.Calls, p.Calls));    // the forced p first, o waits

        p.Gate.SetResult([]);
        await Settle(Total);
        Assert.Equal((3, 2, 2), (o.Calls, l.Calls, p.Calls));
        o.Gate.SetResult([]);
    }

    [Fact]
    public async Task NoFreedLeaseAdmitsAnythingAfterDispose()
    {
        var time = new Time();
        Reader a = new("a") { Gate = new() }, b = new("b");
        var coordinator = new PollingCoordinator(new[] { a, b }.Select(r => new PollRegistration(r, TimeSpan.FromSeconds(1))), time, maxConcurrentReaders: 1);
        await Pump(coordinator, () => a.Calls + b.Calls);
        coordinator.Dispose();
        a.Gate.SetResult([]);
        await Settle(() => a.Calls + b.Calls);
        Assert.Equal((1, 0), (a.Calls, b.Calls));
    }
}
