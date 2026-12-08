using System.Collections.ObjectModel;
using System.Globalization;
using System.Runtime.CompilerServices;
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
    // native/hidapi/pinned-artifact.json: upstream d6b2a974608dec3b76fb1e36c189f22b9cf3650c.
    // Patched windows/hid.c:355,394,843: hid_enumerate calls hid_init, which writes
    // last_global_error_str even after initialization. Keep whole native calls serial,
    // including unavailable-presence fallbacks, without holding metadata during I/O.
    private static readonly object nativeEnumerationGate = new();
    private readonly Dictionary<ushort, object> vendorLanes = new();
    private readonly Dictionary<ushort, Entry> cache = new();
    private readonly Dictionary<ushort, double> shortAt = new();
    // Owned, normalized sets are never mutated after publication to cache entries.
    private HashSet<string>? normalizedPaths;
    private Dictionary<ushort, int> vendorCounts = new();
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

    public IReadOnlyList<HidDeviceInfo> Enumerate(ushort vendorId = 0, ushort productId = 0)
    {
        // One persistent lane per queried VID (including zero), never one lease per call.
        object vendorLane = VendorLane(vendorId);
        long vendorWait = QaTimingProbe.Begin(QaTimingStage.HidVendorLaneWait);
        lock (vendorLane)
        {
            QaTimingProbe.End(QaTimingStage.HidVendorLaneWait, vendorWait);
            HashSet<string>? paths = null;
            HidDeviceInfo[]? cachedDevices = null;
            bool fallback;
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
                        paths = NormalizeTopology(observed);
                        if (vendorId != 0 && !vendorCounts.ContainsKey(vendorId))
                        {
                            if (!cache.TryGetValue(vendorId, out var absent) || !ReferenceEquals(absent.Paths, paths) || absent.Devices.Length != 0)
                                cache[vendorId] = new(paths, []);
                            AbsentSkips++;
                            return [];
                        }
                        if (cache.TryGetValue(vendorId, out var hit) && (ReferenceEquals(hit.Paths, paths) || hit.Paths.SetEquals(paths)))
                        {
                            // Global queries count all interfaces; vendor queries count
                            // each matching path once, preserving the original short retry.
                            int expected = vendorId == 0 ? paths.Count : vendorCounts.GetValueOrDefault(vendorId);
                            bool shortResult = hit.Devices.Length < expected;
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
            lock (gate)
            {
                NativeEnumerations++;
                // Another VID may have observed a newer topology during native I/O.
                // This entry belongs to the immutable snapshot captured for this read.
                cache[vendorId] = new(paths!, devices);
            }
            return Filter(devices, productId);
        }
    }

    private object VendorLane(ushort vendorId)
    {
        lock (gate)
        {
            if (!vendorLanes.TryGetValue(vendorId, out var lane)) vendorLanes[vendorId] = lane = new object();
            return lane;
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
        // Retain per-VID entries and short-retry timestamps: A -> B -> A can reuse A's unchanged devices.
        return paths;
    }

    private static HidDeviceInfo Clone(HidDeviceInfo device) => device with { Path = device.Path.ToArray() };
    private static HidDeviceInfo[] Filter(HidDeviceInfo[] devices, ushort productId) => devices.Where(device => productId == 0 || device.ProductId == productId).Select(Clone).ToArray();
    public IHidDevice OpenPath(byte[] path) => inner.OpenPath(path);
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
