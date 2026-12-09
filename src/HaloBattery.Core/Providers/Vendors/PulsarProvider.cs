using System.ComponentModel;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers.Generic;
using HaloBattery.Core.Providers.Vendors.Pulsar;
using HaloBattery.Core.Providers.Vendors.Shared;
using HaloBattery.Core.Transport;

namespace HaloBattery.Core.Providers.Vendors;

public sealed record PulsarCachedReading(string Name, int Level, bool Charging, double When, string Kind);
public sealed record PulsarSnapshotState(IReadOnlyDictionary<string, PulsarCachedReading> Last, IReadOnlyDictionary<string, string> Models,
    IReadOnlyDictionary<string, string> Aliases, IReadOnlySet<string> ViaCable, IReadOnlyDictionary<string, int?> Caps);
public sealed partial class PulsarProvider : IDeviceProvider, IRefreshIntervalProvider
{
    private readonly IHidTransport transport;
    private readonly IClock clock;
    private readonly bool nativeWriteErrorsAsNegative;
    private readonly CompXProtocol compx;
    private readonly BitMouseProtocol bitmouse;
    private readonly SemaphoreSlim pollGate = new(1, 1);
    private readonly List<string> diagnostics = [];
    private readonly Dictionary<string, PulsarCachedReading> last = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> models = new(StringComparer.Ordinal);
    private Dictionary<string, string> aliases = new(StringComparer.Ordinal);
    private readonly HashSet<string> viaCable = new(StringComparer.Ordinal);
    public string Name => "pulsar";
    /// <summary>#604: 15 s while a Redragon M916 Pro 4K receiver is enumerated, else null.</summary>
    public double? RefreshInterval { get; private set; }
    public IReadOnlyList<string> Diagnostics => diagnostics.ToArray();
    public IReadOnlyDictionary<string, string> LegacyKeyAliases => new Dictionary<string, string>(aliases, StringComparer.Ordinal);
    public PulsarProvider(IHidTransport transport, IClock? clock = null, IGenericHidReportCaps? caps = null,
        bool? nativeWriteErrorsAsNegative = null, Func<double>? monotonic = null)
    {
        ArgumentNullException.ThrowIfNull(transport); this.transport = transport; this.clock = clock ?? new SystemClock();
        this.nativeWriteErrorsAsNegative = nativeWriteErrorsAsNegative ?? transport is HidApiNative;
        // Instance-owned cache has the Python helper's exact path/null semantics.
        // Future consumers may explicitly share this reusable helper only with a
        // common serialized transaction owner; rollback must not erase others.
        compx = new CompXProtocol(caps);
        bitmouse = new BitMouseProtocol(transport, clock, this.nativeWriteErrorsAsNegative, monotonic);
    }
    public PulsarSnapshotState SnapshotState() => new(new Dictionary<string, PulsarCachedReading>(last, StringComparer.Ordinal),
        new Dictionary<string, string>(models, StringComparer.Ordinal), new Dictionary<string, string>(aliases, StringComparer.Ordinal), new HashSet<string>(viaCable, StringComparer.Ordinal), compx.SnapshotCaps());
    private void Restore(PulsarSnapshotState state)
    {
        last.Clear(); foreach (var item in state.Last) last[item.Key] = item.Value;
        models.Clear(); foreach (var item in state.Models) models[item.Key] = item.Value;
        aliases = new(state.Aliases, StringComparer.Ordinal); viaCable.Clear(); viaCable.UnionWith(state.ViaCable); compx.RestoreCaps(state.Caps);
    }
    private void Note(string line) => diagnostics.Add(line);
    private static bool IsIo(Exception e) => e is IOException or ArgumentException or Win32Exception;
    private static string Hex(byte[] data, int length = 32) => string.Join(" ", data.Take(length).Select(b => b.ToString("x2")));
    private static string LengthText(int? length) => length?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "None";
    private static void Close(IHidDevice? dev) { if (dev is not null) try { dev.Dispose(); } catch (Exception) { } }
    private int Send(IHidDevice dev, byte[] request, bool feature, CancellationToken token)
    {
        token.ThrowIfCancellationRequested(); int result;
        try { result = feature ? dev.SendFeatureReport(request) : dev.Write(request); }
        catch (IOException) when (nativeWriteErrorsAsNegative) { result = -1; }
        token.ThrowIfCancellationRequested(); return result;
    }
    private static byte[] Read(IHidDevice dev, int length, int timeout, CancellationToken token)
    { token.ThrowIfCancellationRequested(); var reply = dev.Read(length, timeout); token.ThrowIfCancellationRequested(); return reply; }
    private async ValueTask Delay(double seconds, CancellationToken token)
    { token.ThrowIfCancellationRequested(); await clock.DelayAsync(TimeSpan.FromSeconds(seconds), token).ConfigureAwait(false); token.ThrowIfCancellationRequested(); }
    private async Task<T> Guarded<T>(Func<Task<T>> operation, CancellationToken token)
    {
        await pollGate.WaitAsync(token).ConfigureAwait(false); var before = SnapshotState();
        try { token.ThrowIfCancellationRequested(); var result = await operation().ConfigureAwait(false); token.ThrowIfCancellationRequested(); return result; }
        catch (OperationCanceledException) { Restore(before); throw; }
        finally { pollGate.Release(); }
    }
    public Task<IReadOnlyList<DeviceStatus>> PollAsync(CancellationToken cancellationToken = default) => Guarded(() => PollCore(cancellationToken), cancellationToken);
    public Task<byte[]?> QueryAsync(byte[] path, byte[]? request = null, PulsarQueryKind kind = PulsarQueryKind.Power, CancellationToken cancellationToken = default) => Guarded(() => Query(path, request, kind, cancellationToken), cancellationToken);
    public Task<int?> QuerySonixAsync(byte[] path, CancellationToken cancellationToken = default) => Guarded(() => QuerySonix(path, cancellationToken), cancellationToken);
    public Task<IReadOnlyList<DeviceStatus>> PollSonixAsync(CancellationToken cancellationToken = default) => Guarded(() => PollSonix(cancellationToken), cancellationToken);
    public Task<string> ModelAsync(string key, byte[] path, string link, CancellationToken cancellationToken = default) => Guarded(() => Model(key, path, link, cancellationToken), cancellationToken);
    public HidDeviceInfo? Pick(IReadOnlyList<HidDeviceInfo> infos, CancellationToken cancellationToken = default)
    {
        pollGate.Wait(cancellationToken); var before = compx.SnapshotCaps();
        try { var result = PickCore(infos, cancellationToken); cancellationToken.ThrowIfCancellationRequested(); return result; }
        catch (OperationCanceledException) { compx.RestoreCaps(before); throw; }
        finally { pollGate.Release(); }
    }
    private HidDeviceInfo? PickCore(IReadOnlyList<HidDeviceInfo> infos, CancellationToken token)
    {
        var control = infos.Where(d => d.UsagePage == 0xff02 && d.Usage == 2).ToArray();
        foreach (var d in control.Concat(infos))
        {
            int? length = compx.OutputLength(d.Path, token);
            if (length is null or 17)
            {
                if (control.Length == 0) Note($"  no control collection; using iface={d.InterfaceNumber} {d.UsagePage:x4}:{d.Usage:x4} (output={LengthText(compx.OutputLength(d.Path, token))})");
                return d;
            }
            Note($"  {d.UsagePage:x4}:{d.Usage:x4} output={LengthText(compx.OutputLength(d.Path, token))} cannot take a 17-byte frame; skipped");
        }
        if (control.Length != 0) return control[0];
        Note($"  no interface 1 collection; falling back to the first of {infos.Count}"); return infos.FirstOrDefault();
    }
    private async Task<IReadOnlyList<DeviceStatus>> PollCore(CancellationToken token)
    {
        token.ThrowIfCancellationRequested(); diagnostics.Clear(); RefreshInterval = null; var output = (await PollSonix(token).ConfigureAwait(false)).ToList();
        double now = clock.UnixSeconds; var found = new HashSet<string>(StringComparer.Ordinal); var present = new HashSet<string>(StringComparer.Ordinal); var currentAliases = new Dictionary<string, string>(StringComparer.Ordinal);
        var protocols = Pids.ToDictionary(v => v.Key, v => v.Value.ToDictionary(p => p.Key, p => p.Value));
        foreach (var item in BitMouseProtocol.Pids)
        { if (!protocols.TryGetValue(item.Key.Vid, out var pids)) protocols[item.Key.Vid] = pids = []; pids[item.Key.Pid] = item.Value; }
        foreach (var vendor in protocols)
        {
            token.ThrowIfCancellationRequested(); IReadOnlyList<HidDeviceInfo> infos;
            try { infos = transport.Enumerate(vendor.Key); }
            catch (Exception e) when (e is not OperationCanceledException) { Note($"enumerate({vendor.Key:x4}): {e.Message}"); continue; }
            token.ThrowIfCancellationRequested();
            foreach (var product in vendor.Value)
            {
                ushort vid = vendor.Key, pid = product.Key; var mine = infos.Where(d => d.ProductId == pid).ToArray(); if (mine.Length == 0) continue;
                bool redragon4k = IsRedragon4k(vid, pid);
                // The refresh re-reads every receiver this provider covers,
                // so it is slower than the ATK N9 Pro's single serial port.
                if (redragon4k) RefreshInterval = RedragonRefresh;
                string key = $"pulsar:{vid:x4}{pid:x4}"; present.Add(key); bool isBitMouse = BitMouseProtocol.Pids.ContainsKey((vid, pid));
                // #604: only the CompX report-8 collection, never the feature-only FF04 one.
                var d = redragon4k ? mine.FirstOrDefault(x => x.UsagePage == 0xff02 && x.Usage == 2 && compx.OutputLength(x.Path, token) is null or >= CompXProtocol.PayloadLength)
                    : isBitMouse ? BitMouseProtocol.Pick(mine) : PickCore(mine, token);
                if (d is null) { Note($"[Pulsar] pid={vid:x4}:{pid:x4}: no collection to read among {mine.Length}"); continue; }
                string name = product.Value;
                if (vid == 0x3554 && pid == 0xf5d5 && (d.Product ?? "").ToUpperInvariant().Contains("TSG", StringComparison.Ordinal)) name = "Taidu TSG808";
                Note($"[Pulsar] pid={vid:x4}:{pid:x4} '{name}' iface={d.InterfaceNumber} {d.UsagePage:x4}:{d.Usage:x4} output={LengthText(compx.OutputLength(d.Path, token))}");
                byte[]? reply = null; (int Level, bool Charging)? parsed;
                if (isBitMouse) parsed = await bitmouse.ReadPowerAsync(d.Path, diagnostics, token).ConfigureAwait(false);
                else
                {
                    reply = await Query(d.Path, null, PulsarQueryKind.Power, token).ConfigureAwait(false); parsed = CompXProtocol.ParsePower(reply);
                    // Same-target source accepts only a boolean charging flag and
                    // refuses level 0 (mouse-api.js readBattery: level < 1).
                    if (redragon4k && parsed is { } redragon && (reply![7] is not (0 or 1) || redragon.Level < 1)) parsed = null;
                }
                token.ThrowIfCancellationRequested();
                if (parsed is not { } reading) { if (reply is null || reply.Length == 0) Note("    no reply (asleep, or the mouse is idle)"); continue; }
                if (CompXProtocol.VoltageMv(reply) is int mv && mv != 0) Note($"  {mv} mV");
                if (vid == 0x3710 && ModelPids.TryGetValue(pid, out string? link)) name = await Model(key, d.Path, link, token).ConfigureAwait(false) is { Length: > 0 } modelName ? modelName : name;
                string kind = Kinds.TryGetValue((vid, pid), out var icon) ? icon : "mouse";
                if (ReceiverOf.TryGetValue(key, out string? receiver))
                { currentAliases[key] = receiver; key = receiver; output.RemoveAll(s => s.Key == key); viaCable.Add(key); }
                else if (currentAliases.ContainsValue(key)) continue;
                else viaCable.Remove(key);
                token.ThrowIfCancellationRequested(); last[key] = new(name, reading.Level, reading.Charging, now, kind); found.Add(key);
                output.Add(new(key, name, reading.Level, reading.Charging, true, Name, Kind: kind));
            }
        }
        aliases = currentAliases;
        foreach (var entry in last.ToArray())
        {
            token.ThrowIfCancellationRequested(); string key = entry.Key; var cached = entry.Value; if (found.Contains(key)) continue;
            string name = cached.Name; bool charging = cached.Charging;
            if (viaCable.Contains(key))
            {
                ushort vid = Convert.ToUInt16(key.Substring(7, 4), 16), pid = Convert.ToUInt16(key.Substring(11, 4), 16);
                if (Pids.TryGetValue(vid, out var ids) && ids.TryGetValue(pid, out string? receiverName)) name = receiverName;
                charging = false;
            }
            if (present.Contains(key))
            {
                // Source: providers/pulsar.py (#569). A mouse the receiver can no longer hear is
                // asleep, so its kept reading never keeps the charging flag (#109).
                Note($"[Pulsar] {name} did not answer; keeping {cached.Level}%{(charging ? " (was charging)" : "")} greyed (its receiver is still plugged in; asleep, not charging)");
                output.Add(new(key, name, cached.Level, false, false, Name, Kind: cached.Kind, WakeOnInput: true, Asleep: true));
            }
            else { last.Remove(key); viaCable.Remove(key); models.Remove(key); }
        }
        token.ThrowIfCancellationRequested(); return output;
    }
}
