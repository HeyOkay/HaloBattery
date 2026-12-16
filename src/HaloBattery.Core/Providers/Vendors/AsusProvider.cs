using System.ComponentModel;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers.Generic;
using HaloBattery.Core.Transport;

namespace HaloBattery.Core.Providers.Vendors;

public enum AsusReplyKind { Mouse, Pairs, OmniMouse, OmniKeyboard, DirectKeyboard }
public sealed record AsusObservationHooks
{
    public Action<byte[], byte[]>? Body { get; init; }
    public Action<string, string, (int Level, bool Charging, string Approx)>? Keep { get; init; }
}

public sealed partial class AsusProvider : IDeviceProvider
{
    private readonly IHidTransport transport;
    private readonly IClock clock;
    private readonly IGenericHidReportCaps? reportCaps;
    private readonly bool nativeWriteErrorsAsNegative;
    private readonly AsusObservationHooks? observationHooks;
    private readonly SemaphoreSlim pollGate = new(1, 1);
    private readonly List<string> diagnostics = [];
    private readonly Dictionary<string, bool> settled = new(StringComparer.Ordinal);
    public string Name => "asus";
    public IReadOnlyList<string> Diagnostics => diagnostics.ToArray();
    public AsusProvider(IHidTransport transport, IClock? clock = null, IGenericHidReportCaps? reportCaps = null,
        bool? nativeWriteErrorsAsNegative = null, AsusObservationHooks? observationHooks = null)
    {
        ArgumentNullException.ThrowIfNull(transport); this.transport = transport; this.clock = clock ?? new SystemClock();
        this.reportCaps = reportCaps ?? (transport is HidApiNative or HidEnumerationCache ? new GenericWindowsReportCaps() : null);
        this.nativeWriteErrorsAsNegative = nativeWriteErrorsAsNegative ?? transport is HidApiNative;
        this.observationHooks = observationHooks;
    }
    public IReadOnlyDictionary<string, bool> SnapshotSettled() => new Dictionary<string, bool>(settled, StringComparer.Ordinal);
    private static bool IsIo(Exception e) => e is IOException or ArgumentException or Win32Exception;
    private void Note(string line) => diagnostics.Add(line);
    private static void Close(IHidDevice? dev) { if (dev is not null) try { dev.Dispose(); } catch (Exception) { } }
    private static string Hex(byte[] data, int limit) => string.Join(" ", data.Take(limit).Select(b => b.ToString("x2")));
    private T? Parsed<T>(byte[]? response, Func<byte[], T?> parse) where T : struct
    {
        if (response is null) return null;
        T? result = parse(response);
        if (result is null) Note("    battery 0 and not charging (standby), or out of range");
        return result;
    }
    private async ValueTask Delay(int milliseconds, CancellationToken token)
    { token.ThrowIfCancellationRequested(); await clock.DelayAsync(TimeSpan.FromMilliseconds(milliseconds), token).ConfigureAwait(false); token.ThrowIfCancellationRequested(); }
    /// <summary>The pause before a mouse's FF AA is resent (Ask in AsusProvider.Readers.cs).</summary>
    public const int WakeRetryMilliseconds = 40;
    // Ask runs synchronously on the poll's thread (its callers are synchronous); the injected clock keeps tests instant.
    private void WakeDelay(CancellationToken token) => Delay(WakeRetryMilliseconds, token).AsTask().GetAwaiter().GetResult();
    private static byte[] Receive(IHidDevice dev, int length, int timeout, CancellationToken token)
    { token.ThrowIfCancellationRequested(); var r = dev.Read(length, timeout); token.ThrowIfCancellationRequested(); return r; }
    private int Send(IHidDevice dev, byte[] request, bool feature, CancellationToken token)
    {
        token.ThrowIfCancellationRequested(); int n;
        // Python native adapter returns -1 on failed native sends. Frozen C#
        // HidApiNative exposes IOException instead. Preserve raw injected errors,
        // and reconstruct negative results only for an explicitly known backend.
        try { n = feature ? dev.SendFeatureReport(request) : dev.Write(request); }
        catch (IOException) when (nativeWriteErrorsAsNegative) { n = -1; }
        token.ThrowIfCancellationRequested(); return n;
    }
    private byte[] Body(byte[] response, int rid)
    {
        var body = RequestBody(response, rid);
        observationHooks?.Body?.Invoke(response.ToArray(), body.ToArray());
        return body;
    }
    private async Task<T> Guarded<T>(Func<Task<T>> operation, CancellationToken token, bool restoreOnCancel = false)
    {
        await pollGate.WaitAsync(token).ConfigureAwait(false);
        var before = restoreOnCancel ? new Dictionary<string, bool>(settled, StringComparer.Ordinal) : null;
        try { var result = await operation().ConfigureAwait(false); token.ThrowIfCancellationRequested(); return result; }
        catch (OperationCanceledException)
        {
            if (before is not null) { settled.Clear(); foreach (var row in before) settled[row.Key] = row.Value; }
            throw;
        }
        finally { pollGate.Release(); }
    }
    public Task<IReadOnlyList<DeviceStatus>> PollAsync(CancellationToken cancellationToken = default) =>
        Guarded(() => PollCore(cancellationToken), cancellationToken, restoreOnCancel: true);
    public Task<byte[]?> AskAsync(byte[] path, byte[] request, AsusReplyKind wanted, int length, CancellationToken cancellationToken = default) =>
        Guarded(() => Task.FromResult(Ask(path, request, wanted, length, cancellationToken)), cancellationToken);
    public Task<(int Level, bool Charging, string Approx)?> ReadMouseAsync(byte[] path, int scale, CancellationToken cancellationToken = default) =>
        Guarded(() => Task.FromResult(ReadMouse(path, scale, cancellationToken)), cancellationToken);
    public Task<(int Level, bool? Charging)?> ReadHeadsetAsync(byte[] path, bool tufH3 = false, CancellationToken cancellationToken = default) =>
        Guarded(() => ReadHeadset(path, tufH3, cancellationToken), cancellationToken);
    public Task<(int Level, bool? Charging)?> SettleChargingAsync(byte[] path, bool tufH3, (int Level, bool? Charging)? result, CancellationToken cancellationToken = default) =>
        Guarded(() => SettleCharging(path, tufH3, result, cancellationToken), cancellationToken, restoreOnCancel: true);
    public Task<IReadOnlyList<(string Name, string Kind, (int Level, bool Charging, string Approx) Reading)>> PollOmniAsync(IReadOnlyList<HidDeviceInfo> infos, CancellationToken cancellationToken = default) =>
        Guarded(() => Task.FromResult(PollOmni(infos, cancellationToken)), cancellationToken);
    public Task<(IReadOnlyList<(string Name, string Kind, (int Level, bool Charging, string Approx) Reading)> Readings, IReadOnlySet<string> KeyboardReceivers)> PollSpeedNovaKeyboardAsync(IReadOnlyList<HidDeviceInfo> infos, CancellationToken cancellationToken = default) =>
        Guarded(() => Task.FromResult(PollSpeedNovaKeyboard(infos, cancellationToken)), cancellationToken);

    private async Task<IReadOnlyList<DeviceStatus>> PollCore(CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        diagnostics.Clear(); IReadOnlyList<HidDeviceInfo> infos;
        try { infos = transport.Enumerate(VendorId); }
        catch (Exception e) when (e is not OperationCanceledException) { Note("enumerate: " + e.Message); return []; }
        token.ThrowIfCancellationRequested();
        var found = new Dictionary<string, (int Level, bool Charging, string Approx)>(StringComparer.Ordinal);
        var kinds = new Dictionary<string, string>(StringComparer.Ordinal);
        void Keep(string name, string kind, (int Level, bool Charging, string Approx) reading)
        {
            if (!found.TryGetValue(name, out var old) || reading.Charging && !old.Charging) { found[name] = reading; kinds[name] = kind; }
            observationHooks?.Keep?.Invoke(name, kind, reading);
        }
        foreach (var d in infos)
        {
            token.ThrowIfCancellationRequested();
            if (!Known.TryGetValue(d.ProductId, out var model) || d.InterfaceNumber != MouseInterface(d.ProductId) || d.UsagePage < 0xff00) continue;
            Note($"[ASUS] {model.Name} pid={d.ProductId:x4} usage={d.UsagePage:x4}:{d.Usage:x4}");
            bool cells = d.ProductId == StrixCarryPid;
            var reading = ReadMouse(d.Path, model.Scale, token, cells ? StrixCarryLevelAt : 4, cells);
            if (reading is { } got)
            {
                Note($"  -> {(got.Approx.Length != 0 ? got.Approx : got.Level + "%")}{(got.Charging ? " charging" : "")}");
                Keep(model.Name, "mouse", got);
            }
        }
        // ROG keyboards on their own dongle (#693): only the FF00:0001 vendor collection.
        foreach (var d in infos)
        {
            token.ThrowIfCancellationRequested();
            if (!DirectKeyboards.TryGetValue(d.ProductId, out var keyboard) || d.UsagePage != DirectKeyboardPage || d.Usage != 1) continue;
            Note($"[ASUS] {keyboard} pid={d.ProductId:x4} if={d.InterfaceNumber} usage={d.UsagePage:x4}:{d.Usage:x4}");
            int levelAt = DirectKeyboardLevelAt(d.ProductId);
            var reading = Parsed(Ask(d.Path, [0, 0x12, 1], AsusReplyKind.DirectKeyboard, 65, token), r => ParseDirectKeyboard(r, levelAt));
            if (reading is not { } got) continue;
            Note($"  -> {got.Level}%{(got.Charging ? " charging" : "")}");
            Keep(keyboard, "keyboard", got);
        }
        var speedNova = PollSpeedNovaKeyboard(infos, token);
        foreach (var d in infos)
        {
            token.ThrowIfCancellationRequested(); byte[] request; AsusReplyKind wanted;
            if (d.ProductId == 0x1ad0)
            {
                if (speedNova.KeyboardReceivers.Contains(Instance(d.Path)) || d.InterfaceNumber != 2 || d.UsagePage != 0xff01 || d.Usage != 1 ||
                    !System.Text.Encoding.UTF8.GetString(d.Path).Contains("mi_02&col03", StringComparison.OrdinalIgnoreCase)) continue;
                request = [3, 0x12, 7]; wanted = AsusReplyKind.OmniMouse;
            }
            else if (d.ProductId == 0x1c69)
            {
                if (d.InterfaceNumber != 0 || d.UsagePage < 0xff00) continue;
                request = [0, 0x12, 7]; wanted = AsusReplyKind.Mouse;
            }
            else continue;
            string name = (d.Product ?? "").Contains("EXTREME", StringComparison.OrdinalIgnoreCase) ? "ROG Harpe II Extreme" : "ROG Harpe II Ace";
            Note($"[ASUS] {name} pid={d.ProductId:x4}");
            byte[]? response = Ask(d.Path, request, wanted, 64, token);
            var reading = Parsed(response, r => wanted == AsusReplyKind.OmniMouse ? ParseOmniMouse(r) : ParseReply(r, 1));
            if (reading is { } got) Keep(name, "mouse", got);
        }
        foreach (var item in speedNova.Readings)
        {
            Note($"  -> {item.Name}: {item.Reading.Level}%{(item.Reading.Charging ? " charging" : "")}");
            Keep(item.Name, item.Kind, item.Reading);
        }
        foreach (var item in PollOmni(infos, token))
        {
            Note($"  -> {item.Name}: {item.Reading.Level}%{(item.Reading.Charging ? " charging" : "")}");
            Keep(item.Name, item.Kind, item.Reading);
        }
        var output = new List<DeviceStatus>();
        foreach (var row in found)
        {
            string key = "asus:" + row.Key.ToLowerInvariant().Replace(' ', '-'); var r = row.Value;
            output.Add(new(key, row.Key, r.Level, r.Charging, true, Name, r.Approx, Kind: kinds[row.Key],
                UiMessage: r.Approx.Length != 0 ? "state.approx" : "",
                UiParams: r.Approx.Length != 0 ? new Dictionary<string, object?> { ["level"] = r.Level, ["charging"] = r.Charging } : new Dictionary<string, object?>()));
        }
        foreach (bool tufH3 in new[] { false, true })
        {
            string name = tufH3 ? "TUF Gaming H3 Wireless" : "ROG Strix Go 2.4";
            var hinfos = infos.Where(i => tufH3 ? i.ProductId == 0x1963 : i.ProductId is 0x18d6 or 0x18d7).ToArray();
            if (hinfos.Length == 0) continue;
            HidDeviceInfo? chosen = null;
            foreach (var d in hinfos)
            {
                token.ThrowIfCancellationRequested(); int? length = reportCaps?.Get(d.Path)?.Feature; token.ThrowIfCancellationRequested();
                if (length is null or >= 64) { chosen = d; break; }
                Note($"  {name} {d.UsagePage:x4}:{d.Usage:x4} feature={length}: too short; skipped");
            }
            if (chosen is null) { Note($"[ASUS] {name}: no collection with a 64-byte feature report"); continue; }
            Note($"[ASUS] {name} pid={chosen.ProductId:x4} usage={chosen.UsagePage:x4}:{chosen.Usage:x4}");
            var reading = await ReadHeadset(chosen.Path, tufH3, token).ConfigureAwait(false);
            if (tufH3) reading = await SettleCharging(chosen.Path, true, reading, token).ConfigureAwait(false);
            if (reading is not { } got) continue;
            bool? charging = chosen.ProductId == 0x18d7 ? true : got.Charging;
            Note($"  -> {got.Level}%{(charging == true ? " charging" : "")}{(charging is null ? " (charging unknown)" : "")}");
            output.Add(new("asus:" + name.ToLowerInvariant().Replace(' ', '-'), name, got.Level, charging ?? false, true, Name, Kind: "headset", ChargingKnown: charging.HasValue));
        }
        // The ROG Pelta headset (#199) and the ROG Delta II receivers (#800), one icon per receiver
        // id: their own collection rule (usage page FF00); each keeps its icon without a level when
        // no collection answers. A silent collection does not stop the search (8ddcdb19, PR #709
        // review). Only collections of the same receiver id are tried, so a silent receiver never
        // shows another receiver's reading (PR #818 review).
        foreach (var (productId, (headsetName, key, fallback)) in PeltaHeadsets)
        {
            var pelta = infos.Where(i => i.ProductId == productId).ToArray();
            if (pelta.Length == 0) continue;
            int? level = null; bool? charging = null;
            var candidates = pelta.Where(i => i.UsagePage == 0xff00).ToArray();
            // The Delta II tries its FF00:0001 collection first (the Pelta order stays as listed).
            if (fallback) candidates = candidates.OrderBy(i => i.Usage == 1 ? 0 : 1).ToArray();
            if (candidates.Length == 0) Note($"[ASUS] {headsetName} pid={pelta[0].ProductId:x4}: no 0xFF00 vendor collection");
            foreach (var d in candidates)
            {
                token.ThrowIfCancellationRequested();
                Note($"[ASUS] {headsetName} pid={d.ProductId:x4} usage={d.UsagePage:x4}:{d.Usage:x4}");
                if (ReadPelta(d.Path, fallback, token) is { Level: not null } got) { level = got.Level; charging = got.Charging; break; }
            }
            output.Add(new(key, headsetName, level, charging ?? false, true, Name, Kind: "headset", ChargingKnown: charging.HasValue));
        }
        token.ThrowIfCancellationRequested(); return output;
    }
}
