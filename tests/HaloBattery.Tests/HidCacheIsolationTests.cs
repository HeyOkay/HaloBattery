using System.Collections.Concurrent;
using HaloBattery.Core.Transport;

namespace HaloBattery.Tests;

public sealed class HidCacheIsolationTests
{
    private const ushort VendorA = 0x1234, VendorB = 0xabcd, AbsentVendor = 0xbeef;
    private static readonly TimeSpan Deadline = TimeSpan.FromSeconds(5);
    private const string PathA = @"\\?\hid#vid_1234&pid_0001#a";
    private const string PathB = @"\\?\hid#vid_abcd&pid_0001#b";

    [Fact]
    public async Task BlockedNativeVendorDoesNotBlockAbsentOtherVendor()
    {
        using var native = new Native();
        using var presence = new Presence();
        var cache = new HidEnumerationCache(native, presence);
        var a = Start(cache, VendorA);
        Query? b = null;
        try
        {
            Assert.True(native.EnteredA.Wait(Deadline));
            b = Start(cache, AbsentVendor);
            Assert.Empty(await b.Work.WaitAsync(Deadline));
            Assert.False(a.Work.IsCompleted);
            Assert.Equal(1, native.Calls);
            Assert.Equal(1, cache.AbsentSkips);
            Assert.Equal(0, cache.NativeEnumerations); // Ordinary count follows native success.
            Assert.Equal(2, presence.Calls);
        }
        finally { native.ReleaseA.Set(); await Drain(a); await Drain(b); }
        Assert.Single(await a.Work);
        Assert.Equal(1, cache.NativeEnumerations);
    }

    [Fact]
    public async Task BlockedNativeVendorDoesNotBlockPrimedCachedOtherVendor()
    {
        using var native = new Native();
        using var presence = new Presence();
        var cache = new HidEnumerationCache(native, presence);
        var primed = Assert.Single(cache.Enumerate(VendorB));
        var a = Start(cache, VendorA);
        Query? b = null;
        try
        {
            Assert.True(native.EnteredA.Wait(Deadline));
            b = Start(cache, VendorB);
            var cached = Assert.Single(await b.Work.WaitAsync(Deadline));
            Assert.False(a.Work.IsCompleted);
            Assert.Equal(primed.Path, cached.Path);
            Assert.NotSame(primed.Path, cached.Path);
            Assert.Equal(2, native.Calls); // Primed B and currently blocked A only.
            Assert.Equal(1, cache.CacheHits);
            Assert.Equal(3, presence.Calls);
        }
        finally { native.ReleaseA.Set(); await Drain(a); await Drain(b); }
        Assert.Single(await a.Work);
    }

    [Fact]
    public async Task AnotherVendorsDeviceArrivingWhileItsReadIsHeldUpKeepsThisVendorCached()
    {
        // test_hidlist.PerVendorCacheTest.test_a_held_up_enumeration_does_not_hold_back_the_cached_vendors (#660)
        using var native = new Native();
        using var presence = new Presence { Snapshot = new HashSet<string>(StringComparer.Ordinal) { PathB } };
        var cache = new HidEnumerationCache(native, presence);
        Assert.Single(cache.Enumerate(VendorB));
        presence.Snapshot = PresentPaths();               // vendor A's device goes in
        var a = Start(cache, VendorA);
        Query? b = null;
        try
        {
            Assert.True(native.EnteredA.Wait(Deadline));   // inside hidapi, waiting
            b = Start(cache, VendorB);
            Assert.Single(await b.Work.WaitAsync(Deadline)); // meanwhile: at once, from the cache
            Assert.False(a.Work.IsCompleted);
            Assert.Equal(1, cache.CacheHits);
        }
        finally { native.ReleaseA.Set(); await Drain(a); await Drain(b); }
        Assert.Single(await a.Work);
        Assert.Single(cache.Enumerate(VendorA));          // and its result is cached
        Assert.Equal(2, native.Calls);
    }

    [Fact]
    public async Task SameVendorSameDevicesJoinTheRunningReadAndGetClonedResult()
    {
        // hidlist.enumerate (#718): a reader asking for the same devices while that list is
        // being read waits for the running call instead of starting another.
        using var native = new Native();
        using var presence = new Presence();
        var cache = new HidEnumerationCache(native, presence);
        var first = Start(cache, VendorA);
        Query? second = null;
        try
        {
            Assert.True(native.EnteredA.Wait(Deadline));
            second = Start(cache, VendorA);
            Assert.True(presence.SecondRead.Wait(Deadline)); // The second reader looks at the devices first.
            await AssertBlocked(second);
            Assert.Equal(2, presence.Calls);
            Assert.Equal(1, native.Calls);
        }
        finally { native.ReleaseA.Set(); await Drain(first); await Drain(second); }
        var one = Assert.Single(await first.Work);
        var two = Assert.Single(await second!.Work);
        Assert.Equal(one.Path, two.Path);
        Assert.NotSame(one.Path, two.Path);
        one.Path[0] = 99;
        Assert.NotEqual(one.Path[0], two.Path[0]);
        Assert.Equal(2, presence.Calls);
        Assert.Equal(1, native.Calls);
        Assert.Equal(1, cache.NativeEnumerations);
        Assert.Equal(0, cache.CacheHits); // Joined, not served from the cache.
        Assert.Single(cache.Enumerate(VendorA));
        Assert.Equal(1, cache.CacheHits);
        Assert.Equal(1, native.Calls);
    }

    [Fact]
    public async Task AFailedReadReachesTheReaderWaitingOnItAndIsNotCached()
    {
        // test_hidlist.PerVendorCacheTest.test_a_failed_refresh_reaches_the_reader_waiting_on_it
        using var native = new Native { FailFirstA = true };
        using var presence = new Presence();
        var cache = new HidEnumerationCache(native, presence);
        var first = Start(cache, VendorA);
        Query? second = null;
        try
        {
            Assert.True(native.EnteredA.Wait(Deadline));
            second = Start(cache, VendorA);
            Assert.True(presence.SecondRead.Wait(Deadline));
            await AssertBlocked(second);
        }
        finally { native.ReleaseA.Set(); }
        var one = await Assert.ThrowsAsync<IOException>(async () => { await first.Work.WaitAsync(Deadline); });
        var two = await Assert.ThrowsAsync<IOException>(async () => { await second!.Work.WaitAsync(Deadline); });
        Assert.Same(one, two);
        Assert.Equal(1, native.Calls);
        Assert.Equal(0, cache.NativeEnumerations);
        Assert.Single(cache.Enumerate(VendorA)); // Nothing was cached from the failure.
        Assert.Equal(2, native.Calls);
    }

    [Fact]
    public async Task AReaderSeeingOtherDevicesStartsItsOwnReadAndTheNewerListStays()
    {
        // test_hidlist.PerVendorCacheTest.test_an_older_refresh_finishing_last_does_not_replace_the_newer_list:
        // the older read (dongle only) stalls and the cable goes in. A reader that sees other
        // devices does not join the older read and, with no native gate, finishes while the
        // older read is still stalled; the older read returning last must not replace it.
        var dongle = @"\\?\hid#vid_1234&pid_5502#dongle";
        var cable = @"\\?\hid#vid_1234&pid_3524#cable";
        var paths = new HashSet<string>(StringComparer.Ordinal) { dongle };
        using var stalled = new ManualResetEventSlim();
        using var olderListed = new ManualResetEventSlim();
        var native = new Listing(() => paths);
        var presence = new Snapshot(() => paths);
        var cache = new HidEnumerationCache(native, presence);
        int reads = 0;
        native.AfterList = () => { if (Interlocked.Increment(ref reads) == 1) { olderListed.Set(); stalled.Wait(Deadline); } };
        var older = Task.Factory.StartNew(() => cache.Enumerate(0x1234), CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
        Assert.True(olderListed.Wait(Deadline));
        paths = new HashSet<string>(StringComparer.Ordinal) { dongle, cable };
        var newer = Task.Factory.StartNew(() => cache.Enumerate(0x1234), CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
        Assert.Equal(2, (await newer.WaitAsync(Deadline)).Count);
        Assert.False(older.IsCompleted);
        stalled.Set(); // The older read returns after the newer one finished.
        Assert.Single(await older.WaitAsync(Deadline));
        Assert.Equal(2, native.Calls);
        Assert.Equal(2, cache.Enumerate(0x1234).Count); // Still the newer list,
        Assert.Equal(2, native.Calls);                   // served from the cache.
    }

    [Fact]
    public void AnOlderTicketNeverReplacesTheCachedList()
    {
        // hidlist._store_locked (#718), independent of thread timing.
        var dongle = @"\\?\hid#vid_1234&pid_5502#dongle";
        var cable = @"\\?\hid#vid_1234&pid_3524#cable";
        var paths = new HashSet<string>(StringComparer.Ordinal) { dongle, cable };
        var native = new Listing(() => paths);
        var cache = new HidEnumerationCache(native, new Snapshot(() => paths));
        Assert.Equal(2, cache.Enumerate(0x1234).Count);
        HidDeviceInfo[] stale = [Info(0x1234) with { ProductId = 9 }, Info(0x1234) with { ProductId = 9 }];
        cache.Store(0x1234, paths, stale, 0); // An older call storing late is ignored.
        Assert.All(cache.Enumerate(0x1234), device => Assert.Equal(1, device.ProductId));
        Assert.Equal(1, native.Calls);
        cache.Store(0x1234, paths, stale, long.MaxValue);
        Assert.All(cache.Enumerate(0x1234), device => Assert.Equal(9, device.ProductId));
        Assert.Equal(1, native.Calls);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DifferentVendorCacheMissesEnumerateInParallelIncludingNullFallback(bool fallback)
    {
        // The pinned hidapi keeps hid_error(NULL)'s string per thread, so there is no
        // process-wide native gate: vendor B's cache miss completes while A's native call
        // is still held up.
        using var native = new Native();
        using var presence = new Presence { Snapshot = fallback ? null : PresentPaths() };
        var cache = new HidEnumerationCache(native, presence);
        var a = Start(cache, VendorA, 7);
        Query? b = null;
        try
        {
            Assert.True(native.EnteredA.Wait(Deadline));
            b = Start(cache, VendorB, 8);
            var listed = await b.Work.WaitAsync(Deadline);
            Assert.False(a.Work.IsCompleted);
            Assert.Equal(2, native.Calls);
            Assert.Equal(2, native.MaximumActive); // B ran inside the native call while A was in it.
            Assert.Equal(fallback ? 2 : 1, cache.NativeEnumerations);
            if (fallback) Assert.Same(native.ResultB, listed);
            else Assert.Empty(listed); // The cached vendor list (product 1) is filtered by product 8.
        }
        finally { native.ReleaseA.Set(); await Drain(a); await Drain(b); }
        await a.Work;
        Assert.Equal(2, native.Calls);
        Assert.Equal(2, cache.NativeEnumerations);
        Assert.Equal(new[] { (VendorA, (ushort)(fallback ? 7 : 0)), (VendorB, (ushort)(fallback ? 8 : 0)) }, native.Arguments.ToArray());
        if (fallback) Assert.Same(native.ResultA, await a.Work);
    }

    [Fact]
    public async Task TwoVendorsCacheMissEnumerationsAreInsideTheNativeCallAtOnce()
    {
        using var native = new Overlapping();
        using var presence = new Presence();
        var cache = new HidEnumerationCache(native, presence);
        var a = Start(cache, VendorA);
        var b = Start(cache, VendorB);
        try
        {
            // Each fake native call waits until BOTH vendors are inside it; with any
            // process-wide gate this would time out instead.
            Assert.True(native.BothEntered.Wait(Deadline));
        }
        finally { native.Release.Set(); await Drain(a); await Drain(b); }
        Assert.Equal(VendorA, Assert.Single(await a.Work).VendorId);
        Assert.Equal(VendorB, Assert.Single(await b.Work).VendorId);
        Assert.Equal(2, cache.NativeEnumerations);
        Assert.Single(cache.Enumerate(VendorA)); // Both lists were cached.
        Assert.Single(cache.Enumerate(VendorB));
        Assert.Equal(2, native.Calls);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task NativeErrorReleasesTheVendorLaneWithoutChangingCounterTiming(bool fallback)
    {
        using var native = new Native { FailFirstA = true };
        using var presence = new Presence { Snapshot = fallback ? null : PresentPaths() };
        var cache = new HidEnumerationCache(native, presence);
        var a = Start(cache, VendorA);
        Query? b = null;
        try
        {
            Assert.True(native.EnteredA.Wait(Deadline));
            b = Start(cache, VendorB);
            Assert.Single(await b.Work.WaitAsync(Deadline)); // Not held behind A.
            native.ReleaseA.Set();
            await Assert.ThrowsAsync<IOException>(async () => { await a.Work.WaitAsync(Deadline); });
            var retry = Start(cache, VendorA);
            Assert.Single(await retry.Work.WaitAsync(Deadline));
            Assert.Equal(3, native.Calls);
            Assert.Equal(2, native.MaximumActive);
            Assert.Equal(fallback ? 3 : 2, cache.NativeEnumerations);
            Assert.Equal(0, cache.CacheHits);
            Assert.Equal(0, cache.ShortRetries);
        }
        finally { native.ReleaseA.Set(); await Drain(a); await Drain(b); }
    }

    private static HashSet<string> PresentPaths() => new(StringComparer.Ordinal) { PathA, PathB };
    private static HidDeviceInfo Info(ushort vendor) => new([1, 2, 3], vendor, 1, null, 0, null, null, 1, 1, 0);
    private sealed record Query(Task<IReadOnlyList<HidDeviceInfo>> Work, Task<Thread> Worker);
    private static Query Start(HidEnumerationCache cache, ushort vendor, ushort product = 0)
    {
        var started = new TaskCompletionSource<Thread>(TaskCreationOptions.RunContinuationsAsynchronously);
        var work = Task.Factory.StartNew(() =>
        {
            started.SetResult(Thread.CurrentThread);
            return cache.Enumerate(vendor, product);
        }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
        return new(work, started.Task);
    }
    private static async Task AssertBlocked(Query query)
    {
        var worker = await query.Worker.WaitAsync(Deadline);
        // The dedicated worker has entered the synchronous public API. With the
        // first native read held, its only pending wait is a cache/native monitor.
        Assert.True(SpinWait.SpinUntil(() => query.Work.IsCompleted ||
            (worker.ThreadState & ThreadState.WaitSleepJoin) != 0, Deadline));
        Assert.False(query.Work.IsCompleted);
    }
    private static async Task Drain(Query? query)
    {
        if (query is null) return;
        try { await query.Work.WaitAsync(Deadline); }
        catch (IOException) { } // Expected in the failure case; all barrier releases still run.
    }

    private sealed class Snapshot(Func<IReadOnlySet<string>> paths) : IHidPresenceSource
    {
        public IReadOnlySet<string>? InterfacePaths() => paths();
    }

    /// <summary>Lists the devices present when the native call started (test_hidlist's fake).</summary>
    private sealed class Listing(Func<IReadOnlySet<string>> present) : IHidTransport
    {
        private int calls;
        public int Calls => Volatile.Read(ref calls);
        public Action? AfterList { get; set; }
        public IReadOnlyList<HidDeviceInfo> Enumerate(ushort vendorId = 0, ushort productId = 0)
        {
            Interlocked.Increment(ref calls);
            var seen = present().Select(path => new HidDeviceInfo(System.Text.Encoding.UTF8.GetBytes(path), vendorId, 1, null, 0, null, null, 1, 1, 0)).ToArray();
            AfterList?.Invoke();
            return seen;
        }
        public IHidDevice OpenPath(byte[] path) => throw new InvalidOperationException("No device access is allowed.");
    }

    private sealed class Presence : IHidPresenceSource, IDisposable
    {
        public IReadOnlySet<string>? Snapshot { get; set; } = PresentPaths();
        public readonly ManualResetEventSlim SecondRead = new();
        private int calls;
        public int Calls => Volatile.Read(ref calls);
        public IReadOnlySet<string>? InterfacePaths()
        {
            if (Interlocked.Increment(ref calls) == 2) SecondRead.Set();
            return Snapshot;
        }
        public void Dispose() => SecondRead.Dispose();
    }

    private sealed class Native : IHidTransport, IDisposable
    {
        public readonly ManualResetEventSlim EnteredA = new(), ReleaseA = new();
        public readonly ConcurrentQueue<(ushort Vendor, ushort Product)> Arguments = new();
        public readonly IReadOnlyList<HidDeviceInfo> ResultA = new[] { Info(VendorA) };
        public readonly IReadOnlyList<HidDeviceInfo> ResultB = new[] { Info(VendorB) };
        public bool FailFirstA { get; set; }
        private int calls, active, maximumActive, firstAFailed;
        public int Calls => Volatile.Read(ref calls);
        public int MaximumActive => Volatile.Read(ref maximumActive);
        public IReadOnlyList<HidDeviceInfo> Enumerate(ushort vendorId = 0, ushort productId = 0)
        {
            Interlocked.Increment(ref calls);
            Arguments.Enqueue((vendorId, productId));
            int count = Interlocked.Increment(ref active);
            int before;
            do { before = Volatile.Read(ref maximumActive); }
            while (count > before && Interlocked.CompareExchange(ref maximumActive, count, before) != before);
            try
            {
                if (vendorId == VendorA)
                {
                    EnteredA.Set();
                    if (!ReleaseA.Wait(Deadline + Deadline)) throw new TimeoutException("The test must release native A in finally.");
                    if (FailFirstA && Interlocked.Exchange(ref firstAFailed, 1) == 0) throw new IOException("scripted native enumeration failure");
                }
                return vendorId == VendorA ? ResultA : ResultB;
            }
            finally { Interlocked.Decrement(ref active); }
        }
        public IHidDevice OpenPath(byte[] path) => throw new InvalidOperationException("No device access is allowed.");
        public void Dispose() { ReleaseA.Set(); EnteredA.Dispose(); ReleaseA.Dispose(); }
    }

    /// <summary>Every call stays inside the fake native enumeration until two calls are inside at once.</summary>
    private sealed class Overlapping : IHidTransport, IDisposable
    {
        public readonly CountdownEvent Entered = new(2);
        public readonly ManualResetEventSlim BothEntered = new(), Release = new();
        private int calls;
        public int Calls => Volatile.Read(ref calls);
        public IReadOnlyList<HidDeviceInfo> Enumerate(ushort vendorId = 0, ushort productId = 0)
        {
            Interlocked.Increment(ref calls);
            if (Entered.Signal()) BothEntered.Set();
            if (!BothEntered.Wait(Deadline) || !Release.Wait(Deadline + Deadline))
                throw new TimeoutException("The other vendor's enumeration never ran alongside this one.");
            return new[] { Info(vendorId) };
        }
        public IHidDevice OpenPath(byte[] path) => throw new InvalidOperationException("No device access is allowed.");
        public void Dispose() { Release.Set(); Entered.Dispose(); BothEntered.Dispose(); Release.Dispose(); }
    }
}
