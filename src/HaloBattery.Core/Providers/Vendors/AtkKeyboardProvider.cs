using System.ComponentModel;
using System.Diagnostics;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers.Generic;
using HaloBattery.Core.Transport;

namespace HaloBattery.Core.Providers.Vendors;

// Immutable providers/atk_keyboard.py + test_atk_keyboard.py/test_device_pr308_atk_keyboard.py.
// Named source: ATK HUB3.2.29 Evision keyboard-info.util-D8BvmqVT.js; captured V75X
// 04/sequence/1A battery ONLY, no session/setup writes. N75Pro407 adds receiver identity.
public sealed record AtkKeyboardObservationHooks(Action<ushort, IReadOnlyList<string>, ushort, ushort, IReadOnlyList<HidDeviceInfo>>? Found = null);
public sealed record AtkKeyboardSnapshot(int Sequence, (int Level, bool Charging)? Cached, double? Fresh, double? Tried, byte[]? Path, bool? Paused, string Label, long Revision);
public sealed class AtkKeyboardProvider : IBackgroundDeviceProvider, IDisposable
{
    // The other VGN / VXE receiver product strings on 320F:5088 read with the Evision 04 .. 1A battery command:
    // qu1ncky/BatteryTray src/providers/devices/keyboards.rs @0d0cb99 (BOARDS_5088; MIT, facts only), from
    // Wireless-Device-Battery-Monitor's list taken from VGN HUB's device table. Only the receiver strings are
    // taken (the cable id 5055 stays ATK V75X only) and each board gets its own key. They get the request,
    // 1 s reply window and typing gate the VGN N75 PRO answers here (PR #407); BatteryTray asks VGN boards
    // VGN HUB's way instead (zero word, argument 06, 2.5 s), which is not ported. Untested on hardware there
    // and in Halo. One receiver at a time: the cable, else the first matching 320F:5088 receiver in Windows'
    // list is watched and asked, even while that keyboard is idle or silent; any other one is only named in
    // Diagnostics (docs/protocols.md, "Delux M900 Pro and VGN N75 PRO"). Reading several needs per-receiver
    // activity, wake floors and state, and same-model receivers can't be paired with their own keyboard
    // collection by product string.
    // #847: the Reccazr R66's receiver answers this exchange (04 01 00 1A .. 57 00 = 87 %, from its owner), but it
    // reports only the generic product string "Wireless Gaming Keyboard", which other 320F:5088 boards can carry too.
    // So that receiver keeps its own name on the icon (never "Reccazr R66"), gets its own key, and a receiver with a
    // brand name is read before it (see PollCore), so a silent generic receiver can't take the one read slot.
    public const string GenericReceiver = "Wireless Gaming Keyboard";
    public static IReadOnlyDictionary<string, string> ProductNames { get; } = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["ATK V75X 2.4G Dongle"] = "ATK V75X", ["VGN N75 PRO 2.4G Dongle"] = "VGN N75 PRO",
        ["VGN S99 2.4G Dongle"] = "VGN S99", ["VGN V98 PRO 2.4G Dongle"] = "VGN V98 PRO", ["VGN V98pro V2 2.4G Dongle"] = "VGN V98 PRO V2",
        ["VGN VXE75 2.4G Dongle"] = "VGN VXE75", ["VGN VXE75 V2 2.4G Dongle"] = "VGN VXE75 V2", ["VXE V87 2.4G Dongle"] = "VXE V87", [GenericReceiver] = GenericReceiver
    };
    public static IReadOnlyDictionary<string, string> ProductKeys { get; } = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["ATK V75X"] = "atk_keyboard:320f:5088", ["VGN N75 PRO"] = "atk_keyboard:320f:5088:vgn-n75-pro",
        ["VGN S99"] = "atk_keyboard:320f:5088:vgn-s99", ["VGN V98 PRO"] = "atk_keyboard:320f:5088:vgn-v98-pro",
        ["VGN V98 PRO V2"] = "atk_keyboard:320f:5088:vgn-v98-pro-v2", ["VGN VXE75"] = "atk_keyboard:320f:5088:vgn-vxe75",
        ["VGN VXE75 V2"] = "atk_keyboard:320f:5088:vgn-vxe75-v2", ["VXE V87"] = "atk_keyboard:320f:5088:vxe-v87", [GenericReceiver] = "atk_keyboard:320f:5088:wireless-gaming-keyboard"
    };
    private readonly IHidTransport transport;
    private readonly Func<double> monotonic;
    private readonly IKeyboardActivityGate activity;
    private readonly bool nativeWriteErrorsAsNegative;
    private readonly AtkKeyboardObservationHooks? observationHooks;
    private readonly TimeSpan watchInterval;
    private readonly SemaphoreSlim pollGate = new(1, 1), watchGate = new(1, 1), wakeSignal = new(0, 1);
    private readonly CancellationTokenSource lifetime = new();
    private readonly object lifecycle = new();
    private readonly List<string> diagnostics = [];
    private int sequence;
    private (int Level, bool Charging)? cached;
    private double? fresh, tried;
    private byte[]? path;
    private bool? paused;
    private string label = "ATK V75X";
    private long revision;
    private bool watching, disposed;
    private IReadOnlyList<DeviceStatus> published = [];
    public string Name => "atk_keyboard";
    public IReadOnlyList<string> Diagnostics => diagnostics.ToArray();
    public TimeSpan BackgroundStallTimeout => TimeSpan.FromMinutes(3);
    public IKeyboardActivityGate Activity => activity;
    public AtkKeyboardProvider(IHidTransport transport, IClock? clock = null, IKeyboardActivityGate? activity = null, Func<double>? monotonicSeconds = null,
        TimeSpan? watchInterval = null, bool? nativeWriteErrorsAsNegative = null, AtkKeyboardObservationHooks? observationHooks = null)
    {
        this.transport = transport;
        monotonic = monotonicSeconds ?? (clock is null or SystemClock ? () => Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency : () => clock.UnixSeconds);
        this.activity = activity ?? new KeyboardActivityGate(monotonic);
        this.nativeWriteErrorsAsNegative = nativeWriteErrorsAsNegative ?? transport is HidApiNative;
        this.observationHooks = observationHooks; this.watchInterval = watchInterval ?? TimeSpan.FromSeconds(60);
        if (this.watchInterval <= TimeSpan.Zero || this.watchInterval > TimeSpan.FromMinutes(1)) throw new ArgumentOutOfRangeException(nameof(watchInterval));
    }
    public AtkKeyboardSnapshot SnapshotState() => new(sequence, cached, fresh, tried, path?.ToArray(), paused, label, revision);
    private void Restore(AtkKeyboardSnapshot s) { sequence = s.Sequence; cached = s.Cached; fresh = s.Fresh; tried = s.Tried; path = s.Path?.ToArray(); paused = s.Paused; label = s.Label; revision = s.Revision; }
    public static byte[] MakeRequest(int sequence) { var r = new byte[32]; r[0] = 4; r[1] = (byte)(sequence & 255); r[2] = checked((byte)(sequence >> 8)); r[3] = 0x1a; return r; }
    public static (int Level, bool Charging)? BatteryReply(ReadOnlySpan<byte> report, int sequence)
    {
        if (report.Length < 10 || report[0] != 4 || report[1] != (sequence & 255) || report[2] != (sequence >> 8) || report[3] != 0x1a || report[5] != 0 || report[6] != 0 || report[8] > 100 || report[9] > 2) return null;
        return (report[8], report[9] is 1 or 2);
    }
    private static bool IsIo(Exception e) => e is IOException or ArgumentException or Win32Exception;
    private static HidDeviceInfo[] Match(IReadOnlyList<HidDeviceInfo> infos, ushort pid, IReadOnlyList<string> products, ushort page = 0xff1c, ushort usage = 0x92)
    {
        var allowed = products.Select(KeyboardReceiverIdentity.CaseFold).ToHashSet(StringComparer.Ordinal);
        return infos.Where(d => d.VendorId == 0x320f && d.ProductId == pid && d.UsagePage == page && d.Usage == usage && d.Product is not null && allowed.Contains(KeyboardReceiverIdentity.CaseFold(KeyboardReceiverIdentity.Strip(d.Product)))).ToArray();
    }
    private IReadOnlyList<HidDeviceInfo> Found(IReadOnlyList<HidDeviceInfo> infos, ushort pid, IReadOnlyList<string> products, ushort page = 0xff1c, ushort usage = 0x92)
    {
        var result = Match(infos, pid, products, page, usage);
        observationHooks?.Found?.Invoke(pid, products, page, usage, result); return result;
    }
    private static string LabelOf(HidDeviceInfo receiver)
    { string product = KeyboardReceiverIdentity.Strip(receiver.Product!); return ProductNames.First(p => HidProductIdentity.CaseFoldEqualsAscii(product, p.Key)).Value; }
    // The one-receiver limit, said where the user looks: every eligible receiver that is not read this poll.
    private void NoteUnread(IEnumerable<HidDeviceInfo> receivers)
    { foreach (var r in receivers) diagnostics.Add($"  {LabelOf(r)} receiver also connected: not watched or asked (one 320f:5088 receiver is read at a time)"); }
    private void SelectLabel(string next)
    { if (label == next) return; cached = null; fresh = tried = null; paused = null; label = next; }
    private void Switch(byte[] next)
    { if (path is not null && path.AsSpan().SequenceEqual(next)) return; path = next.ToArray(); if (cached is { } old) cached = (old.Level, false); fresh = tried = null; }
    private DeviceStatus Status() { var value = cached ?? throw new InvalidOperationException("No ATK battery is cached."); return new(ProductKeys[label], label, value.Level, value.Charging, true, Name, Kind: "keyboard"); }
    private DeviceStatus IdleStatus(bool isPaused = true)
    {
        int? level = cached?.Level; string text = isPaused ? "" : level is not null ? $"{level}% (last known; no fresh reply)" : "battery not reported yet";
        return new(ProductKeys[label], label, level, false, false, Name, text, Kind: "keyboard", PollingPaused: isPaused);
    }
    private (int Level, bool Charging)? ReadCore(byte[] requestPath, CancellationToken token)
    {
        token.ThrowIfCancellationRequested(); sequence = sequence % 65535 + 1; int requestSequence = sequence; IHidDevice? dev = null;
        try
        {
            token.ThrowIfCancellationRequested(); dev = transport.OpenPath(requestPath); token.ThrowIfCancellationRequested();
            try { dev.Write(MakeRequest(requestSequence)); } catch (IOException) when (nativeWriteErrorsAsNegative) { }
            token.ThrowIfCancellationRequested(); double deadline = monotonic() + 1;
            while (monotonic() < deadline)
            {
                token.ThrowIfCancellationRequested(); var report = dev.Read(64, 100); token.ThrowIfCancellationRequested();
                if (BatteryReply(report, requestSequence) is { } answer) { diagnostics.Add($"  battery: {Convert.ToHexString(report.AsSpan(0, 10))} -> {answer.Level}%, charging={answer.Charging}"); return answer; }
            }
            diagnostics.Add("  no valid battery reply (asleep, off, or busy)");
        }
        catch (Exception e) when (IsIo(e)) { diagnostics.Add("  battery read: " + e.Message); }
        finally { if (dev is not null) try { dev.Dispose(); } catch { } }
        return null;
    }
    public async Task<(int Level, bool Charging)?> ReadAsync(byte[] requestPath, CancellationToken cancellationToken = default)
    {
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, lifetime.Token); await pollGate.WaitAsync(linked.Token).ConfigureAwait(false); var before = SnapshotState();
        try { var result = ReadCore(requestPath, linked.Token); linked.Token.ThrowIfCancellationRequested(); return result; }
        catch { Restore(before); throw; } finally { pollGate.Release(); }
    }
    private IReadOnlyList<DeviceStatus> PollCore(CancellationToken token)
    {
        var before = SnapshotState(); bool held = false;
        try
        {
            token.ThrowIfCancellationRequested(); diagnostics.Clear(); IReadOnlyList<HidDeviceInfo> infos;
            try { infos = transport.Enumerate(0x320f); } catch (Exception e) when (e is not OperationCanceledException) { diagnostics.Add("enumerate: " + e.Message); return []; }
            token.ThrowIfCancellationRequested();
            foreach (var d in Found(infos, 0x5055, ["ATK V75X"]))
            {
                SelectLabel("ATK V75X"); diagnostics.Add("[ATK V75X] 320f:5055 USB cable"); NoteUnread(Match(infos, 0x5088, ProductNames.Keys.ToArray()).Where(r => LabelOf(r) != "ATK V75X")); activity.Configure([]); activity.Close(); Switch(d.Path); paused = null;
                var answer = ReadCore(d.Path, token); token.ThrowIfCancellationRequested(); if (answer is null) return [IdleStatus(false)];
                cached = answer; revision++; return [Status()];
            }
            var receivers = Found(infos, 0x5088, ProductNames.Keys.ToArray()).OrderBy(r => LabelOf(r) == GenericReceiver ? 1 : 0).ToArray();
            foreach (var d in receivers)
            {
                string product = KeyboardReceiverIdentity.Strip(d.Product!);
                SelectLabel(LabelOf(d));
                diagnostics.Add($"[{label}] 320f:5088 2.4 GHz"); NoteUnread(receivers.Skip(1));
                activity.Configure(Found(infos, 0x5088, [product], 1, 6).Select(e => e.Path)); token.ThrowIfCancellationRequested(); Switch(d.Path);
                if (!activity.Start(token) || !activity.Active()) { token.ThrowIfCancellationRequested(); paused = true; diagnostics.Add("  queries paused: waiting for ATK keyboard activity"); return [IdleStatus()]; }
                token.ThrowIfCancellationRequested(); paused = false; double now = monotonic();
                if (fresh is double at && now - at is >= 0 and < 300) return [Status()];
                if (tried is double attempt && now - attempt is >= 0 and < 30) return [IdleStatus(false)];
                tried = now; var answer = ReadCore(d.Path, token); token.ThrowIfCancellationRequested(); if (answer is null) return [IdleStatus(false)];
                cached = answer; fresh = monotonic(); revision++; held = true; activity.Hold(300); token.ThrowIfCancellationRequested(); return [Status()];
            }
            cached = null; fresh = tried = null; path = null; activity.Configure([]); activity.Close(); token.ThrowIfCancellationRequested(); return [];
        }
        catch { Restore(before); if (held) try { activity.Hold(0); } catch { } throw; }
    }
    public async Task<IReadOnlyList<DeviceStatus>> PollAsync(CancellationToken cancellationToken = default)
    {
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, lifetime.Token); await pollGate.WaitAsync(linked.Token).ConfigureAwait(false); bool scoped = false; var before = SnapshotState();
        try
        {
            lock (lifecycle) { ObjectDisposedException.ThrowIf(disposed, this); if (watching) { linked.Token.ThrowIfCancellationRequested(); return published.ToArray(); } scoped = true; }
            var result = PollCore(linked.Token); linked.Token.ThrowIfCancellationRequested(); scoped = false; activity.Close(); linked.Token.ThrowIfCancellationRequested(); return result;
        }
        catch { bool changed = revision != before.Revision; Restore(before); if (changed) try { activity.Hold(0); } catch { } throw; }
        finally { try { if (scoped) activity.Close(); } finally { pollGate.Release(); } }
    }
    public void RequestBackgroundRefresh()
    { lock (lifecycle) { if (disposed || !watching) return; } try { wakeSignal.Release(); } catch (SemaphoreFullException) { } }
    public async Task WatchAsync(Action<BackgroundDeviceUpdate> publish, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(publish); using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, lifetime.Token);
        if (!await watchGate.WaitAsync(0, linked.Token).ConfigureAwait(false)) throw new InvalidOperationException("ATK already has an activity watch lease."); bool admitted = false;
        try
        {
            await pollGate.WaitAsync(linked.Token).ConfigureAwait(false);
            try { lock (lifecycle) { ObjectDisposedException.ThrowIf(disposed, this); watching = true; admitted = true; } } finally { pollGate.Release(); }
            activity.Wake += RequestBackgroundRefresh;
            while (true)
            {
                linked.Token.ThrowIfCancellationRequested(); await pollGate.WaitAsync(linked.Token).ConfigureAwait(false);
                var before = SnapshotState(); IReadOnlyList<DeviceStatus> previousPublished;
                lock (lifecycle) previousPublished = published;
                IReadOnlyList<DeviceStatus> values; bool measured;
                try
                {
                    try
                    {
                        values = PollCore(linked.Token); linked.Token.ThrowIfCancellationRequested(); measured = revision != before.Revision;
                        lock (lifecycle) published = values.ToArray();
                    }
                    finally { pollGate.Release(); }
                    // Publication remains outside pollGate, but this final check
                    // belongs to the same rollback boundary as the HID transaction.
                    linked.Token.ThrowIfCancellationRequested();
                    publish(new(values, measured ? new HashSet<string>(StringComparer.Ordinal) { ProductKeys[label] } : new HashSet<string>(StringComparer.Ordinal)));
                }
                catch
                {
                    await pollGate.WaitAsync(CancellationToken.None).ConfigureAwait(false);
                    try
                    {
                        bool changed = revision != before.Revision; Restore(before);
                        lock (lifecycle) published = previousPublished;
                        if (changed) try { activity.Hold(0); } catch { }
                    }
                    finally { pollGate.Release(); }
                    throw;
                }
                await wakeSignal.WaitAsync(watchInterval, linked.Token).ConfigureAwait(false);
            }
        }
        finally
        {
            activity.Wake -= RequestBackgroundRefresh;
            try
            {
                if (admitted)
                {
                    await pollGate.WaitAsync(CancellationToken.None).ConfigureAwait(false);
                    try { activity.Close(); }
                    finally { lock (lifecycle) watching = false; pollGate.Release(); }
                }
            }
            finally { watchGate.Release(); }
        }
    }
    public void Close() => activity.Close();
    public void Dispose() { lock (lifecycle) { if (disposed) return; disposed = true; } lifetime.Cancel(); activity.Dispose(); }
}
