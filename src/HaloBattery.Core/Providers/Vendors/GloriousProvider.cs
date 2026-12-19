using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers.Generic;
using HaloBattery.Core.Transport;

namespace HaloBattery.Core.Providers.Vendors;

// providers/glorious.py; korkje/mxw5b517db, src/report/battery.rs26-50 and
// Rodrigo-200/GloriousBatteryMonitor-Go4271ea7, HidDeviceService.cs278-302.
// ONLY sourced report0 battery query, repeated once after waking status.
public sealed record GloriousModel(string Name, IReadOnlyDictionary<ushort, string> Wired);
public sealed record GloriousSnapshot(IReadOnlyDictionary<ushort, (int Level, double When)> Last, IReadOnlySet<string> Busy, IReadOnlySet<string> Refused);
public interface IGloriousSession : IDisposable
{
    int SendFeatureReport(ReadOnlySpan<byte> report);
    byte[] GetFeatureReport(byte reportId, int length);
}
public interface IGloriousSessionFactory { IGloriousSession Open(byte[] path); }
public sealed class GloriousNativeSessionFactory : IGloriousSessionFactory
{
    private readonly IHyperXSessionFactory sessions;
    public GloriousNativeSessionFactory(IHyperXSessionFactory sessions) => this.sessions = sessions;
    public static IGloriousSessionFactory FromTransport(IHidTransport transport) => transport is IGloriousSessionFactory supplied ? supplied : new GloriousNativeSessionFactory(AuroraHidBackend.Sessions(transport));
    public IGloriousSession Open(byte[] path) => new Session(sessions.Open(path));
    private sealed class Session(IHyperXSession owned) : IGloriousSession
    {
        public int SendFeatureReport(ReadOnlySpan<byte> report) => owned.SendFeatureReport(report);
        public byte[] GetFeatureReport(byte reportId, int length) => owned.GetFeatureReport(reportId, length);
        public void Dispose() => owned.Dispose();
    }
}
public sealed class GloriousProvider : IDeviceProvider
{
    public const ushort VendorId = 0x258a;
    public static IReadOnlyDictionary<ushort, GloriousModel> Models { get; } = new Dictionary<ushort, GloriousModel>
    {
        [0x2022] = new("Glorious Model O Wireless", new Dictionary<ushort, string> { [0x2011] = "Model O" }),
        [0x2024] = new("Glorious Model O- Wireless", new Dictionary<ushort, string> { [0x2013] = "Model O-" }),
        [0x2023] = new("Glorious Model D Wireless", new Dictionary<ushort, string> { [0x2012] = "Model D" }),
        [0x2025] = new("Glorious Model D- Wireless", new Dictionary<ushort, string> { [0x2014] = "Model D-" }),
        // Model O 2 Wireless (receiver 2033, no cable id known) and Model D 2 PRO (receivers 2034 /
        // 2036, cable 201A): BatteryHub src/drivers/glorious.cpp @ 1f964ae1 (GPL-3.0, protocol
        // reference only, clean-room port) lists them on this same report-0 query. Only the
        // Model O Wireless is hardware-tested there; these ids are untested in BatteryHub and Halo.
        // Cable 2019 on 2033, cable 201C on 2036 and the four receivers below (with their cables):
        // qu1ncky/BatteryTray src/providers/devices/compx_page.rs @0d0cb99 (MIT) reads these
        // receiver/cable pairs with the same page-00 command-83 feature query (ids from
        // GloriousBatteryMonitor's model table; the O 2 PRO 4K/8KHz was captured on its cable
        // there). It names 2033 "Model O 2 PRO" and 2036 the "Model D 2 PRO 4K/8KHz"; Halo keeps
        // its existing names. Unverified there and in Halo. As for the first four, a cable id
        // only marks the receiver's reading as charging; the cable itself is not asked.
        [0x2033] = new("Glorious Model O 2 Wireless", new Dictionary<ushort, string> { [0x2019] = "Model O 2 PRO" }),
        [0x2034] = new("Glorious Model D 2 PRO", new Dictionary<ushort, string> { [0x201a] = "Model D 2 PRO" }),
        [0x2036] = new("Glorious Model D 2 PRO", new Dictionary<ushort, string> { [0x201a] = "Model D 2 PRO", [0x201c] = "Model D 2 PRO 4K/8KHz" }),
        [0x2027] = new("Glorious Model O PRO Wireless", new Dictionary<ushort, string> { [0x2015] = "Model O PRO" }),
        [0x2031] = new("Glorious Series One PRO Wireless", new Dictionary<ushort, string> { [0x2018] = "Series One PRO" }),
        [0x2039] = new("Glorious Series 2 PRO", new Dictionary<ushort, string> { [0x201d] = "Series 2 PRO" }),
        [0x2035] = new("Glorious Model O 2 PRO 4K/8KHz", new Dictionary<ushort, string> { [0x201b] = "Model O 2 PRO 4K/8KHz" }),
    };
    private readonly IHidTransport transport;
    private readonly IClock clock;
    private readonly IGenericHidReportCaps caps;
    private readonly IGloriousSessionFactory sessions;
    private readonly SemaphoreSlim gate = new(1, 1);
    private readonly List<string> diagnostics = [];
    private readonly Dictionary<ushort, (int Level, double When)> last = [];
    private readonly HashSet<string> busy = new(StringComparer.Ordinal), refused = new(StringComparer.Ordinal);
    public string Name => "glorious";
    public IReadOnlyList<string> Diagnostics => diagnostics.ToArray();
    public GloriousProvider(IHidTransport transport, IClock? clock = null, IGenericHidReportCaps? caps = null, IGloriousSessionFactory? sessions = null)
    { this.transport = transport; this.clock = clock ?? new SystemClock(); this.caps = caps ?? new GenericWindowsReportCaps(); this.sessions = sessions ?? GloriousNativeSessionFactory.FromTransport(transport); }
    public GloriousSnapshot SnapshotState() => new(new Dictionary<ushort, (int, double)>(last), new HashSet<string>(busy, StringComparer.Ordinal), new HashSet<string>(refused, StringComparer.Ordinal));
    public void RestoreState(GloriousSnapshot snapshot)
    { last.Clear(); foreach (var item in snapshot.Last) last[item.Key] = item.Value; busy.Clear(); busy.UnionWith(snapshot.Busy); refused.Clear(); refused.UnionWith(snapshot.Refused); }
    public static byte[] MakeRequest(int length)
    { var frame = new byte[Math.Max(length, 7)]; frame[3] = 2; frame[4] = 2; frame[6] = 0x83; return frame; }
    public static (int Level, bool Charging)? ParseReply(ReadOnlySpan<byte> response) => response.Length > 8 && response[0] == 0 && response[6] == 0x83 && response[1] == 0xa1 && response[8] <= 100 ? (response[8], response[7] != 0) : null;
    public static bool IsBatteryFrame(ReadOnlySpan<byte> response) => response.Length > 6 && response[0] == 0 && response[6] == 0x83;
    private int? FeatureLength(byte[] path, CancellationToken token)
    {
        token.ThrowIfCancellationRequested(); int? result;
        try { result = caps.Get(path)?.Feature; }
        catch (Exception e) when (e is not OperationCanceledException) { result = null; }
        token.ThrowIfCancellationRequested(); return result;
    }
    public IReadOnlyList<HidDeviceInfo> Pick(IReadOnlyList<HidDeviceInfo> infos, CancellationToken token = default)
    {
        var vendor = infos.Where(d => d.UsagePage >= 0xff00).ToArray();
        var withLength = vendor.Where(d => FeatureLength(d.Path, token) is null or 65).ToArray();
        // Python equality is structural for dicts. Duplicates already in the
        // preferred list stay there; only the second partition excludes them.
        return withLength.Concat(vendor.Where(d => !withLength.Any(preferred => Equal(preferred, d)))).ToArray();
    }
    private static bool Equal(HidDeviceInfo a, HidDeviceInfo b) => (a with { Path = b.Path }) == b && a.Path.AsSpan().SequenceEqual(b.Path);
    private async Task<T> Guarded<T>(Func<Task<T>> operation, CancellationToken token)
    {
        await gate.WaitAsync(token).ConfigureAwait(false); var before = SnapshotState();
        try { token.ThrowIfCancellationRequested(); var result = await operation().ConfigureAwait(false); token.ThrowIfCancellationRequested(); return result; }
        catch { RestoreState(before); throw; } finally { gate.Release(); }
    }
    public Task<(int Level, bool Charging)?> AskAsync(byte[] path, int length, CancellationToken cancellationToken = default) => Guarded(() => Ask(path, length, cancellationToken), cancellationToken);
    private async Task<(int Level, bool Charging)?> Ask(byte[] path, int length, CancellationToken token)
    {
        string identity = Convert.ToHexString(path); busy.Remove(identity); refused.Remove(identity); IGloriousSession? device = null;
        try
        {
            token.ThrowIfCancellationRequested(); device = sessions.Open(path); token.ThrowIfCancellationRequested();
            for (int attempt = 0; attempt < 2; attempt++)
            {
                var request = MakeRequest(length); int sent;
                try { sent = device.SendFeatureReport(request); }
                catch (IOException e) { diagnostics.Add("    another app holds the feature report (write refused: " + e.Message + ")"); refused.Add(identity); return null; }
                token.ThrowIfCancellationRequested();
                if (sent != request.Length) { diagnostics.Add($"    feature write incomplete/refused ({sent})"); return null; }
                await clock.DelayAsync(TimeSpan.FromMilliseconds(100), token).ConfigureAwait(false); token.ThrowIfCancellationRequested();
                var response = device.GetFeatureReport(0, length); token.ThrowIfCancellationRequested();
                if (response.Length != 0) diagnostics.Add("    reply: " + VendorHid.Hex(response, 12));
                if (ParseReply(response) is { } result) return result;
                if (response.Length != 0 && !IsBatteryFrame(response)) busy.Add(identity);
            }
        }
        catch (Exception e) when (VendorHid.IsIo(e)) { diagnostics.Add("    error: " + e.Message); }
        finally { if (device is not null) try { device.Dispose(); } catch { } }
        return null;
    }
    public Task<IReadOnlyList<DeviceStatus>> PollAsync(CancellationToken cancellationToken = default) => Guarded(() => Poll(cancellationToken), cancellationToken);
    private async Task<IReadOnlyList<DeviceStatus>> Poll(CancellationToken token)
    {
        diagnostics.Clear(); busy.Clear(); refused.Clear(); token.ThrowIfCancellationRequested(); IReadOnlyList<HidDeviceInfo> infos;
        try { infos = transport.Enumerate(VendorId); } catch (Exception e) when (e is not OperationCanceledException) { diagnostics.Add("enumerate: " + e.Message); return []; }
        token.ThrowIfCancellationRequested(); var output = new List<DeviceStatus>();
        foreach (var (pid, model) in Models)
        {
            var mine = infos.Where(d => d.ProductId == pid).ToArray(); if (mine.Length == 0) continue;
            string key = $"glorious:{pid:x4}"; diagnostics.Add($"[Glorious] pid={pid:x4} '{model.Name}'");
            var wired = infos.Where(d => model.Wired.ContainsKey(d.ProductId)).ToArray();
            if (wired.Length != 0) diagnostics.Add("  on the cable: " + string.Join(", ", wired.Select(d => $"{d.ProductId:x4} ({model.Wired[d.ProductId]})")));
            (int Level, bool Charging)? parsed = null; var tried = new List<string>();
            foreach (var endpoint in Pick(mine, token))
            {
                int length = FeatureLength(endpoint.Path, token) is { } capacity && capacity != 0 ? capacity : 65;
                diagnostics.Add($"  trying iface={endpoint.InterfaceNumber} {endpoint.UsagePage:x4}:{endpoint.Usage:x4} feature={length}");
                tried.Add(Convert.ToHexString(endpoint.Path)); parsed = await Ask(endpoint.Path, length, token).ConfigureAwait(false); if (parsed is not null) break;
            }
            bool hasLast = last.TryGetValue(pid, out var old); bool cable = wired.Length != 0;
            if (parsed is not { } reading)
            {
                if (tried.Any(refused.Contains))
                {
                    diagnostics.Add("  another app holds the feature report (write refused): the level cannot be read now, the last one is kept");
                    output.Add(new(key, model.Name, hasLast ? old.Level : null, cable, false, Name, Kind: "mouse", PollingStale: true)); continue;
                }
                diagnostics.Add(tried.Any(busy.Contains) ? "  the receiver answered, but not with the battery frame: another app (SignalRGB?) is writing to the same report and overwrote it" : "  no battery answer (asleep, off, or not this collection)");
                int? level = hasLast && (cable || clock.UnixSeconds - old.When < 300) ? old.Level : null;
                output.Add(new(key, model.Name, level, cable, cable, Name, Kind: "mouse")); continue;
            }
            bool charging = reading.Charging || cable; last[pid] = (reading.Level, clock.UnixSeconds);
            diagnostics.Add($"  -> {reading.Level}%{(charging ? " charging" : "")}");
            output.Add(new(key, model.Name, reading.Level, charging, true, Name, Kind: "mouse"));
        }
        token.ThrowIfCancellationRequested(); return output;
    }
}
