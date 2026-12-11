using System.Collections.ObjectModel;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Diagnostics;

[assembly: InternalsVisibleTo("HaloBattery.Tests")]

namespace HaloBattery.Core.Transport;

public interface IHidPresenceSource
{
    // null means enumeration is unavailable; an empty set is an authoritative absence.
    IReadOnlySet<string>? InterfacePaths();
}

/// <summary>hidlist.py: notice topology changes without opening HID handles. One shared cache per host.</summary>
public sealed class HidEnumerationCache(IHidTransport? inner = null, IHidPresenceSource? presence = null, IClock? clock = null) : IHidTransport, IHidPresenceSource
{
    private readonly IHidTransport inner = inner ?? new HidApiNative();
    private readonly IHidPresenceSource presence = presence ?? new CfgMgr32HidPresenceSource();
    private readonly IClock clock = clock ?? new SystemClock();
    private readonly object gate = new();
    private readonly object presenceGate = new();
    // Every native hid_enumerate runs alone, process-wide, including the unavailable-presence
    // fallback; the cache gate is never held meanwhile. This is deliberately stricter than
    // hidlist.py, which calls hid.enumerate outside its lock.
    //
    // Why the whole call and not just an error read: in the pinned hidapi
    // (native/hidapi/pinned-artifact.json, upstream d6b2a974608dec3b76fb1e36c189f22b9cf3650c,
    // windows/hid.c) hid_enumerate writes the process-global last_global_error_str from
    // INSIDE the native call - hid_init() at entry does free() + NULL on it, and
    // the call ends with free() + _wcsdup() of "No HID devices ... found" whenever nothing
    // matched - and hid_init also races on hidapi_initialized/lookup_functions
    // on first use. Two overlapping hid_enumerate calls can therefore free the same string
    // twice (heap corruption). No managed-side critical section smaller than the native call
    // can prevent that, and the pinned DLL must not be changed here, so cache-miss
    // enumerations of different vendors cannot safely run in parallel.
    //
    // What does run in parallel: cache hits, absent-vendor skips and presence reads never
    // take this gate, so a slow enumeration (a device Windows is still setting up, #660)
    // holds back only other cache MISSES, not other vendors' cached lists.
    //
    // Not covered by this gate: hid_open_path also calls hid_init and writes the
    // same global on failure, and HidApiNative.OpenPath reads hid_error(NULL) afterwards.
    // Opens go straight to the inner transport, so an open can still race an enumeration
    // or another open on that string. Closing that requires one hidapi-global gate in the
    // native boundary shared by every caller, which would also make opens wait behind a
    // slow enumeration; it is left as a separate decision.
    private static readonly object nativeEnumerationGate = new();
    private readonly Dictionary<ushort, Entry> cache = new();
    private readonly Dictionary<ushort, double> shortAt = new();
    // hidlist.py _cache_ticket / _inflight (#718): the ticket of the snapshot in the cache,
    // and the newest native enumeration still running for each vendor.
    private readonly Dictionary<ushort, long> cacheTickets = new();
    private readonly Dictionary<ushort, Refresh> inflight = new();
    private long tickets;
    // Owned, normalized sets are never mutated after publication to cache entries.
    private HashSet<string>? normalizedPaths;
    private Dictionary<ushort, int> vendorCounts = new();
    // DependsOn(normalizedPaths, vid), computed once per published topology.
    private Dictionary<ushort, HashSet<string>> dependencyKeys = new();
    private sealed record Entry(HashSet<string> Paths, HidDeviceInfo[] Devices);
    public const double ShortRetrySeconds = 30;
    public int NativeEnumerations { get; private set; }
    public int CacheHits { get; private set; }
    public int AbsentSkips { get; private set; }
    public int ShortRetries { get; private set; }

    public static IReadOnlySet<ushort> PathVendors(string path) => Regex.Matches(path.ToLowerInvariant(), @"vid[_&]([0-9a-f]{4,8})")
        .Select(match => ushort.Parse(match.Groups[1].Value[^4..], NumberStyles.HexNumber, CultureInfo.InvariantCulture)).ToHashSet();
    public static string[] PathsFor(IEnumerable<string> paths, ushort vendorId) => paths.Where(path => PathVendors(path).Contains(vendorId)).ToArray();
    public static bool VendorPresent(IEnumerable<string> paths, ushort vendorId) => paths.Any(path => PathVendors(path).Contains(vendorId));

    /// <summary>hidlist.depends_on (#660): the interfaces a cached Enumerate(vid) result depends
    /// on - the vendor's own, plus any whose path names no vendor (a Bluetooth LE HID path could
    /// belong to anyone). For vid 0 (every device), all of them. A device of another vendor
    /// arriving or leaving therefore keeps this vendor's list cached, so its reader never makes
    /// the slow native call that opens every HID device on the PC.</summary>
    public static HashSet<string> DependsOn(IEnumerable<string> paths, ushort vendorId) => vendorId == 0
        ? paths.ToHashSet(StringComparer.Ordinal)
        : paths.Where(path => PathVendors(path) is var vendors && (vendors.Count == 0 || vendors.Contains(vendorId))).ToHashSet(StringComparer.Ordinal);

    /// <summary>hidlist.enumerate: the native list re-read only when this vendor's interfaces
    /// change (#660). Two readers of one vendor can miss at once (#718): a reader asking for
    /// the same devices while that list is being read waits for the running call (and gets
    /// its error, which is not cached) instead of starting another; a reader that sees
    /// different devices starts its own. Each call takes a ticket before it reads the device
    /// paths, and only a newer ticket replaces the cached list, so an older call that returns
    /// last cannot put back an out-of-date list. Cache hits and absent vendors never wait on a
    /// native call; cache misses, of any vendor, run their native enumeration one at a time
    /// (see nativeEnumerationGate).</summary>
    public IReadOnlyList<HidDeviceInfo> Enumerate(ushort vendorId = 0, ushort productId = 0)
    {
        long ticket = Interlocked.Increment(ref tickets);
        HashSet<string>? key = null;
        HidDeviceInfo[]? cachedDevices = null;
        Refresh? running = null;
        bool fallback, joined = false;
        // An injected source may mutate its snapshot in place. Keep its fresh read
        // and normalization together, but never hold metadata while entering it.
        long presenceWait = QaTimingProbe.Begin(QaTimingStage.HidPresenceGateWait);
        lock (presenceGate)
        {
            QaTimingProbe.End(QaTimingStage.HidPresenceGateWait, presenceWait);
            IReadOnlySet<string>? observed;
            long presenceRead = QaTimingProbe.Begin(QaTimingStage.HidPresenceRead);
            try { observed = presence.InterfacePaths(); }
            finally { QaTimingProbe.End(QaTimingStage.HidPresenceRead, presenceRead); }
            lock (gate)
            {
                if (observed is null)
                {
                    fallback = true;
                    NativeEnumerations++;
                }
                else
                {
                    fallback = false;
                    var paths = NormalizeTopology(observed);
                    key = DependencyKey(paths, vendorId);
                    if (vendorId != 0 && !vendorCounts.ContainsKey(vendorId))
                    {
                        StoreLocked(vendorId, key, [], ticket);
                        AbsentSkips++;
                        return [];
                    }
                    if (cache.TryGetValue(vendorId, out var hit) && (ReferenceEquals(hit.Paths, key) || hit.Paths.SetEquals(key)))
                    {
                        // A short result means hidapi could not open one of the vendor's
                        // collections; vendor queries count each matching path once and
                        // re-read a short list at most every ShortRetrySeconds.
                        // A global query (vid 0) never short-retries: some interface on a PC
                        // is routinely unopenable, so counting every interface would make
                        // each hid_battery poll (HidBatteryProvider enumerates vid 0 every
                        // poll) a full native enumeration that opens every HID device,
                        // every 30 s, forever. A topology change still re-reads it. This is
                        // what hidlist.py does in effect (paths_for(paths, 0) counts only
                        // vid_0000 paths), stated explicitly here.
                        bool shortResult = vendorId != 0 && hit.Devices.Length < vendorCounts.GetValueOrDefault(vendorId);
                        if (!shortResult || shortAt.TryGetValue(vendorId, out double last) && clock.UnixSeconds - last < ShortRetrySeconds)
                        {
                            CacheHits++;
                            cachedDevices = hit.Devices;
                        }
                        else
                        {
                            shortAt[vendorId] = clock.UnixSeconds;
                            ShortRetries++;
                        }
                    }
                    if (cachedDevices is null)
                    {
                        joined = inflight.TryGetValue(vendorId, out running) && (ReferenceEquals(running.Key, key) || running.Key.SetEquals(key));
                        if (!joined) inflight[vendorId] = running = new Refresh(key, ticket);
                    }
                }
            }
        }
        if (fallback)
        {
            // Preserve the exact native fallback result, arguments and counter timing.
            long nativeWait = QaTimingProbe.Begin(QaTimingStage.HidNativeGateWait);
            lock (nativeEnumerationGate)
            {
                QaTimingProbe.End(QaTimingStage.HidNativeGateWait, nativeWait);
                long nativeRead = QaTimingProbe.Begin(QaTimingStage.HidNativeRead);
                try { return inner.Enumerate(vendorId, productId); }
                finally { QaTimingProbe.End(QaTimingStage.HidNativeRead, nativeRead); }
            }
        }
        if (cachedDevices is not null) return Filter(cachedDevices, productId);
        if (joined)
        {
            // The same devices are being read right now: wait for that call.
            long joinWait = QaTimingProbe.Begin(QaTimingStage.HidVendorLaneWait);
            try { return Filter(running!.Wait(), productId); }
            finally { QaTimingProbe.End(QaTimingStage.HidVendorLaneWait, joinWait); }
        }

        // Outside the cache gate: a call held up by a device Windows is still setting up
        // must not keep the other vendors from their cached lists meanwhile (#660). Other
        // vendors' cache misses do wait here; see nativeEnumerationGate for why.
        try
        {
            HidDeviceInfo[] devices;
            long enumerateWait = QaTimingProbe.Begin(QaTimingStage.HidNativeGateWait);
            lock (nativeEnumerationGate)
            {
                QaTimingProbe.End(QaTimingStage.HidNativeGateWait, enumerateWait);
                long nativeRead = QaTimingProbe.Begin(QaTimingStage.HidNativeRead);
                // Preserve cloning under the existing native gate; this duration includes that clone.
                try { devices = inner.Enumerate(vendorId, 0).Select(Clone).ToArray(); }
                finally { QaTimingProbe.End(QaTimingStage.HidNativeRead, nativeRead); }
            }
            running!.Result = devices;
            lock (gate)
            {
                NativeEnumerations++;
                StoreLocked(vendorId, key!, devices, running.Ticket);
            }
            return Filter(devices, productId);
        }
        catch (Exception error)
        {
            running!.Error = ExceptionDispatchInfo.Capture(error);
            throw;
        }
        finally
        {
            lock (gate)
            {
                if (inflight.TryGetValue(vendorId, out var current) && ReferenceEquals(current, running)) inflight.Remove(vendorId);
            }
            running!.Complete();
        }
    }

    /// <summary>hidlist._store_locked (#718): only a newer ticket replaces the cached list.</summary>
    internal void Store(ushort vendorId, IEnumerable<string> key, IReadOnlyList<HidDeviceInfo> devices, long ticket)
    {
        lock (gate) StoreLocked(vendorId, key.ToHashSet(StringComparer.Ordinal), devices.Select(Clone).ToArray(), ticket);
    }

    private void StoreLocked(ushort vendorId, HashSet<string> key, HidDeviceInfo[] devices, long ticket)
    {
        if (ticket <= cacheTickets.GetValueOrDefault(vendorId)) return;
        cacheTickets[vendorId] = ticket;
        // An unchanged absent entry is reused, so warm absent queries allocate nothing.
        if (devices.Length == 0 && cache.TryGetValue(vendorId, out var absent) && ReferenceEquals(absent.Paths, key) && absent.Devices.Length == 0) return;
        cache[vendorId] = new(key, devices);
    }

    private HashSet<string> DependencyKey(HashSet<string> paths, ushort vendorId)
    {
        if (vendorId == 0) return paths;
        if (!dependencyKeys.TryGetValue(vendorId, out var key)) dependencyKeys[vendorId] = key = DependsOn(paths, vendorId);
        return key;
    }

    /// <summary>hidlist._Refresh: one native enumeration in flight, for the devices in Key.</summary>
    private sealed class Refresh(HashSet<string> key, long ticket)
    {
        private readonly object signal = new();
        private bool done;
        public HashSet<string> Key { get; } = key;
        public long Ticket { get; } = ticket;
        public HidDeviceInfo[] Result { get; set; } = [];
        public ExceptionDispatchInfo? Error { get; set; }
        public void Complete()
        {
            lock (signal) { done = true; Monitor.PulseAll(signal); }
        }
        public HidDeviceInfo[] Wait()
        {
            lock (signal) { while (!done) Monitor.Wait(signal); }
            Error?.Throw();
            return Result;
        }
    }

    private HashSet<string> NormalizeTopology(IReadOnlySet<string> observed)
    {
        // Do not trust source identity: injected sources may mutate a set in place.
        // Ordinal membership avoids allocating strings for an already-normalized snapshot.
        if (normalizedPaths is { } current && observed.Count == current.Count)
        {
            bool same = true;
            foreach (string path in observed)
                if (!current.Contains(path)) { same = false; break; }
            if (same) return current;
        }
        var paths = observed.Select(path => path.ToLowerInvariant()).ToHashSet(StringComparer.Ordinal);
        if (normalizedPaths is not null && normalizedPaths.SetEquals(paths)) return normalizedPaths;

        var counts = new Dictionary<ushort, int>();
        foreach (string path in paths)
            foreach (ushort vendor in PathVendors(path))
                counts[vendor] = counts.GetValueOrDefault(vendor) + 1;
        normalizedPaths = paths;
        vendorCounts = counts;
        dependencyKeys = new();
        // Retain per-VID entries and short-retry timestamps: A -> B -> A can reuse A's unchanged devices.
        return paths;
    }

    private static HidDeviceInfo Clone(HidDeviceInfo device) => device with { Path = device.Path.ToArray() };
    private static HidDeviceInfo[] Filter(HidDeviceInfo[] devices, ushort productId) => devices.Where(device => productId == 0 || device.ProductId == productId).Select(Clone).ToArray();
    public IHidDevice OpenPath(byte[] path) => inner.OpenPath(path);
    public IHidOutputReportChannel? OpenOutputReportChannel(byte[] path) => inner.OpenOutputReportChannel(path);
    public IReadOnlySet<string>? InterfacePaths()
    {
        lock (presenceGate) return presence.InterfacePaths();
    }
}

// Keep the native boundary injectable without replacing its fresh-read/retry policy.
internal interface ICfgMgr32HidInterfaceReader
{
    bool Available { get; }
    uint GetSize(out uint length);
    uint GetList(char[] buffer, int length);
}

/// <summary>Documented cfgmgr32 present interface list; never opens a HID collection.</summary>
public sealed unsafe partial class CfgMgr32HidPresenceSource : IHidPresenceSource
{
    private static readonly Guid HidGuid = new("4D1E55B2-F16F-11CF-88CB-001111000030");
    private readonly object gate = new();
    private readonly ICfgMgr32HidInterfaceReader reader;
    private char[] buffer = [];
    private string? rawSnapshot;
    private IReadOnlySet<string>? pathsSnapshot;

    public CfgMgr32HidPresenceSource() : this(new NativeReader()) { }
    internal CfgMgr32HidPresenceSource(ICfgMgr32HidInterfaceReader reader) =>
        this.reader = reader ?? throw new ArgumentNullException(nameof(reader));

    public IReadOnlySet<string>? InterfacePaths()
    {
        lock (gate)
        {
            if (!reader.Available) return null;
            try
            {
                for (int attempt = 0; attempt < 4; attempt++)
                {
                    if (reader.GetSize(out uint size) != 0 || size > 1_048_576) return null;
                    int length = checked((int)size + 1);
                    if (buffer.Length < length) buffer = new char[length];
                    // Match a fresh zero-initialized array, including the extra terminator.
                    // Pass only the requested window even when a larger scratch buffer is retained.
                    buffer.AsSpan(0, length).Clear();
                    uint result = reader.GetList(buffer, length);
                    if (result == 0x1A) continue;
                    if (result != 0) return null;
                    var raw = buffer.AsSpan(0, length);
                    if (rawSnapshot is not null && raw.SequenceEqual(rawSnapshot.AsSpan())) return pathsSnapshot;
                    string text = new(buffer, 0, length);
                    var paths = new ReadOnlySet<string>(text.Split('\0', StringSplitOptions.RemoveEmptyEntries)
                        .Select(path => path.ToLowerInvariant()).ToHashSet(StringComparer.Ordinal));
                    rawSnapshot = text;
                    pathsSnapshot = paths;
                    return paths;
                }
            }
            catch (DllNotFoundException) { }
            catch (EntryPointNotFoundException) { }
            return null;
        }
    }

    private sealed class NativeReader : ICfgMgr32HidInterfaceReader
    {
        public bool Available => OperatingSystem.IsWindows();
        public uint GetSize(out uint length)
        {
            Guid guid = HidGuid;
            return CfgMgr32HidPresenceSource.GetSize(out length, &guid, null, 0);
        }
        public uint GetList(char[] buffer, int length)
        {
            Guid guid = HidGuid;
            fixed (char* pointer = buffer)
                return CfgMgr32HidPresenceSource.GetList(&guid, null, pointer, (uint)length, 0);
        }
    }

    [LibraryImport("cfgmgr32.dll", EntryPoint = "CM_Get_Device_Interface_List_SizeW")]
    private static partial uint GetSize(out uint length, Guid* interfaceClass, char* deviceId, uint flags);
    [LibraryImport("cfgmgr32.dll", EntryPoint = "CM_Get_Device_Interface_ListW")]
    private static partial uint GetList(Guid* interfaceClass, char* deviceId, char* buffer, uint bufferLength, uint flags);
}
