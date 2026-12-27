using System.Diagnostics;
using System.Security.Cryptography;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers.Generic;
using HaloBattery.Core.Transport;

namespace HaloBattery.Core.Providers.Vendors;

public sealed record EweadnYdxReadResult(bool Deferred = false, (int? Level, bool Charging, bool Online, bool ChargingKnown)? Reading = null);
public sealed record EweadnYdxSnapshot(int Cursor, IReadOnlyDictionary<string, DeviceStatus> Last);

// providers/eweadn_ydx.py, pinned PR406 ad77d41 and EWEADN YDX vendor
// bundles named there: SAME receiver's input04/32 and feature05/32, ONLYGET05.
// No output/SET_FEATURE/push listener. EndgameWE byte identity helper reused frozen.
// The Remotto MadMouse ships on the same receiver id (product string 'MadMouse') with a
// 136-byte feature collection (two owners' dumps in krisgfx9/Wireless-Device-Battery-Monitor
// #1453, plus HaloBattery #929): accepted by exact length only, and the single GET feature 5
// is sized to that collection's own feature length (32 stays 32).
public sealed class EweadnYdxProvider : IDeviceProvider
{
    public const ushort VendorId = 0x04f3, ProductId = 0x026f;
    public const int ReportLength = 32, DrainLimit = 32, MaxReceivers = 256;
    // The MadMouse's feature collection size; the X23 Pro's is ReportLength (32).
    private const int WideFeatureLength = 136;
    private const string DefaultName = "EWEADN X23 Pro", MadMouseName = "Remotto MadMouse";
    public const double TimeoutSeconds = 1.5;
    private readonly IHidTransport transport;
    private readonly Func<double> monotonic;
    private readonly IGenericHidReportCaps caps;
    private readonly bool supplementCaps, legacyDescriptor;
    private readonly Func<IReadOnlyList<HidDeviceInfo>, double, int, EweadnYdxReadResult>? readOverride;
    private readonly SemaphoreSlim gate = new(1, 1);
    private readonly List<string> diagnostics = [];
    private Dictionary<string, DeviceStatus> last = new(StringComparer.Ordinal);
    private int cursor;
    public string Name => "eweadn_ydx";
    public IReadOnlyList<string> Diagnostics => diagnostics.ToArray();
    public EweadnYdxProvider(IHidTransport transport, IClock? clock = null, IGenericHidReportCaps? caps = null, Func<double>? monotonicSeconds = null, bool legacyDescriptor = false, Func<IReadOnlyList<HidDeviceInfo>, double, int, EweadnYdxReadResult>? readOverride = null)
    {
        this.transport = transport; this.caps = caps ?? new GenericWindowsReportCaps(); supplementCaps = AuroraHidBackend.IsNative(transport);
        monotonic = monotonicSeconds ?? (() => (double)Stopwatch.GetTimestamp() / Stopwatch.Frequency); this.legacyDescriptor = legacyDescriptor; this.readOverride = readOverride;
    }
    private static DeviceStatus Copy(DeviceStatus value) => value with { UiParams = new Dictionary<string, object?>(value.UiParams, StringComparer.Ordinal) };
    public EweadnYdxSnapshot SnapshotState() => new(cursor, last.ToDictionary(x => x.Key, x => Copy(x.Value), StringComparer.Ordinal));
    public void RestoreState(EweadnYdxSnapshot snapshot) { cursor = snapshot.Cursor; last = snapshot.Last.ToDictionary(x => x.Key, x => Copy(x.Value), StringComparer.Ordinal); }
    // fullStateUnknown: set for every receiver whose feature collection is 136 bytes (the
    // MadMouse's contract, new in this reader), whatever its product string says; the display
    // name never changes decoding. There only charge byte 1 is confirmed (80 %, charging with
    // the cable plugged in: https://github.com/HeyOkay/HaloBattery/issues/929#issuecomment-8116748331);
    // byte 2, the X23 Pro's "full" (shown as 100), has never been seen, so it keeps the raw
    // level and leaves charging unknown instead of risking a false 100 % in history and alerts.
    // The 32-byte X23 Pro contract keeps 2 = full.
    public static (int? Level, bool Charging, bool Online, bool ChargingKnown)? ParseStatus(ReadOnlySpan<byte> data, bool fullStateUnknown = false)
    {
        if (data.Length != ReportLength || data[0] != 4 || data[1] > 1) return null;
        if (data[1] == 0) return (null, false, false, false);
        if (data[4] > 100) return null;
        if (fullStateUnknown) return (data[4], data[5] == 1, true, data[5] <= 1);
        return (data[5] == 2 ? 100 : data[4], data[5] == 1, true, data[5] <= 2);
    }
    public static string? DescriptorRole(ReadOnlySpan<byte> data)
    {
        if (data.Length is 0 or > 4096) return null;
        ulong size = 0, count = 0, reportId = 0; var stack = new Stack<(ulong Size, ulong Count, ulong ReportId)>();
        var reports = new Dictionary<int, Dictionary<ulong, ulong>> { [8] = [], [9] = [], [11] = [] };
        int offset = 0;
        while (offset < data.Length)
        {
            int prefix = data[offset++]; if (prefix == 0xfe) return null;
            int length = new[] { 0, 1, 2, 4 }[prefix & 3]; if (offset + length > data.Length) return null;
            ulong value = 0; for (int i = 0; i < length; i++) value |= (ulong)data[offset + i] << (8 * i); offset += length;
            int kind = (prefix >> 2) & 3, tag = prefix >> 4;
            if (kind == 1)
            {
                switch (tag)
                {
                    case 7: size = value; break;
                    case 8: if (length != 1 || value is < 1 or > 255) return null; reportId = value; break;
                    case 9: count = value; break;
                    case 10: if (length != 0 || stack.Count >= 16) return null; stack.Push((size, count, reportId)); break;
                    case 11: if (length != 0 || stack.Count == 0) return null; (size, count, reportId) = stack.Pop(); break;
                    default: if (tag > 6) return null; break;
                }
            }
            else if (kind == 0 && reports.TryGetValue(tag, out var report))
            {
                if (length == 0 || reportId == 0 || size is 0 or > 32 || count is 0 or > 4096) return null;
                ulong bits = report.GetValueOrDefault(reportId) + size * count; if (bits > 4096 * 8) return null; report[reportId] = bits;
            }
            else if (kind == 0) { if (tag is not (10 or 12) || (tag == 10 && length != 1) || (tag == 12 && length != 0)) return null; }
            else if (kind == 3) return null;
        }
        if (stack.Count != 0 || reports[9].Count != 0) return null;
        var inputs = reports[8]; var features = reports[11];
        if (inputs.Count == 1 && inputs.GetValueOrDefault(4UL) == 248 && features.Count == 0) return "input";
        if (inputs.Count == 0 && features.GetValueOrDefault(5UL) == 248 && features.All(x => x.Key is 5 or 6 && x.Value == 248)) return "feature";
        return null;
    }
    public static string? RoleFromLengths(HidReportLengths? lengths) => lengths switch
    { { Input: 32, Output: 0, Feature: 0 } => "input", { Input: 0, Output: 0, Feature: ReportLength or WideFeatureLength } => "feature", _ => null };
    // Allowlist, not a range: unknown feature sizes stay fail-closed.
    private static string LengthsText(HidReportLengths? lengths) => lengths is { } l ? $"{l.Input}/{l.Output}/{l.Feature}" : "unknown";
    // The receiver's product string names the mouse; the key never depends on it.
    public static string DisplayName(IReadOnlyList<HidDeviceInfo> entries) =>
        entries.Count != 0 && entries.All(e => string.Equals(e.Product?.Trim(), "MadMouse", StringComparison.OrdinalIgnoreCase)) ? MadMouseName : DefaultName;
    // IHidDevice has a mandatory method, so explicit legacyDescriptor represents
    // Python's ABSENT callable metadata. A rejected native contract NEVER falls back.
    public static string? CollectionRole(IHidDevice device, bool legacyDescriptor = false) => legacyDescriptor ? DescriptorRole(device.GetReportDescriptor() ?? []) : RoleFromLengths(device.GetReportLengths());
    private double Now(CancellationToken token) { token.ThrowIfCancellationRequested(); double now = monotonic(); token.ThrowIfCancellationRequested(); return now; }
    private async Task<T> Guarded<T>(Func<T> operation, CancellationToken token)
    {
        await gate.WaitAsync(token).ConfigureAwait(false); var before = SnapshotState();
        try { token.ThrowIfCancellationRequested(); var result = operation(); token.ThrowIfCancellationRequested(); return result; }
        catch { RestoreState(before); throw; } finally { gate.Release(); }
    }
    public Task<EweadnYdxReadResult> ReadAsync(IReadOnlyList<HidDeviceInfo> entries, double deadline, int receiversLeft = 1, CancellationToken cancellationToken = default) => Guarded(() => Read(entries, deadline, receiversLeft, cancellationToken), cancellationToken);
    private EweadnYdxReadResult Read(IReadOnlyList<HidDeviceInfo> entries, double deadline, int receiversLeft, CancellationToken token)
    {
        if (entries.Count != 2) { diagnostics.Add("  expected two unambiguous status collections"); return new(); }
        var opened = new List<IHidDevice>();
        try
        {
            var roles = new Dictionary<string, IHidDevice>(StringComparer.Ordinal);
            // GET feature 5 uses the feature collection's own length, carried from the
            // classification (the legacy descriptor role only accepts 31 bytes + report id).
            int featureLength = ReportLength, collection = 0;
            foreach (var entry in entries)
            {
                collection++;
                if (Now(token) >= deadline) return new(true);
                token.ThrowIfCancellationRequested(); var device = transport.OpenPath(entry.Path); opened.Add(device); token.ThrowIfCancellationRequested();
                if (Now(token) >= deadline) return new(true);
                string? role;
                if (legacyDescriptor) { role = CollectionRole(device, true); token.ThrowIfCancellationRequested(); }
                else
                {
                    token.ThrowIfCancellationRequested(); var lengths = device.GetReportLengths(); token.ThrowIfCancellationRequested();
                    // Frozen HIDAPI cannot expose opened-handle native caps. Reuse
                    // ONLY the accepted read-only desired-access-zero metadata reader.
                    if (lengths is null && supplementCaps) { token.ThrowIfCancellationRequested(); lengths = caps.Get(entry.Path); token.ThrowIfCancellationRequested(); }
                    role = RoleFromLengths(lengths);
                    diagnostics.Add($"  collection {collection}: in/out/feature {LengthsText(lengths)} -> {role ?? "unsupported"}");
                    if (role == "feature" && lengths is { } accepted) featureLength = accepted.Feature;
                }
                if (role is null || roles.ContainsKey(role)) { diagnostics.Add("  ambiguous or unsupported report contracts"); return new(); }
                roles[role] = device;
            }
            if (!roles.TryGetValue("input", out var reader) || !roles.TryGetValue("feature", out var feature)) return new();
            // Decoding follows the accepted report contract, not DisplayName: a 136-byte receiver
            // with an empty, mixed or other product string still keeps the raw level for byte 2.
            bool fullStateUnknown = featureLength == WideFeatureLength;
            token.ThrowIfCancellationRequested(); reader.SetNonBlocking(true); token.ThrowIfCancellationRequested(); bool drained = false;
            for (int i = 0; i < DrainLimit; i++)
            {
                if (Now(token) >= deadline) return new(true);
                token.ThrowIfCancellationRequested(); var stale = reader.Read(ReportLength, 0); token.ThrowIfCancellationRequested(); if (stale.Length == 0) { drained = true; break; }
            }
            if (!drained) { diagnostics.Add("  status queue did not drain"); return new(true); }
            token.ThrowIfCancellationRequested(); reader.SetNonBlocking(false); token.ThrowIfCancellationRequested();
            if (Now(token) >= deadline) return new(true);
            token.ThrowIfCancellationRequested(); feature.GetFeatureReport(5, featureLength); token.ThrowIfCancellationRequested();
            double now = Now(token); if (now >= deadline) return new(true);
            // TODO(v2-behavior): source permits direct helper callers to pass0,
            // then raises ZeroDivisionError HERE, after triggering GET05.
            if (receiversLeft == 0) throw new DivideByZeroException();
            double responseDeadline = now + (deadline - now) / receiversLeft;
            while (true)
            {
                double remaining = responseDeadline - Now(token); if (remaining <= 0) break;
                int timeout = Math.Max(1, Math.Min(100, (int)(remaining * 1000)));
                token.ThrowIfCancellationRequested(); var data = reader.Read(ReportLength, timeout); token.ThrowIfCancellationRequested();
                if (data.Length != 0 && Now(token) >= responseDeadline) { diagnostics.Add("  status arrived after response budget; deferred"); return new(true); }
                if (ParseStatus(data, fullStateUnknown) is { } result) { diagnostics.Add("  input 04: " + VendorHid.Hex(data, 10)); return new(false, result); }
            }
            diagnostics.Add("  no fresh status (mouse asleep/off, or receiver busy)");
        }
        catch (Exception e) when (e is IOException or ArgumentException or MissingMemberException or InvalidCastException) { diagnostics.Add("  read: " + e.Message); }
        finally
        {
            Exception? first = null;
            foreach (var device in opened) try { device.Dispose(); } catch (Exception e) when (e is IOException or ArgumentException) { } catch (Exception e) { first ??= e; }
            if (first is not null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(first).Throw();
        }
        return new();
    }
    public Task<IReadOnlyList<DeviceStatus>> PollAsync(CancellationToken cancellationToken = default) => Guarded(() => Poll(cancellationToken), cancellationToken);
    private IReadOnlyList<DeviceStatus> Poll(CancellationToken token)
    {
        diagnostics.Clear(); var groups = new Dictionary<string, (byte[] Path, Dictionary<string, HidDeviceInfo> Entries)>(StringComparer.Ordinal);
        try
        {
            token.ThrowIfCancellationRequested(); var infos = transport.Enumerate(VendorId); token.ThrowIfCancellationRequested();
            foreach (var entry in infos)
            {
                if (entry.VendorId != VendorId || entry.ProductId != ProductId || entry.InterfaceNumber != 1 || entry.UsagePage != 10 || entry.Usage != 0 || entry.Path.Length == 0) continue;
                byte[] path = EndgameWeProvider.ReceiverPath(entry.Path); string identity = Convert.ToHexString(path);
                if (!groups.TryGetValue(identity, out var group)) groups[identity] = group = (path, new(StringComparer.Ordinal));
                group.Entries[Convert.ToHexString(entry.Path)] = entry;
            }
        }
        catch (Exception e) when (e is IOException or ArgumentException) { diagnostics.Add("[EWEADN YDX] enumerate: " + e.Message); return []; }
        double deadline = Now(token) + TimeoutSeconds;
        // Fixed-width hex ordinal order is precisely Python bytes lexicographic.
        var ordered = groups.OrderBy(x => x.Key, StringComparer.Ordinal).Select(x => x.Value).Take(MaxReceivers).ToList();
        if (groups.Count > MaxReceivers) diagnostics.Add("[EWEADN YDX] excess receiver groups ignored");
        static string Key(byte[] path) => "eweadn_ydx:" + Convert.ToHexString(SHA1.HashData(path)).ToLowerInvariant()[..12];
        var keys = ordered.Select(x => Key(x.Path)).ToHashSet(StringComparer.Ordinal); last = last.Where(x => keys.Contains(x.Key)).ToDictionary(x => x.Key, x => x.Value, StringComparer.Ordinal);
        if (ordered.Count != 0)
        {
            int start = ((cursor % ordered.Count) + ordered.Count) % ordered.Count; ordered = ordered.Skip(start).Concat(ordered.Take(start)).ToList(); cursor = (start + 1) % ordered.Count;
        }
        else cursor = 0;
        var output = new List<DeviceStatus>();
        for (int index = 0; index < ordered.Count; index++)
        {
            var group = ordered[index]; string key = Key(group.Path); var entries = group.Entries.Values.ToArray(); string name = DisplayName(entries);
            diagnostics.Add($"[EWEADN YDX] {(name == DefaultName ? "X23 Pro" : name)} 04f3:026f ({entries.Length} collections)");
            EweadnYdxReadResult result;
            if (Now(token) < deadline)
            {
                token.ThrowIfCancellationRequested();
                result = readOverride is null ? Read(entries, deadline, ordered.Count - index, token) : readOverride(entries, deadline, ordered.Count - index);
                token.ThrowIfCancellationRequested();
            }
            else result = new(true);
            token.ThrowIfCancellationRequested();
            if (result.Deferred)
            {
                var previous = last.GetValueOrDefault(key) ?? new(key, name, Source: Name, Kind: "mouse");
                output.Add(Copy(previous) with { Name = name, Online = false, Charging = false, ChargingKnown = false, PollingStale = true, PollingPaused = false, WakeOnInput = false });
                diagnostics.Add("  status deferred; cached value is not a fresh reading"); continue;
            }
            (int? Level, bool Charging, bool Online, bool ChargingKnown) reading = result.Reading ?? (null, false, false, false);
            var status = new DeviceStatus(key, name, reading.Level, reading.Charging, reading.Online, Name, Kind: "mouse", WakeOnInput: true, ChargingKnown: reading.ChargingKnown);
            output.Add(status); if (result.Reading is not null) last[key] = Copy(status);
        }
        return output;
    }
}
