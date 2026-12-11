using System.Collections;
using System.Reflection;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Transport;

namespace HaloBattery.Tests;

public sealed class HidTopologyAllocationTests
{
    private const string PathA = @"\\?\hid#vid_1234&pid_0001#one";
    private const string PathB = @"\\?\hid#vid_1234&pid_0002#two";
    private const string Foreign = @"\\?\hid#vid_abcd&pid_0001#foreign";
    private const string Vendorless = @"\\?\bthledevice#dev_a1b2c3d4e5f6#{abcd}";

    [Fact]
    public void FreshNativeCallsReuseReadOnlySnapshotAndOriginalIterationOrder()
    {
        var reader = new NativeReader { Raw = Foreign.ToUpperInvariant() + "\0" + PathA + "\0\0" };
        var source = new CfgMgr32HidPresenceSource(reader);
        var first = source.InterfacePaths()!;
        var second = source.InterfacePaths()!;
        Assert.Same(first, second);
        Assert.Equal(2, reader.SizeCalls);
        Assert.Equal(2, reader.ListCalls);
        Assert.Equal(new[] { Foreign, PathA }, first.ToArray());
        if (first is ISet<string> writable)
            Assert.Throws<NotSupportedException>(() => writable.Add("mutation"));
        Assert.Equal(2, first.Count);
        Assert.True(reader.CleanWindows);
    }

    [Fact]
    public void ChangedNativeDataPublishesNewSnapshotWithoutChangingPreviousSnapshot()
    {
        var reader = new NativeReader { Raw = PathA + "\0\0" };
        var source = new CfgMgr32HidPresenceSource(reader);
        var before = source.InterfacePaths()!;
        reader.Raw = PathB + "\0\0";
        var after = source.InterfacePaths()!;
        Assert.NotSame(before, after);
        Assert.Contains(PathA, before);
        Assert.DoesNotContain(PathB, before);
        Assert.Contains(PathB, after);
        Assert.Same(after, source.InterfacePaths());
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void NativeFailureReturnsNullInsteadOfStaleSnapshotAndAllowsRecovery(int failure)
    {
        var reader = new NativeReader { Raw = PathA + "\0\0" };
        var source = new CfgMgr32HidPresenceSource(reader);
        var before = source.InterfacePaths();
        switch (failure)
        {
            case 0: reader.SizeResult = 1; break;
            case 1: reader.ListResult = 1; break;
            case 2: reader.SizeFailure = new DllNotFoundException(); break;
            case 3: reader.ListFailure = new EntryPointNotFoundException(); break;
        }
        Assert.Null(source.InterfacePaths());
        reader.SizeResult = reader.ListResult = 0;
        reader.SizeFailure = reader.ListFailure = null;
        Assert.Same(before, source.InterfacePaths());
    }

    [Fact]
    public void ScratchGrowsThenReusesCapacityAndClearsOnlyRequestedWindow()
    {
        var reader = new NativeReader { Raw = "abc\0", CaptureBuffers = true };
        var source = new CfgMgr32HidPresenceSource(reader);
        source.InterfacePaths();
        reader.Raw = "abcdefghijk\0";
        source.InterfacePaths();
        char[] grown = reader.Buffers[1].Buffer;
        grown[^1] = '!';
        reader.Raw = "z\0";
        var small = source.InterfacePaths()!;
        Assert.NotSame(reader.Buffers[0].Buffer, grown);
        Assert.Same(grown, reader.Buffers[2].Buffer);
        Assert.Equal(reader.Raw.Length + 1, reader.Buffers[2].Length);
        Assert.Equal('!', grown[^1]); // Capacity beyond size+1 is neither cleared nor parsed.
        Assert.Equal(new[] { "z" }, small.ToArray());
        Assert.True(reader.CleanWindows);
    }

    [Fact]
    public void BufferSmallRetriesAlwaysRequerySizeAndCanSucceedOnFourthAttempt()
    {
        var reader = new NativeReader { Raw = PathA + "\0\0", CaptureBuffers = true };
        reader.ListResults.Enqueue(0x1A);
        reader.ListResults.Enqueue(0x1A);
        reader.ListResults.Enqueue(0x1A);
        reader.Sizes.Enqueue(1);
        reader.Sizes.Enqueue(2);
        reader.Sizes.Enqueue(3);
        reader.Sizes.Enqueue((uint)reader.Raw.Length);
        var source = new CfgMgr32HidPresenceSource(reader);
        Assert.Contains(PathA, source.InterfacePaths()!);
        Assert.Equal(4, reader.SizeCalls);
        Assert.Equal(4, reader.ListCalls);
        Assert.Equal(new[] { 2, 3, 4, reader.Raw.Length + 1 }, reader.Buffers.Select(b => b.Length));
        Assert.True(reader.CleanWindows);
    }

    [Fact]
    public void ExhaustedBufferRetriesDoNotReturnStaleData()
    {
        var reader = new NativeReader { Raw = PathA + "\0\0" };
        var source = new CfgMgr32HidPresenceSource(reader);
        source.InterfacePaths();
        reader.ListResult = 0x1A;
        Assert.Null(source.InterfacePaths());
        Assert.Equal(5, reader.SizeCalls);
        Assert.Equal(5, reader.ListCalls);
    }

    [Fact]
    public void OversizeDoesNotGrowOrCallListAndUnsupportedReaderDoesNotCallNative()
    {
        var reader = new NativeReader();
        reader.Sizes.Enqueue(1_048_577);
        var source = new CfgMgr32HidPresenceSource(reader);
        Assert.Null(source.InterfacePaths());
        Assert.Equal(0, reader.ListCalls);
        reader.Available = false;
        Assert.Null(source.InterfacePaths());
        Assert.Equal(1, reader.SizeCalls);
    }

    [Fact]
    public void NativeSizeLimitRetainsAtMostOriginalMaximumPlusTerminator()
    {
        var reader = new NativeReader { CaptureBuffers = true };
        reader.Sizes.Enqueue(1_048_576);
        var source = new CfgMgr32HidPresenceSource(reader);
        Assert.Empty(source.InterfacePaths()!);
        Assert.Equal(1_048_577, Assert.Single(reader.Buffers).Buffer.Length);
    }

    [Fact]
    public void ConcurrentReadersSerializeScratchUseAndShareUnchangedSnapshot()
    {
        var reader = new NativeReader { Raw = PathA + "\0\0", PauseInList = true };
        var source = new CfgMgr32HidPresenceSource(reader);
        var results = new IReadOnlySet<string>?[24];
        Parallel.For(0, results.Length, i => results[i] = source.InterfacePaths());
        Assert.Equal(results.Length, reader.SizeCalls);
        Assert.Equal(results.Length, reader.ListCalls);
        Assert.Equal(1, reader.MaximumConcurrentLists);
        Assert.True(reader.CleanWindows);
        Assert.All(results, result => Assert.Same(results[0], result));
        Assert.Contains(PathA, results[0]!);
    }

    [Fact]
    public void UnchangedTopologyReusesOwnedSetAndAbsentEntryButChecksPresenceEveryTime()
    {
        var presence = new Presence { Snapshot = new HashSet<string>(StringComparer.Ordinal) { PathA } };
        var native = new Transport();
        var cache = new HidEnumerationCache(native, presence);
        Assert.Empty(cache.Enumerate(0xbeef));
        object paths = Field<object>(cache, "normalizedPaths");
        object entry = ((IDictionary)Field<object>(cache, "cache"))[(ushort)0xbeef]!;
        for (int i = 0; i < 10; i++) Assert.Empty(cache.Enumerate(0xbeef));
        Assert.Same(paths, Field<object>(cache, "normalizedPaths"));
        Assert.Same(entry, ((IDictionary)Field<object>(cache, "cache"))[(ushort)0xbeef]);
        Assert.Equal(11, presence.Calls);
        Assert.Equal(11, cache.AbsentSkips);
        Assert.Equal(0, native.Calls);
    }

    [Fact]
    public void InPlacePresenceMutationInvalidatesOnlyTheQueriedVendorsCachedEntries()
    {
        // hidlist.depends_on (#660): another vendor's device arriving keeps this vendor's list.
        var paths = new HashSet<string>(StringComparer.Ordinal) { PathA };
        var presence = new Presence { Snapshot = paths };
        var native = new Transport { Items = [Info()] };
        var cache = new HidEnumerationCache(native, presence);
        cache.Enumerate(0x1234);
        cache.Enumerate(0x1234);
        Assert.Equal(1, native.Calls);
        paths.Add(Foreign);
        cache.Enumerate(0x1234);
        Assert.Equal(1, native.Calls);
        paths.Add(PathB);
        cache.Enumerate(0x1234);
        Assert.Equal(2, native.Calls);
        paths.Remove(PathA);
        paths.Remove(PathB);
        Assert.Empty(cache.Enumerate(0x1234));
        Assert.Equal(2, native.Calls);
        paths.Add(PathA);
        cache.Enumerate(0x1234);
        Assert.Equal(3, native.Calls);
    }

    [Fact]
    public void CanonicallyEqualMixedCaseAndDuplicatePathsReuseOwnedTopology()
    {
        var presence = new Presence { Snapshot = new HashSet<string>(StringComparer.Ordinal) { PathA } };
        var cache = new HidEnumerationCache(new Transport(), presence);
        cache.Enumerate(0xbeef);
        object original = Field<object>(cache, "normalizedPaths");
        presence.Snapshot = new HashSet<string>(StringComparer.Ordinal) { PathA.ToUpperInvariant(), PathA };
        cache.Enumerate(0xbeef);
        Assert.Same(original, Field<object>(cache, "normalizedPaths"));
        Assert.Single(Field<HashSet<string>>(cache, "normalizedPaths"));
    }

    [Fact]
    public void UnicodeCaseUsesInvariantLowerThenOrdinalRatherThanOrdinalIgnoreCase()
    {
        var presence = new Presence { Snapshot = new HashSet<string>(StringComparer.Ordinal) { PathA + "\u03A3" } };
        var native = new Transport { Items = [Info()] };
        var cache = new HidEnumerationCache(native, presence);
        cache.Enumerate(0x1234);
        object first = Field<object>(cache, "normalizedPaths");
        presence.Snapshot = new HashSet<string>(StringComparer.Ordinal) { PathA + "\u03C3" };
        cache.Enumerate(0x1234);
        Assert.Same(first, Field<object>(cache, "normalizedPaths"));
        presence.Snapshot = new HashSet<string>(StringComparer.Ordinal) { PathA + "\u03C2" };
        cache.Enumerate(0x1234);
        Assert.NotSame(first, Field<object>(cache, "normalizedPaths"));
        Assert.Equal(2, native.Calls);
    }

    [Fact]
    public void VendorIndexCountsEachPathOnceAndPreservesShortRetryTimestampsAcrossChange()
    {
        var paths = new HashSet<string>(StringComparer.Ordinal) { PathA + "#vid_1234", PathB };
        var presence = new Presence { Snapshot = paths };
        var native = new Transport { Items = [Info()] };
        var clock = new Clock();
        var cache = new HidEnumerationCache(native, presence, clock);
        cache.Enumerate(0x1234); // First short native enumeration.
        cache.Enumerate(0x1234); // First short retry has no timestamp yet.
        Assert.Equal(2, native.Calls);
        Assert.Equal(1, cache.ShortRetries);
        clock.UnixSeconds = 5;
        paths.Add(Vendorless);
        cache.Enumerate(0x1234); // A path naming no vendor may be this vendor's: refresh it (#660).
        cache.Enumerate(0x1234); // The earlier short timestamp must still suppress another retry.
        Assert.Equal(3, native.Calls);
        Assert.Equal(1, cache.ShortRetries);
        clock.UnixSeconds = 30;
        cache.Enumerate(0x1234);
        Assert.Equal(4, native.Calls);
        Assert.Equal(2, cache.ShortRetries);
        Assert.Equal(2, Field<Dictionary<ushort, int>>(cache, "vendorCounts")[0x1234]);
    }

    [Fact]
    public void ReturnedPathClonesAndProductFilteringDoNotPoisonWholeVendorCache()
    {
        var one = Info();
        var two = Info() with { ProductId = 2, Path = [4, 5, 6] };
        var native = new Transport { Items = [one, two] };
        var presence = new Presence { Snapshot = new HashSet<string> { PathA, PathB } };
        var cache = new HidEnumerationCache(native, presence);
        var first = Assert.Single(cache.Enumerate(0x1234, 1));
        first.Path[0] = 99;
        one.Path[0] = 88;
        var all = cache.Enumerate(0x1234);
        Assert.Equal(1, all[0].Path[0]);
        Assert.Equal(2, all.Count);
        Assert.Equal(1, native.Calls);
        Assert.Equal((ushort)0, native.LastProduct);
        Assert.Equal((ushort)0x1234, native.LastVendor);
    }

    [Fact]
    public void NullPresenceUsesExactNativeFallbackAndThenRecoversCachedState()
    {
        var presence = new Presence { Snapshot = new HashSet<string> { PathA } };
        var native = new Transport { Items = [Info()] };
        var cache = new HidEnumerationCache(native, presence);
        cache.Enumerate(0x1234);
        presence.Snapshot = null;
        Assert.Same(native.Items, cache.Enumerate(0x1234, 7));
        Assert.Equal((ushort)7, native.LastProduct);
        presence.Snapshot = new HashSet<string> { PathA };
        Assert.Single(cache.Enumerate(0x1234));
        Assert.Equal(2, native.Calls);
        Assert.Equal(2, cache.NativeEnumerations);
        Assert.Equal(1, cache.CacheHits);
    }

    [Fact]
    public void TopologyAbaWithAnotherQueriedVendorPreservesNativeEnumerationAndCacheHitCounts()
    {
        var presence = new Presence { Snapshot = new HashSet<string> { PathA } };
        var native = new Transport { Items = [Info()] };
        var cache = new HidEnumerationCache(native, presence);
        var first = Assert.Single(cache.Enumerate(0x1234));
        presence.Snapshot = new HashSet<string> { PathA, Foreign };
        native.Items = [Info() with { VendorId = 0xabcd, Path = [4, 5, 6] }];
        Assert.Single(cache.Enumerate(0xabcd));
        presence.Snapshot = new HashSet<string> { PathA };
        native.Items = [];
        var returned = Assert.Single(cache.Enumerate(0x1234));
        Assert.Equal(first.Path, returned.Path);
        Assert.NotSame(first.Path, returned.Path);
        Assert.Equal(2, native.Calls);
        Assert.Equal(2, cache.NativeEnumerations);
        Assert.Equal(1, cache.CacheHits);
        Assert.Equal(0, cache.ShortRetries);
        Assert.Equal(0, cache.AbsentSkips);
    }

    [Fact]
    public void AbsentEntryTracksChangedTopologyAndReusesEntryForUnchangedSnapshot()
    {
        var presence = new Presence { Snapshot = new HashSet<string> { PathA } };
        var cache = new HidEnumerationCache(new Transport(), presence);
        cache.Enumerate(0xbeef);
        var entries = (IDictionary)Field<object>(cache, "cache");
        object first = entries[(ushort)0xbeef]!;
        presence.Snapshot = new HashSet<string> { PathA, Foreign };
        cache.Enumerate(0xbeef);
        object changed = entries[(ushort)0xbeef]!;
        Assert.NotSame(first, changed);
        cache.Enumerate(0xbeef);
        Assert.Same(changed, entries[(ushort)0xbeef]);
        Assert.Equal(3, cache.AbsentSkips);
        Assert.Equal(0, cache.NativeEnumerations);
    }

    [Fact]
    public void AllVendorQueryUsesGlobalPathCountAndKeepsProductFilteringSeparate()
    {
        var presence = new Presence { Snapshot = new HashSet<string> { PathA, Foreign } };
        var native = new Transport { Items = [Info(), Info() with { VendorId = 0xabcd, ProductId = 2 }] };
        var cache = new HidEnumerationCache(native, presence);
        Assert.Single(cache.Enumerate(0, 2));
        Assert.Equal(2, cache.Enumerate().Count);
        Assert.Equal((ushort)0, native.LastVendor);
        Assert.Equal((ushort)0, native.LastProduct);
        Assert.Equal(1, cache.NativeEnumerations);
        Assert.Equal(1, cache.CacheHits);
        Assert.Equal(0, cache.ShortRetries);
        Assert.Equal(0, cache.AbsentSkips);
    }

    [Fact]
    public void AllVendorShortResultStaysCachedPastTheShortRetryWindow()
    {
        // HidBatteryProvider enumerates vid 0 on every poll. One interface hidapi cannot
        // open must not turn every poll after 30 s into a native enumeration that opens
        // every HID device on the PC; only a topology change re-reads the global list.
        var presence = new Presence { Snapshot = new HashSet<string> { PathA, Foreign } };
        var native = new Transport { Items = [Info()] };
        var clock = new Clock();
        var cache = new HidEnumerationCache(native, presence, clock);
        cache.Enumerate();
        cache.Enumerate();
        clock.UnixSeconds = 30;
        cache.Enumerate();
        clock.UnixSeconds = 3600;
        cache.Enumerate();
        Assert.Equal(1, native.Calls);
        Assert.Equal(1, cache.NativeEnumerations);
        Assert.Equal(3, cache.CacheHits);
        Assert.Equal(0, cache.ShortRetries);
        presence.Snapshot = new HashSet<string> { PathA, PathB, Foreign };
        cache.Enumerate();
        Assert.Equal(2, native.Calls);
        Assert.Equal(0, cache.ShortRetries);
        Assert.Equal(0, cache.AbsentSkips);
    }

    [Fact]
    public void VendorShortResultStillRetriesAtTheThirtySecondBoundary()
    {
        var presence = new Presence { Snapshot = new HashSet<string> { PathA, PathB, Foreign } };
        var native = new Transport { Items = [Info()] };
        var clock = new Clock();
        var cache = new HidEnumerationCache(native, presence, clock);
        cache.Enumerate(0x1234);
        cache.Enumerate(0x1234); // first short retry: no timestamp yet
        clock.UnixSeconds = 29.999;
        cache.Enumerate(0x1234);
        Assert.Equal(2, native.Calls);
        Assert.Equal(1, cache.CacheHits);
        Assert.Equal(1, cache.ShortRetries);
        clock.UnixSeconds = 30;
        cache.Enumerate(0x1234);
        Assert.Equal(3, native.Calls);
        Assert.Equal(2, cache.ShortRetries);
    }

    [Fact]
    public void WarmFreshNativeAbsentQueriesStayWithinSmallSynchronousAllocationBudget()
    {
        var reader = new NativeReader { Raw = PathA + "\0" + PathB + "\0" + Foreign + "\0\0" };
        var source = new CfgMgr32HidPresenceSource(reader);
        var native = new Transport();
        var cache = new HidEnumerationCache(native, source);
        for (int i = 0; i < 100; i++) cache.Enumerate(0xbeef);
        int beforeCalls = reader.ListCalls;
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 1_000; i++) cache.Enumerate(0xbeef);
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(1_000, reader.ListCalls - beforeCalls);
        Assert.Equal(reader.ListCalls, reader.SizeCalls);
        Assert.True(allocated < 128 * 1024, $"Warm fresh-presence queries allocated {allocated} bytes.");
        Assert.Equal(0, native.Calls);
        Assert.True(reader.CleanWindows);
    }

    private static HidDeviceInfo Info() => new([1, 2, 3], 0x1234, 1, null, 0, null, null, 1, 1, 0);
    private static T Field<T>(object instance, string name) =>
        (T)instance.GetType().GetField(name, BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(instance)!;

    private sealed class Clock : IClock
    {
        public double UnixSeconds { get; set; }
    }

    private sealed class Presence : IHidPresenceSource
    {
        public IReadOnlySet<string>? Snapshot { get; set; }
        public int Calls { get; private set; }
        public IReadOnlySet<string>? InterfacePaths() { Calls++; return Snapshot; }
    }

    private sealed class Transport : IHidTransport
    {
        public IReadOnlyList<HidDeviceInfo> Items { get; set; } = [];
        public int Calls { get; private set; }
        public ushort LastVendor { get; private set; }
        public ushort LastProduct { get; private set; }
        public IReadOnlyList<HidDeviceInfo> Enumerate(ushort vendorId = 0, ushort productId = 0)
        { Calls++; LastVendor = vendorId; LastProduct = productId; return Items; }
        public IHidDevice OpenPath(byte[] path) => throw new InvalidOperationException("No device access is allowed.");
    }

    private sealed class NativeReader : ICfgMgr32HidInterfaceReader
    {
        public bool Available { get; set; } = true;
        public string Raw { get; set; } = "\0\0";
        public uint SizeResult { get; set; }
        public uint ListResult { get; set; }
        public Exception? SizeFailure { get; set; }
        public Exception? ListFailure { get; set; }
        public Queue<uint> Sizes { get; } = new();
        public Queue<uint> ListResults { get; } = new();
        public bool CaptureBuffers { get; set; }
        public bool PauseInList { get; set; }
        public bool CleanWindows { get; private set; } = true;
        public List<(char[] Buffer, int Length)> Buffers { get; } = new();
        public int SizeCalls { get; private set; }
        public int ListCalls { get; private set; }
        public int MaximumConcurrentLists { get; private set; }
        private int activeLists;
        public uint GetSize(out uint length)
        {
            SizeCalls++;
            if (SizeFailure is not null) throw SizeFailure;
            length = Sizes.Count > 0 ? Sizes.Dequeue() : (uint)Raw.Length;
            return SizeResult;
        }
        public uint GetList(char[] buffer, int length)
        {
            ListCalls++;
            int active = Interlocked.Increment(ref activeLists);
            MaximumConcurrentLists = Math.Max(MaximumConcurrentLists, active);
            try
            {
                if (ListFailure is not null) throw ListFailure;
                if (PauseInList) Thread.Sleep(2);
                if (CaptureBuffers) Buffers.Add((buffer, length));
                for (int i = 0; i < length; i++) if (buffer[i] != '\0') CleanWindows = false;
                Raw.AsSpan(0, Math.Min(Raw.Length, length)).CopyTo(buffer);
                return ListResults.Count > 0 ? ListResults.Dequeue() : ListResult;
            }
            finally { Interlocked.Decrement(ref activeLists); }
        }
    }
}
