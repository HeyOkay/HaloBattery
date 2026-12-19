using System.ComponentModel;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Transport;

namespace HaloBattery.Core.Providers.Vendors;

public sealed partial class MchoseProvider : IDeviceProvider
{
    private readonly IHidTransport transport;
    private readonly IClock clock;
    private readonly Func<double> monotonicSeconds;
    private readonly bool nativeWriteErrorsAsNegative;
    private readonly MchoseReaderOverrides? readerOverrides;
    private readonly SemaphoreSlim pollGate = new(1, 1);
    private readonly List<string> diagnostics = [];
    public string Name => "mchose";
    public IReadOnlyList<string> Diagnostics => diagnostics.ToArray();
    public MchoseProvider(IHidTransport transport, IClock? clock = null, Func<double>? monotonicSeconds = null,
        bool? nativeWriteErrorsAsNegative = null, MchoseReaderOverrides? readerOverrides = null)
    {
        ArgumentNullException.ThrowIfNull(transport); this.transport = transport; this.clock = clock ?? new SystemClock();
        this.monotonicSeconds = monotonicSeconds ?? (clock is null or SystemClock
            ? () => System.Diagnostics.Stopwatch.GetTimestamp() / (double)System.Diagnostics.Stopwatch.Frequency
            : () => this.clock.UnixSeconds);
        this.nativeWriteErrorsAsNegative = nativeWriteErrorsAsNegative ?? transport is HidApiNative;
        this.readerOverrides = readerOverrides;
    }
    private static bool IsIo(Exception e) => e is IOException or ArgumentException or Win32Exception;
    private static string SourceError(Exception e) => e is IOException or Win32Exception ? "OSError" : e is ArgumentException ? "ValueError" : "Exception";
    private void Note(string line) => diagnostics.Add(line);
    private static string Hex(ReadOnlySpan<byte> r, int length) => string.Join(" ", r[..Math.Min(length, r.Length)].ToArray().Select(b => b.ToString("x2")));
    private async ValueTask Delay(int ms, CancellationToken token)
    { token.ThrowIfCancellationRequested(); await clock.DelayAsync(TimeSpan.FromMilliseconds(ms), token).ConfigureAwait(false); token.ThrowIfCancellationRequested(); }
    private void Close(IHidDevice? dev, bool narrow = false) { if (dev is not null) try { dev.Dispose(); } catch (Exception e) when (!narrow || IsIo(e)) { Note("    close: " + e.Message); } }
    private int Send(IHidDevice dev, byte[] request, bool feature, CancellationToken token)
    {
        token.ThrowIfCancellationRequested(); int result;
        // Native HIDAPI turns its negative report-send result into IOException;
        // recover Python's negative result only for an explicitly known backend.
        // Opaque caller caches and ordinary injected exceptions are not guessed.
        try { result = feature ? dev.SendFeatureReport(request) : dev.Write(request); }
        catch (IOException) when (nativeWriteErrorsAsNegative) { result = -1; }
        token.ThrowIfCancellationRequested(); return result;
    }
    private static byte[] Receive(IHidDevice dev, int length, int timeout, CancellationToken token)
    { token.ThrowIfCancellationRequested(); var result = dev.Read(length, timeout); token.ThrowIfCancellationRequested(); return result; }
    private static byte[] Feature(IHidDevice dev, int report, int length, CancellationToken token)
    { token.ThrowIfCancellationRequested(); var result = dev.GetFeatureReport((byte)report, length); token.ThrowIfCancellationRequested(); return result; }
    private async Task<T> GuardQuery<T>(Func<Task<T>> action, CancellationToken token)
    {
        await pollGate.WaitAsync(token).ConfigureAwait(false);
        try { var result = await action().ConfigureAwait(false); token.ThrowIfCancellationRequested(); return result; }
        finally { pollGate.Release(); }
    }
    private async Task<T?> ReadGuarded<T>(Func<Task<T?>> action, CancellationToken token) where T : struct
    {
        try { var result = await action().ConfigureAwait(false); token.ThrowIfCancellationRequested(); return result; }
        catch (Exception e) when (e is not OperationCanceledException) { Note($"    {SourceError(e)}: {e.Message}"); return null; }
    }
    public Task<(int Level, int Charging, int Model, int Flags)?> ReadCollectionAsync(byte[] path, CancellationToken cancellationToken = default) => GuardQuery(() => ReadCollection(path, cancellationToken), cancellationToken);
    public Task<(int Level, bool Charging)?> ReadG7Async(byte[] path, CancellationToken cancellationToken = default) => GuardQuery(() => ReadG7(path, cancellationToken), cancellationToken);
    public Task<(int Level, bool Charging)?> ReadA5Async(byte[] path, CancellationToken cancellationToken = default) => GuardQuery(() => ReadA5(path, cancellationToken), cancellationToken);
    public Task<(int Level, bool Charging)?> ReadMcAsync(byte[] path, CancellationToken cancellationToken = default) => GuardQuery(() => ReadMc(path, cancellationToken), cancellationToken);
    public Task<(int? Level, bool Charging)?> ReadHeadsetAsync(byte[] path, int pid, CancellationToken cancellationToken = default) => GuardQuery(() => ReadHeadset(path, pid, cancellationToken), cancellationToken);
    public async Task<IReadOnlyList<DeviceStatus>> PollAsync(CancellationToken cancellationToken = default)
    {
        await pollGate.WaitAsync(cancellationToken).ConfigureAwait(false); var before = SnapshotState();
        try { diagnostics.Clear(); var result = await PollCore(cancellationToken).ConfigureAwait(false); cancellationToken.ThrowIfCancellationRequested(); return result; }
        catch (OperationCanceledException) { RestoreState(before); throw; }
        finally { pollGate.Release(); }
    }
    public static IReadOnlyList<HidDeviceInfo> SelectCollections(int vid, int pid, IReadOnlyList<HidDeviceInfo> ifaces)
    {
        if (vid is < 0 or > 65535 || !VendorIds.Contains((ushort)vid)) return [];
        if (vid == 0x3837 && !IsNewMouse(pid) && !IsMcTarget(pid) && !IsHeadset(pid) && !IsG3V2(pid) || vid is 0xa8a5 or 0xa8a4 && !IsG7Family(vid, pid) || vid == 0x2023 && !IsA5(pid) || vid == 0x3837 && pid == 0x6044) return [];
        IEnumerable<HidDeviceInfo> cols = ifaces.Where(d => d.UsagePage >= 0xff00);
        if (vid == 0xa8a5 && pid == G7FamilyPid) cols = cols.Where(d => d.UsagePage == 0xff01);
        // The BatteryTray ids of the family: only the FF01:0010 collection its source asks.
        else if (vid is 0xa8a5 or 0xa8a4) cols = cols.Where(d => d.UsagePage == 0xff01 && d.Usage == 0x0010);
        else if (vid == 0x2023) cols = cols.Where(d => d.UsagePage == 0xffff);
        else if (pid == 0x6045) cols = cols.Where(d => d.UsagePage == 0xff90 && d.Usage == 1);
        // V9 Turbo Headset / V9 Turbo: only the two 64-byte vendor collections carry the read
        else if (IsV9TurboBare(pid)) cols = cols.Where(d => d.UsagePage is 0xff90 or 0xff82 && d.Usage == 1).OrderBy(d => d.UsagePage != 0xff90);
        // the R9's ff07:0222 collection is the only one that answered (measured, #618)
        else if (pid == R9Pid) cols = cols.Where(d => d.UsagePage == 0xff07 && d.Usage == 0x0222);
        else if (IsHeadset(pid)) cols = cols.OrderBy(d => d.UsagePage != 0xff00);
        else if (vid == 0x3837 && IsG3V2(pid)) cols = cols.Where(d => d.UsagePage == 0xff01 && d.Usage == 0x0010);
        else if (vid == 0x3837 && IsAnyInterface3837(pid)) cols = cols.Where(d => d.UsagePage == 0xff01 && d.Usage == 1);
        else if (vid == 0x3837) cols = cols.Where(d => d.InterfaceNumber == 2 && d.UsagePage == McTargetPage(pid) && d.Usage == 1);
        else cols = cols.OrderBy(d => d.UsagePage != 0xff01).ThenBy(d => d.Usage != 1);
        return cols.ToArray();
    }
    private async Task<IReadOnlyList<DeviceStatus>> PollCore(CancellationToken token)
    {
        var infos = new List<HidDeviceInfo>();
        foreach (ushort vid in VendorIds)
        {
            token.ThrowIfCancellationRequested();
            try { infos.AddRange(transport.Enumerate(vid).Where(i => i.VendorId == vid)); }
            catch (Exception e) when (e is not OperationCanceledException) { Note("enumerate: " + e.Message); }
        }
        token.ThrowIfCancellationRequested(); if (infos.Count == 0) return [];
        var found = new Dictionary<string, List<(int Level, bool Charging, int Pid, int Model)>>(StringComparer.Ordinal);
        foreach (var group in infos.GroupBy(i => (Vid: i.VendorId, Pid: i.ProductId)))
        {
            token.ThrowIfCancellationRequested(); int vid = group.Key.Vid, pid = group.Key.Pid; var ifaces = group.ToArray();
            if (vid == 0x3837 && pid == 0x6044) continue;
            string key = DeviceKey(vid, pid); kinds[key] = IsHeadset(pid) ? "headset" : IsMcKeyboard(pid) ? "keyboard" : "mouse";
            string product = (ifaces[0].Product ?? "").Trim();
            if (vid == 0x3837 && !IsNewMouse(pid) && !IsMcTarget(pid) && !IsHeadset(pid) && !IsG3V2(pid)) { Note($"[MCHOSE] vid={vid:x4} pid={pid:x4}: legacy mouse query held; no sourced target for this product"); continue; }
            if (product.Length != 0 && (!names.ContainsKey(key) || product.Contains('+'))) names[key] = product;
            if (vid is 0xa8a5 or 0xa8a4 && !IsG7Family(vid, pid) || vid == 0x2023 && !IsA5(pid)) continue;
            var cols = SelectCollections(vid, pid, ifaces);
            if (cols.Count == 0) { Note($"[MCHOSE] vid={vid:x4} pid={pid:x4}: no sourced control collection"); continue; }
            void Add(int level, bool charging, int model = 0)
            { if (!found.TryGetValue(key, out var readings)) found[key] = readings = []; readings.Add((level, charging, pid, model)); }
            foreach (var d in cols)
            {
                Note($"[MCHOSE] vid={vid:x4} pid={pid:x4} product='{product}' iface={d.InterfaceNumber} usage={d.UsagePage:x4}:{d.Usage:x4}");
                if (vid is 0xa8a5 or 0xa8a4 && pid == T520Pid)
                {
                    // -1: charging at a reported 100 %, which the T520 Max sends before it is full (no level shown)
                    var got = await ReadGuarded(() => ReadT520(d.Path, token), token).ConfigureAwait(false);
                    if (got is { } reading) Add(reading.Charging && reading.Level == 100 ? -1 : reading.Level, reading.Charging);
                }
                else if (vid is 0xa8a5 or 0xa8a4 || vid == 0x3837 && IsG3V2(pid))
                { var got = await ReadGuarded(() => ReadG7(d.Path, token), token).ConfigureAwait(false); if (got is { } reading) Add(reading.Level, reading.Charging); }
                else if (vid == 0x2023)
                { var got = await ReadGuarded(() => ReadA5(d.Path, token), token).ConfigureAwait(false); if (got is { } reading) Add(reading.Level, reading.Charging); }
                else if (vid == 0x3837 && IsMcTarget(pid))
                { var got = await ReadGuarded(() => ReadMc(d.Path, token, pid), token).ConfigureAwait(false); if (got is { } reading) Add(reading.Level, reading.Charging); }
                else if (IsHeadset(pid))
                {
                    var got = await ReadGuarded(() => readerOverrides?.Headset is { } reader ? reader(d.Path, pid, token) : ReadHeadset(d.Path, pid, token), token).ConfigureAwait(false);
                    if (got is { } reading) { if (reading.Level is int level) Add(level, reading.Charging); break; }
                }
                else
                {
                    var got = await ReadGuarded(() => readerOverrides?.Collection is { } reader ? reader(d.Path, token) : ReadCollection(d.Path, token, vid == 0x3837), token).ConfigureAwait(false);
                    if (got is { } reading)
                    {
                        // an L7 Ultra / Ultra+ receiver saying the mouse is not linked: no level (its other collections are not asked)
                        if (ReportsMouseUnlinked(pid, reading.Model, reading.Flags)) { Note($"    mouse 0x{reading.Model:x4} not linked (flags 0x{reading.Flags:x2}): no level"); break; }
                        models[key] = reading.Model; Add(reading.Level, reading.Charging != 0, reading.Model);
                    }
                }
                token.ThrowIfCancellationRequested(); if (found.TryGetValue(key, out var done) && done.Count != 0) break;
            }
        }
        var output = new List<DeviceStatus>();
        foreach (var row in found)
        {
            var reading = row.Value.OrderBy(r => !r.Charging).First(); int? level = reading.Level < 0 ? null : reading.Level;
            if (row.Key == DeviceKey(0xa8a5, 0x2255))
            { level = SmoothG7(reading.Level, reading.Charging); Note($"    G7 raw={reading.Level}% smoothed={(level is null ? "waiting for a usable reading" : level + "%")}"); }
            token.ThrowIfCancellationRequested(); last[row.Key] = new(level, reading.Charging, clock.UnixSeconds);
            // the K87 V3 keyboard only relays a level while it is awake: a keypress refreshes it
            bool wake = IsMcKeyboard(reading.Pid); if (wake) wakeKeys.Add(row.Key);
            output.Add(new(row.Key, DisplayName(row.Key), level, reading.Charging, true, Name, Kind: kinds.GetValueOrDefault(row.Key, "mouse"), WakeOnInput: wake));
        }
        double now = clock.UnixSeconds;
        foreach (var row in last)
            if (!found.ContainsKey(row.Key) && now - row.Value.When < 300)
                // a K87 that stopped answering keeps its input-triggered refresh (review on #688)
                output.Add(new(row.Key, DisplayName(row.Key), row.Value.Level, row.Value.Charging, false, Name, Kind: kinds.GetValueOrDefault(row.Key, "mouse"), WakeOnInput: wakeKeys.Contains(row.Key)));
        token.ThrowIfCancellationRequested(); return output;
    }
}
