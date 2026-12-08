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
    public async Task SameVendorSingleFlightRereadsPresenceThenUsesCommittedClonedResult()
    {
        using var native = new Native();
        using var presence = new Presence();
        var cache = new HidEnumerationCache(native, presence);
        var first = Start(cache, VendorA);
        Query? second = null;
        try
        {
            Assert.True(native.EnteredA.Wait(Deadline));
            second = Start(cache, VendorA);
            await AssertBlocked(second);
            Assert.Equal(1, presence.Calls); // The second fresh read starts after the VID lane.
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
        Assert.Equal(1, cache.CacheHits);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DifferentVendorNativeCallsRemainSerializedIncludingNullFallback(bool fallback)
    {
        using var native = new Native();
        using var presence = new Presence { Snapshot = fallback ? null : PresentPaths() };
        var cache = new HidEnumerationCache(native, presence);
        var a = Start(cache, VendorA, 7);
        Query? b = null;
        try
        {
            Assert.True(native.EnteredA.Wait(Deadline));
            b = Start(cache, VendorB, 8);
            Assert.True(presence.SecondRead.Wait(Deadline));
            await AssertBlocked(b);
            Assert.Equal(1, native.Calls);
            Assert.Equal(1, native.MaximumActive);
            Assert.Equal(fallback ? 2 : 0, cache.NativeEnumerations);
        }
        finally { native.ReleaseA.Set(); await Drain(a); await Drain(b); }
        await a.Work;
        await b!.Work;
        Assert.Equal(2, native.Calls);
        Assert.Equal(1, native.MaximumActive);
        Assert.Equal(2, cache.NativeEnumerations);
        Assert.Equal(new[] { (VendorA, (ushort)(fallback ? 7 : 0)), (VendorB, (ushort)(fallback ? 8 : 0)) }, native.Arguments.ToArray());
        if (fallback)
        {
            Assert.Same(native.ResultA, await a.Work);
            Assert.Same(native.ResultB, await b.Work);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task NativeErrorReleasesVendorAndGlobalGatesWithoutChangingCounterTiming(bool fallback)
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
            Assert.True(presence.SecondRead.Wait(Deadline));
            await AssertBlocked(b);
            native.ReleaseA.Set();
            await Assert.ThrowsAsync<IOException>(async () => { await a.Work.WaitAsync(Deadline); });
            Assert.Single(await b.Work.WaitAsync(Deadline));
            var retry = Start(cache, VendorA);
            Assert.Single(await retry.Work.WaitAsync(Deadline));
            Assert.Equal(3, native.Calls);
            Assert.Equal(1, native.MaximumActive);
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
}
