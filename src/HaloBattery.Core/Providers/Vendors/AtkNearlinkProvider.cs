using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers.Generic;
using HaloBattery.Core.Transport;

namespace HaloBattery.Core.Providers.Vendors;

// providers/atk_nearlink.py; ATK HUB3.2.28 Evision controller, PR279 literal
// receiver/cable captures. Only command1A, report5/FFB3:1 or report4/FFB2:1.
// Source does not validate the request-code echo or impose an interface gate.
public sealed record AtkNearlinkModel(string Name, int ReportId, int UsagePage);
public sealed record AtkNearlinkSnapshot(int RequestCode, IReadOnlyDictionary<string, (string Name, int Level, bool Charging, double When)> Last, IReadOnlyDictionary<string, int?> Caps);
public sealed class AtkNearlinkProvider : IDeviceProvider
{
    public const ushort VendorId = 0x373b;
    public static IReadOnlyDictionary<ushort, AtkNearlinkModel> Pids { get; } = new Dictionary<ushort, AtkNearlinkModel>
    {
        [0x108c] = new("ATK X1 Ultimate (2.4 GHz)", 5, 0xffb3),
        [0x108b] = new("ATK X1 Ultimate (wired)", 4, 0xffb2)
    };
    private readonly IHidTransport transport;
    private readonly IClock clock;
    private readonly IGenericHidReportCaps caps;
    private readonly IHyperXSessionFactory sessions;
    private readonly SemaphoreSlim gate = new(1, 1);
    private readonly List<string> diagnostics = [];
    private readonly Dictionary<string, int?> outputLengths = new(StringComparer.Ordinal);
    private readonly Dictionary<string, (string Name, int Level, bool Charging, double When)> last = new(StringComparer.Ordinal);
    private int requestCode;
    public string Name => "atk_nearlink";
    public IReadOnlyList<string> Diagnostics => diagnostics.ToArray();
    public AtkNearlinkProvider(IHidTransport transport, IClock? clock = null, IGenericHidReportCaps? caps = null)
    { this.transport = transport; this.clock = clock ?? new SystemClock(); this.caps = caps ?? new GenericWindowsReportCaps(); sessions = AuroraHidBackend.Sessions(transport); }
    public AtkNearlinkSnapshot SnapshotState() => new(requestCode, new Dictionary<string, (string, int, bool, double)>(last, StringComparer.Ordinal), new Dictionary<string, int?>(outputLengths, StringComparer.Ordinal));
    public void RestoreState(AtkNearlinkSnapshot snapshot)
    { requestCode = snapshot.RequestCode; last.Clear(); foreach (var item in snapshot.Last) last[item.Key] = item.Value; outputLengths.Clear(); foreach (var item in snapshot.Caps) outputLengths[item.Key] = item.Value; }
    public static byte[] MakeRequest(int requestCode, int reportId)
    { var frame = new byte[64]; frame[0] = (byte)reportId; frame[1] = (byte)(requestCode & 255); frame[2] = (byte)((requestCode >> 8) & 255); frame[3] = 0x1a; return frame; }
    public static (int Level, bool Charging)? ParsePower(ReadOnlySpan<byte> response, int reportId) => response.Length >= 64 && response[0] == reportId && response[3] == 0x1a && response[8] <= 100 ? (response[8], response[9] != 0) : null;
    public int NextCode() { gate.Wait(); try { return NextCodeCore(); } finally { gate.Release(); } }
    private int NextCodeCore() { requestCode = unchecked(requestCode + 1) & 0xffff; if (requestCode == 0) requestCode = 1; return requestCode; }
    private int? OutputLength(byte[] path, CancellationToken token)
    {
        token.ThrowIfCancellationRequested(); string key = Convert.ToHexString(path);
        if (outputLengths.TryGetValue(key, out int? known)) return known;
        int? result;
        try { result = caps.Get(path)?.Output; } catch (Exception e) when (e is not OperationCanceledException) { result = null; }
        token.ThrowIfCancellationRequested(); outputLengths[key] = result; return result;
    }
    public HidDeviceInfo? Pick(IReadOnlyList<HidDeviceInfo> infos, int usagePage, CancellationToken token = default)
    {
        gate.Wait(token); var before = SnapshotState();
        try { var result = PickCore(infos, usagePage, token); token.ThrowIfCancellationRequested(); return result; }
        catch { RestoreState(before); throw; } finally { gate.Release(); }
    }
    private HidDeviceInfo? PickCore(IReadOnlyList<HidDeviceInfo> infos, int usagePage, CancellationToken token)
    {
        var preferred = infos.Where(d => d.UsagePage == usagePage && d.Usage == 1).ToArray();
        if (preferred.Length == 0) { diagnostics.Add($"  no {usagePage:x4}:0001 collection; not queried"); return null; }
        foreach (var d in preferred)
        {
            int? length = OutputLength(d.Path, token); if (length is null or 64) return d;
            diagnostics.Add($"  {usagePage:x4}:0001 output={length} cannot take a 64-byte frame; not queried");
        }
        return null;
    }
    private async Task<T> Guarded<T>(Func<Task<T>> operation, CancellationToken token)
    {
        await gate.WaitAsync(token).ConfigureAwait(false); var before = SnapshotState();
        try { token.ThrowIfCancellationRequested(); var result = await operation().ConfigureAwait(false); token.ThrowIfCancellationRequested(); return result; }
        catch { RestoreState(before); throw; } finally { gate.Release(); }
    }
    public Task<byte[]?> QueryAsync(byte[] path, int reportId, CancellationToken cancellationToken = default) => Guarded(() => Query(path, reportId, cancellationToken), cancellationToken);
    private async Task<byte[]?> Query(byte[] path, int reportId, CancellationToken token)
    {
        IHyperXSession? device = null;
        try
        {
            token.ThrowIfCancellationRequested(); device = sessions.Open(path); token.ThrowIfCancellationRequested();
            for (int i = 0; i < 4; i++) { token.ThrowIfCancellationRequested(); var stale = device.Read(64, 30); token.ThrowIfCancellationRequested(); if (stale.Length == 0) break; }
            token.ThrowIfCancellationRequested(); device.Write(MakeRequest(NextCodeCore(), reportId)); token.ThrowIfCancellationRequested();
            for (int i = 0; i < 4; i++)
            {
                token.ThrowIfCancellationRequested(); var response = device.Read(64, 250); token.ThrowIfCancellationRequested(); if (response.Length == 0) break;
                diagnostics.Add($"  reply {i + 1}: " + VendorHid.Hex(response, 32));
                if (ParsePower(response, reportId) is not null) return response;
                await clock.DelayAsync(TimeSpan.FromMilliseconds(20), token).ConfigureAwait(false);
                token.ThrowIfCancellationRequested();
            }
            diagnostics.Add("  no power reply (the mouse is asleep or out of range)");
        }
        catch (Exception e) when (VendorHid.IsIo(e)) { diagnostics.Add("  query error: " + e.Message); }
        finally { if (device is not null) try { device.Dispose(); } catch { } }
        return null;
    }
    public Task<IReadOnlyList<DeviceStatus>> PollAsync(CancellationToken cancellationToken = default) => Guarded(() => Poll(cancellationToken), cancellationToken);
    private async Task<IReadOnlyList<DeviceStatus>> Poll(CancellationToken token)
    {
        diagnostics.Clear(); token.ThrowIfCancellationRequested(); var output = new List<DeviceStatus>(); double now = clock.UnixSeconds;
        var found = new HashSet<string>(StringComparer.Ordinal); var present = new HashSet<string>(StringComparer.Ordinal); IReadOnlyList<HidDeviceInfo> infos;
        try { infos = transport.Enumerate(VendorId); } catch (Exception e) when (e is not OperationCanceledException) { diagnostics.Add("enumerate: " + e.Message); return output; }
        token.ThrowIfCancellationRequested();
        foreach (var (pid, model) in Pids)
        {
            var mine = infos.Where(d => d.ProductId == pid).ToArray(); if (mine.Length == 0) continue;
            string key = $"atk_nearlink:{pid:x4}"; present.Add(key); var endpoint = PickCore(mine, model.UsagePage, token); if (endpoint is null) continue;
            diagnostics.Add($"[ATK Nearlink] pid=373b:{pid:x4} '{model.Name}' iface={endpoint.InterfaceNumber} {endpoint.UsagePage:x4}:{endpoint.Usage:x4} report={model.ReportId:x2}");
            var response = await Query(endpoint.Path, model.ReportId, token).ConfigureAwait(false);
            if (ParsePower(response ?? [], model.ReportId) is not { } reading) { if (response is null || response.Length == 0) diagnostics.Add("    no reply (asleep, or the mouse is idle)"); continue; }
            last[key] = (model.Name, reading.Level, reading.Charging, now); found.Add(key);
            output.Add(new(key, model.Name, reading.Level, reading.Charging, true, Name, Kind: "mouse"));
        }
        foreach (string key in last.Keys.ToArray())
        {
            if (found.Contains(key)) continue; var old = last[key];
            if (present.Contains(key))
            {
                diagnostics.Add($"[ATK Nearlink] {old.Name} did not answer; keeping {old.Level}%{(old.Charging ? " (charging)" : "")} greyed (its receiver is still plugged in)");
                output.Add(new(key, old.Name, old.Level, old.Charging, false, Name, Kind: "mouse", WakeOnInput: true, Asleep: true));
            }
            else last.Remove(key);
        }
        token.ThrowIfCancellationRequested(); return output;
    }
}
