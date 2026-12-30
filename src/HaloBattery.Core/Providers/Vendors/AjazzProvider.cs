using System.Collections.Frozen;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers.Generic;
using HaloBattery.Core.Transport;

namespace HaloBattery.Core.Providers.Vendors;

public sealed record AjazzAltState(byte[]? Chosen, (int Level, double When)? Last, bool Charging);
public sealed record AjazzSnapshot((int Level, double When)? Last, bool Charging, byte[]? Chosen, byte[]? WiredChosen, IReadOnlyDictionary<ushort, AjazzAltState> Alt, IReadOnlyDictionary<string, RongyuanSlotSample>? AltKeyboards = null);

// providers/ajazz.py: AJAZZ Driver1.0.7.3 captures issue74/AJ179;
// Aiacos/ajazz-control-center03a29f7 aj_series.cpp225-264,290-312,
// AJ159 #289 owner test4 and #427 numbered05 review. ONLYsourced reads.
// Executable release table enables AJ159 402D and, since #615 (Python fa5ca055), the
// 3151:5031 receiver (Kysona Uranus #251 / HP Professor 1 #615), named from its product string.
// Both alternate receivers are Rongyuan (RY) receivers: the report-05 status also carries the
// receiver's reply-ready flag at [1] (canRead: 0 or 1) and a keyboard slot ([2] level, [4] link,
// [7] device types; RongyuanSlots). A keyboard paired to one gets its own row under
// "ajazz:<pid>:keyboard" once seen online, read from replies the mouse read already fetched (no
// extra request). A frame whose [1] is 1 is accepted only as a full 8-byte Rongyuan status frame
// with boolean flag bytes and the matching slot online (link = 0, type bit set in [7]), so short
// `[5, 1, 0, L]` frames, reconnect garbage and asleep cached 05 01 levels are still refused. A
// frame whose [2] holds that online keyboard's level, with both device types connected ([7] = 3),
// no longer hides the mouse level at [3]. The keyboard row's level, path and name all come from
// the one FFFF:0002 collection asked (never another same-id receiver's); its kept (greyed) level
// is dropped when that receiver leaves an enumeration that worked (RongyuanSlotMemory).
public sealed class AjazzProvider : IDeviceProvider
{
    public const ushort VendorId = 0x249a, ProductId = 0x5c2f, WiredVendorId = 0x248a, WiredProductId = 0x5d2e, AltVendorId = 0x3151;
    public const string ModelName = "AJAZZ AJ179 V2 MAX", Key = "ajazz:5c2f";
    public const int ReadSize = 33, ReadTimeoutMs = 250, ReadAttempts = 5, MaxCandidates = 6;
    /// <summary>Two more AJ179 cable ids, 248A:5C2E and 248A:5E2E: qu1ncky/BatteryTray
    /// src/providers/devices/mice_platforms.rs @0d0cb99 (MIT) asks them with the same 0x10
    /// device-info read as 5D2E. Unverified there and in Halo. Unlike 5D2E (the Python-era
    /// fold onto the receiver's icon), each keeps its own key and is never folded. They are
    /// looked for in the same 248A enumeration as 5D2E, so they are asked only in a poll where
    /// the 5C2F receiver gave no reading.</summary>
    public static IReadOnlyList<ushort> ExtraWiredProductIds { get; } = [0x5c2e, 0x5e2e];
    public const double AsleepKeep = 300, SeriesSettleSeconds = .05;
    public static IReadOnlyList<(ushort VendorId, ushort ProductId, string Name)> AltTargets { get; } = [(AltVendorId, 0x402d, "AJAZZ AJ159 PRO"), (AltVendorId, 0x5031, "Kysona Uranus")];
    public static IReadOnlySet<(ushort VendorId, ushort ProductId)> EnabledAltTargets { get; } = new[] { (AltVendorId, (ushort)0x402d), (AltVendorId, (ushort)0x5031) }.ToFrozenSet();
    /// <summary>ajazz.py poll label: one receiver id (5031), several brands, so it shows what the
    /// dongle calls itself (the first collection's product string), else "2.4G wireless mouse".</summary>
    public static string AltLabel(ushort productId, string name, IReadOnlyList<HidDeviceInfo> mine) =>
        productId != 0x5031 ? name : (mine.Count != 0 ? (mine[0].Product ?? "").Trim() : "") is { Length: > 0 } product ? product : "2.4G wireless mouse";
    public static IReadOnlyList<int> SeriesPollLengths { get; } = [33, 65, 67];
    private readonly IHidTransport transport;
    private readonly IClock clock;
    private readonly IGenericHidReportCaps caps;
    private readonly bool supplementCaps;
    private readonly IHyperXSessionFactory sessions;
    private readonly SemaphoreSlim gate = new(1, 1);
    private readonly List<string> diagnostics = [];
    private (int Level, double When)? last;
    private bool charging;
    private byte[]? chosen, wiredChosen;
    private Dictionary<ushort, AjazzAltState> alt = [];
    private readonly List<DeviceStatus> extraCables = [];
    private readonly RongyuanSlotMemory altKeyboards = new();
    private int? seriesKeyboard;
    public string Name => "ajazz";
    public IReadOnlyList<string> Diagnostics => diagnostics.ToArray();
    public AjazzProvider(IHidTransport transport, IClock? clock = null, IGenericHidReportCaps? caps = null)
    { this.transport = transport; this.clock = clock ?? new SystemClock(); this.caps = caps ?? new GenericWindowsReportCaps(); supplementCaps = AuroraHidBackend.IsNative(transport); sessions = AuroraHidBackend.Sessions(transport); }
    private static AjazzAltState Copy(AjazzAltState value) => value with { Chosen = value.Chosen?.ToArray() };
    public AjazzSnapshot SnapshotState() => new(last, charging, chosen?.ToArray(), wiredChosen?.ToArray(), alt.ToDictionary(x => x.Key, x => Copy(x.Value)), altKeyboards.Snapshot());
    public void RestoreState(AjazzSnapshot snapshot) { last = snapshot.Last; charging = snapshot.Charging; chosen = snapshot.Chosen?.ToArray(); wiredChosen = snapshot.WiredChosen?.ToArray(); alt = snapshot.Alt.ToDictionary(x => x.Key, x => Copy(x.Value)); altKeyboards.Restore(snapshot.AltKeyboards ?? new Dictionary<string, RongyuanSlotSample>()); }
    public static byte[] MakeRequest() { var frame = new byte[33]; frame[1] = 0x10; return frame; }
    public static (int Level, string Kind, bool? Charging)? ParseReply(ReadOnlySpan<byte> frame)
    {
        if (frame.Length == 33 && frame[0] == 0) frame = frame[1..];
        if (frame.Length < 32) return null;
        if (frame[0] == 0xc0) return frame[1] == 1 && frame[2] is > 0 and <= 100 ? (frame[2], "announcement", null) : null;
        if (frame[0] != 0x10 || frame[1] != 0 || frame[2] != 1 || frame[3] != 0x0b) return null;
        int sum = 0; foreach (byte value in frame.Slice(4, 27)) sum += value;
        return (sum & 255) == frame[31] && frame[13] is > 0 and <= 100 ? (frame[13], "info", frame[14] == 0) : null;
    }
    public static int? ParseSeriesReply(ReadOnlySpan<byte> frame, int reportId = 5) =>
        reportId == 5 && frame.Length >= 4 && frame[0] == 5 && (frame[1] == 0 || ReadyRongyuanMouse(frame)) && (frame[2] == 0 || KeyboardBesideMouse(frame)) && frame[3] is >= 1 and <= 100 ? frame[3] : null;
    /// <summary>A full 8-byte Rongyuan status frame whose [1] is the reply-ready flag (canRead = 1)
    /// and whose link/send flag bytes ([4], [5], [6]) are boolean (0 or 1). Observed on an AJAZZ
    /// AJ179 PRO on the shared 8K receiver (3151:402D, firmware 0300, product "AJAZZ 2.4G 8K", no
    /// vendor app running): `05 01 00 26 01 00 01 02 ...` while awake (38%) and
    /// `05 01 00 2e 01 01 01 02 ...` while asleep (link 1, refused). Protocol: qu1ncky/BatteryTray
    /// src/providers/rongyuan.rs @0d0cb99 (MIT; facts only) and OpenMouse-Project/mouse-protocol
    /// docs/angry-miao-infinity-100.md and captures/ajazz-aj159-apex.json @fbb6b751 (AGPL-3.0;
    /// facts only).</summary>
    private static bool IsReadyRongyuanStatus(ReadOnlySpan<byte> frame) =>
        frame.Length >= 8 && frame[1] == 1 && frame[4] <= 1 && frame[5] <= 1 && frame[6] <= 1;
    /// <summary>Accepts a canRead = 1 status frame for the mouse slot only when the mouse is online
    /// ([5] = 0, mouse type bit set in [7]), so short `[5, 1, 0, L]` frames, reconnect garbage
    /// (`05 ad ...`) and asleep cached 05 01 levels are still refused.</summary>
    private static bool ReadyRongyuanMouse(ReadOnlySpan<byte> frame) =>
        IsReadyRongyuanStatus(frame) && RongyuanSlots.OnlineLevel(frame, RongyuanSlots.Mouse) is not null;
    /// <summary>[2] is the keyboard slot's level, not junk, when that keyboard is online and the
    /// receiver reports both device types connected.</summary>
    private static bool KeyboardBesideMouse(ReadOnlySpan<byte> frame) => frame.Length >= 8 && frame[7] == 3 && RongyuanSlots.OnlineLevel(frame, RongyuanSlots.Keyboard) is not null;
    /// <summary>The keyboard slot of a report-05 status frame, while that keyboard is online.</summary>
    public static int? ParseSeriesKeyboard(ReadOnlySpan<byte> frame) =>
        frame.Length >= 8 && frame[0] == 5 && (frame[1] == 0 || (IsReadyRongyuanStatus(frame) && (frame[3] == 0 || (frame[7] == 3 && frame[3] <= 100)))) ? RongyuanSlots.OnlineLevel(frame, RongyuanSlots.Keyboard) : null;
    public static int? ParseAj159Diagnostic(ReadOnlySpan<byte> frame) => ParseSeriesReply(frame);
    public int[] CandidateRank(HidDeviceInfo info, CancellationToken cancellationToken = default)
    {
        HidReportLengths? lengths;
        cancellationToken.ThrowIfCancellationRequested();
        try { lengths = caps.Get(info.Path); } catch (Exception e) when (e is not OperationCanceledException) { lengths = null; }
        cancellationToken.ThrowIfCancellationRequested();
        return lengths?.Output == 33 ? [0] : lengths is null ? [1, info.UsagePage >= 0xff00 ? 0 : 1] : [2];
    }
    public IReadOnlyList<HidDeviceInfo> Candidates(IReadOnlyList<HidDeviceInfo> infos, CancellationToken cancellationToken = default)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal); var ranked = new List<(HidDeviceInfo Info, int[] Rank)>();
        foreach (var info in infos)
        {
            if (info.UsagePage == 1 && info.Usage == 2 || !seen.Add(Convert.ToHexString(info.Path))) continue;
            cancellationToken.ThrowIfCancellationRequested(); ranked.Add((info, CandidateRank(info, cancellationToken)));
        }
        return ranked.OrderBy(x => x.Rank[0]).ThenBy(x => x.Rank.Length > 1 ? x.Rank[1] : 0).Select(x => x.Info).ToArray();
    }
    /// <summary>Model codes (info bytes 4-7, ASCII) of other mice on the same receiver and cable ids
    /// (249A:5C2F / 248A:5D2E) and the same 0x10 info read: OpenMouse-Project/mouse-protocol
    /// docs/valkyrie-m3-series.md and src/valkyrie/index.ts @fbb6b751 (AGPL-3.0, facts only), from
    /// the VK M3 Series app's config: M220 = Valkyrie VK M3 Lite (identity read captured there on the
    /// receiver and the cable), E023 = Valkyrie VK M3 (config only). Any other code, such as the
    /// AJ179 V2 MAX's N625, keeps <see cref="ModelName"/>. That source leaves info bytes 12 and 14
    /// uninterpreted for these mice (both read 01 on the cable at 100 %), so their charging is
    /// shown as unknown instead of through the AJ179's byte-14 rule.</summary>
    public static IReadOnlyDictionary<string, string> OtherModels { get; } = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["M220"] = "Valkyrie VK M3 Lite", ["E023"] = "Valkyrie VK M3"
    };
    /// <summary>The four-letter model code of a valid info reply (bytes 4-7), else null.</summary>
    public static string? ModelCode(ReadOnlySpan<byte> frame)
    {
        if (ParseReply(frame) is not { Kind: "info" }) return null;
        if (frame.Length == 33 && frame[0] == 0) frame = frame[1..];
        return System.Text.Encoding.ASCII.GetString(frame.Slice(4, 4));
    }
    public static string NameFor(string? code) => code is not null && OtherModels.TryGetValue(code, out var name) ? name : ModelName;
    /// <summary>The physical endpoint behind a primary-id path: the transport ("rx:" receiver,
    /// "usb:" cable) plus the device instance of the Windows HID path (shared by the collections of
    /// one interface), or the whole path when it has no instance part.</summary>
    public static string Endpoint(bool cable, byte[] path)
    {
        string text = VendorHid.Text(path).ToLowerInvariant(); var parts = text.Split('#');
        string id = parts.Length > 2 ? parts[2].LastIndexOf('&') is int cut and > 0 ? parts[2][..cut] : parts[2] : text;
        return (cable ? "usb:" : "rx:") + id;
    }
    // Model code of the primary ids' last info reply (an announcement carries none and keeps it),
    // and the one Ask set together with the info reading it returned. owner is the endpoint whose
    // replies produced model, last and charging: they describe that physical device only.
    private string? model, askedModel, owner;
    private async Task<T> Guarded<T>(Func<Task<T>> operation, CancellationToken token)
    {
        await gate.WaitAsync(token).ConfigureAwait(false); var before = SnapshotState(); string? modelBefore = model, ownerBefore = owner;
        try { token.ThrowIfCancellationRequested(); var result = await operation().ConfigureAwait(false); token.ThrowIfCancellationRequested(); return result; }
        catch { RestoreState(before); model = modelBefore; owner = ownerBefore; throw; } finally { gate.Release(); }
    }
    private static bool Io(Exception error) => error is IOException or ArgumentException;
    private static void Close(IDisposable? device) { try { device?.Dispose(); } catch (Exception e) when (e is not OperationCanceledException) { } }
    public Task<((int Level, string Kind, bool? Charging)? Reading, bool Accepted)> AskAsync(HidDeviceInfo info, CancellationToken cancellationToken = default) => Guarded(() => Task.FromResult(Ask(info, cancellationToken)), cancellationToken);
    private ((int Level, string Kind, bool? Charging)? Reading, bool Accepted) Ask(HidDeviceInfo info, CancellationToken token)
    {
        IHyperXSession? device = null;
        try
        {
            try { token.ThrowIfCancellationRequested(); device = sessions.Open(info.Path); token.ThrowIfCancellationRequested(); }
            catch (IOException e) { diagnostics.Add("    open: " + e.Message); return (null, false); }
            try
            {
                int wrote;
                try { token.ThrowIfCancellationRequested(); wrote = device.Write(MakeRequest()); token.ThrowIfCancellationRequested(); }
                catch (Exception e) when (Io(e)) { diagnostics.Add("    write: " + e.Message); return (null, false); }
                // Source accepts ZERO and short positive counts. Raw native-1
                // is a refusal, while an injected IOException keeps its identity.
                if (wrote < 0) { diagnostics.Add("    write refused (no output report here)"); return (null, false); }
                (int Level, string Kind, bool? Charging)? announcement = null;
                for (int attempt = 0; attempt < ReadAttempts; attempt++)
                {
                    token.ThrowIfCancellationRequested(); var response = device.Read(ReadSize, ReadTimeoutMs); token.ThrowIfCancellationRequested(); if (response.Length == 0) continue;
                    var got = ParseReply(response); diagnostics.Add("    report: " + VendorHid.Hex(response, response.Length)); if (got is null) continue;
                    if (got.Value.Kind == "announcement") { announcement = got; continue; }
                    askedModel = ModelCode(response); return (got, true);
                }
                if (announcement is not null) return (announcement, true);
                diagnostics.Add("    silence after the read (mouse off or asleep)"); return (null, true);
            }
            catch (Exception e) when (Io(e)) { diagnostics.Add("    read error: " + e.Message); return (null, false); }
        }
        finally { Close(device); }
    }
    public Task<((int Level, string Kind, bool? Charging)? Reading, bool Accepted)> AskSeriesAsync(HidDeviceInfo info, CancellationToken cancellationToken = default) => Guarded(() => AskSeries(info, cancellationToken), cancellationToken);
    private async Task<((int Level, string Kind, bool? Charging)? Reading, bool Accepted)> AskSeries(HidDeviceInfo info, CancellationToken token)
    {
        IHyperXSession? device = null; seriesKeyboard = null;
        try
        {
            try { token.ThrowIfCancellationRequested(); device = sessions.Open(info.Path); token.ThrowIfCancellationRequested(); }
            catch (IOException e) { diagnostics.Add("    open: " + e.Message); return (null, false); }
            bool accepted = false;
            foreach (int length in SeriesPollLengths)
            {
                var poll = new byte[length]; poll[1] = 0xf7; int wrote;
                try { token.ThrowIfCancellationRequested(); wrote = device.SendFeatureReport(poll); token.ThrowIfCancellationRequested(); }
                catch (Exception e) when (Io(e) || e is MissingMemberException) { diagnostics.Add($"    feature poll len={length}: " + e.Message); continue; }
                if (wrote < 0) { diagnostics.Add($"    feature poll len={length} refused ({wrote})"); continue; }
                accepted = true; diagnostics.Add($"    feature poll len={length} -> {wrote}");
                await clock.DelayAsync(TimeSpan.FromSeconds(SeriesSettleSeconds), token).ConfigureAwait(false); token.ThrowIfCancellationRequested();
                foreach (int readLength in new[] { length, 65, 33 })
                {
                    byte[] reply;
                    try { token.ThrowIfCancellationRequested(); reply = device.GetFeatureReport(5, readLength); token.ThrowIfCancellationRequested(); }
                    catch (Exception e) when (Io(e) || e is MissingMemberException) { diagnostics.Add($"    get_feature 05 len={readLength}: " + e.Message); continue; }
                    if (reply.Length == 0) continue; int? level = ParseSeriesReply(reply); diagnostics.Add("    report 05: " + VendorHid.Hex(reply, 12)); seriesKeyboard ??= ParseSeriesKeyboard(reply);
                    if (level is not null) return ((level.Value, "status", null), true);
                }
            }
            diagnostics.Add(accepted ? "    no charge in report 05 (mouse off or asleep, or the 2.4G link is not up)" : "    no feature report accepted on this collection");
            return (null, accepted);
        }
        finally { Close(device); }
    }
    public Task<(int? Level, bool Accepted)> DiagnoseAj159Async(HidDeviceInfo info, CancellationToken cancellationToken = default) => Guarded(() => DiagnoseAj159(info, cancellationToken), cancellationToken);
    private async Task<(int? Level, bool Accepted)> DiagnoseAj159(HidDeviceInfo info, CancellationToken token)
    {
        if (info.VendorId != AltVendorId || info.ProductId != 0x402d || info.InterfaceNumber != 2 || info.UsagePage != 0xffff || info.Usage != 2) return (null, false);
        IHidDevice? device = null;
        try
        {
            token.ThrowIfCancellationRequested(); device = transport.OpenPath(info.Path); token.ThrowIfCancellationRequested();
            var lengths = device.GetReportLengths(); token.ThrowIfCancellationRequested();
            if (lengths is null && supplementCaps) { token.ThrowIfCancellationRequested(); lengths = caps.Get(info.Path); token.ThrowIfCancellationRequested(); }
            int? length = lengths?.Feature;
            if (length is not (>= 4 and <= 32768)) { diagnostics.Add("    AJ159: no usable feature report size"); return (null, false); }
            var poll = new byte[length.Value]; poll[1] = 0xf7;
            token.ThrowIfCancellationRequested(); int wrote = device.SendFeatureReport(poll); token.ThrowIfCancellationRequested();
            if (wrote != length.Value) { diagnostics.Add($"    AJ159: incomplete feature poll ({wrote}/{length})"); return (null, false); }
            await clock.DelayAsync(TimeSpan.FromSeconds(.03), token).ConfigureAwait(false); token.ThrowIfCancellationRequested();
            var reply = device.GetFeatureReport(5, length.Value); token.ThrowIfCancellationRequested(); int? level = ParseAj159Diagnostic(reply);
            diagnostics.Add($"    AJ159 report 05 len={length}: " + VendorHid.Hex(reply, 12)); return (level, true);
        }
        catch (Exception e) when (Io(e)) { diagnostics.Add("    AJ159 feature exchange: " + e.Message); return (null, false); }
        finally { Close(device); }
    }
    public Task<((int Level, string Kind, bool? Charging)? Reading, bool Present)> AskWiredAsync(CancellationToken cancellationToken = default) => Guarded(() => { var wired = AskWired(cancellationToken); return Task.FromResult((wired.Reading, wired.Present)); }, cancellationToken);
    private ((int Level, string Kind, bool? Charging)? Reading, bool Present, bool Failed, string? From, string[] Endpoints) AskWired(CancellationToken token)
    {
        IReadOnlyList<HidDeviceInfo> all, wired;
        try { token.ThrowIfCancellationRequested(); all = transport.Enumerate(WiredVendorId).Where(d => d.VendorId == WiredVendorId).ToArray(); token.ThrowIfCancellationRequested(); }
        catch (Exception e) when (e is not OperationCanceledException) { diagnostics.Add("hid.enumerate(ajazz wired): " + e.Message); return (null, false, true, null, []); }
        wired = all.Where(d => d.ProductId == WiredProductId).ToArray();
        AskExtraCables(all, token);
        if (wired.Count == 0) return (null, false, false, null, []);
        diagnostics.Add("[AJAZZ] usb mouse pid=5d2e (its wireless link is down)");
        var order = Candidates(wired, token); token.ThrowIfCancellationRequested(); if (wiredChosen is not null) order = order.OrderBy(d => !d.Path.AsSpan().SequenceEqual(wiredChosen)).ToArray();
        (int Level, string Kind, bool? Charging)? got = null; string? from = null;
        foreach (var d in order.Take(MaxCandidates))
        {
            token.ThrowIfCancellationRequested(); var answer = Ask(d, token); token.ThrowIfCancellationRequested(); got = answer.Reading; from = got is null ? null : Endpoint(true, d.Path);
            if (answer.Accepted) { wiredChosen = d.Path.ToArray(); break; } if (got is not null) break;
        }
        return (got, true, false, from, wired.Select(d => Endpoint(true, d.Path)).ToArray());
    }
    private void AskExtraCables(IReadOnlyList<HidDeviceInfo> all, CancellationToken token)
    {
        foreach (ushort pid in ExtraWiredProductIds)
        {
            var mine = all.Where(d => d.ProductId == pid).ToArray(); if (mine.Length == 0) continue;
            diagnostics.Add($"[AJAZZ] usb mouse pid={pid:x4}");
            (int Level, string Kind, bool? Charging)? got = null;
            foreach (var d in Candidates(mine, token).Take(MaxCandidates))
            {
                token.ThrowIfCancellationRequested(); var answer = Ask(d, token); token.ThrowIfCancellationRequested(); got = answer.Reading;
                if (answer.Accepted || got is not null) break;
            }
            if (got is { } reading)
                extraCables.Add(new($"ajazz:{pid:x4}", "AJAZZ AJ179", reading.Level, reading.Charging ?? false, true, Name, Kind: "mouse", Via: "USB cable", ChargingKnown: reading.Charging is not null));
        }
    }
    private async Task<IReadOnlyList<DeviceStatus>> PollCore(IReadOnlySet<(ushort VendorId, ushort ProductId)> targets, CancellationToken token)
    {
        diagnostics.Clear(); extraCables.Clear(); var primary = PollPrimary(token); token.ThrowIfCancellationRequested();
        var result = primary.Count != 0 ? primary : await PollAlt(targets, token).ConfigureAwait(false);
        return extraCables.Count == 0 ? result : [.. result, .. extraCables];
    }
    public Task<IReadOnlyList<DeviceStatus>> PollAsync(CancellationToken cancellationToken = default) => Guarded(() => PollCore(EnabledAltTargets, cancellationToken), cancellationToken);
    // Explicit acknowledged diagnostic capability, matching source tests that
    // replace ENABLED_ALT_TARGETS. Ordinary Poll/--probe never consume this set.
    public Task<IReadOnlyList<DeviceStatus>> PollExperimentalAltAsync(IReadOnlySet<(ushort VendorId, ushort ProductId)> targets, bool acknowledged = false, CancellationToken cancellationToken = default) => Guarded(async () =>
    {
        if (!acknowledged) throw new ArgumentException("Explicit diagnostic acknowledgement is required");
        if (targets.Any(t => !AltTargets.Any(a => a.VendorId == t.VendorId && a.ProductId == t.ProductId))) throw new ArgumentException("Only sourced alternate targets are allowed");
        return await PollCore(targets, cancellationToken).ConfigureAwait(false);
    }, cancellationToken);
    private IReadOnlyList<DeviceStatus> PollPrimary(CancellationToken token)
    {
        IReadOnlyList<HidDeviceInfo> mine;
        try { token.ThrowIfCancellationRequested(); mine = transport.Enumerate(VendorId).Where(d => d.VendorId == VendorId && d.ProductId == ProductId).ToArray(); token.ThrowIfCancellationRequested(); }
        catch (Exception e) when (e is not OperationCanceledException) { diagnostics.Add("hid.enumerate(ajazz): " + e.Message); return []; }
        (int Level, string Kind, bool? Charging)? got = null; string? from = null;
        if (mine.Count != 0)
        {
            var order = Candidates(mine, token); token.ThrowIfCancellationRequested(); if (chosen is not null) order = order.OrderBy(d => !d.Path.AsSpan().SequenceEqual(chosen)).ToArray();
            foreach (var d in order.Take(MaxCandidates))
            {
                token.ThrowIfCancellationRequested(); var answer = Ask(d, token); token.ThrowIfCancellationRequested(); got = answer.Reading; from = got is null ? null : Endpoint(false, d.Path);
                if (answer.Accepted) { chosen = d.Path.ToArray(); break; } if (got is not null) break;
            }
        }
        bool wiredPresent = false, wiredFailed = false; string[] wiredEndpoints = [];
        if (got is null) { var wired = AskWired(token); token.ThrowIfCancellationRequested(); got = wired.Reading; wiredPresent = wired.Present; wiredFailed = wired.Failed; wiredEndpoints = wired.Endpoints; from = wired.From; }
        // The cached model, level and charging belong to the endpoint that produced them. Another
        // endpoint answering is another device (a receiver or cable swapped in, even without an empty
        // poll between them) and starts from nothing. That includes a cable taking over from the
        // receiver: these ids carry several mice and no serial, so nothing proves a new cable is the
        // receiver's mouse. The only identity the protocol has is the info reply's model code, and a
        // cable that sends one also sends its own level and charging, so it needs nothing carried;
        // until it does, its announcement or silence starts fresh. While the receiver itself is still
        // enumerated (the AJ179 V2 MAX's dongle stays in when the mouse is docked; only its radio
        // goes down) its own held reading stays, below.
        void Forget() { model = null; last = null; charging = false; owner = null; }
        if (got is { } reading)
        {
            if (from != owner) Forget();
            owner = from;
            if (reading.Kind == "info") model = askedModel;
            bool other = OtherModels.ContainsKey(model ?? "");
            bool currentCharging; if (other) currentCharging = charging = false; else if (reading.Charging is null) currentCharging = wiredPresent && charging; else { currentCharging = reading.Charging.Value; charging = currentCharging; }
            double now = clock.UnixSeconds; token.ThrowIfCancellationRequested(); last = (reading.Level, now);
            return [new(Key, NameFor(model), reading.Level, currentCharging, true, Name, Kind: "mouse", ChargingKnown: !other)];
        }
        // Gone from enumerations that worked: the next mouse on these ids starts from nothing.
        if (mine.Count == 0 && !wiredPresent) { if (!wiredFailed) Forget(); return []; }
        // Silence: the held reading stays only while its own endpoint is still enumerated; a cable
        // list that failed to enumerate can't prove its cable gone.
        bool kept = owner is not null && (mine.Any(d => Endpoint(false, d.Path) == owner) || wiredEndpoints.Contains(owner) || wiredFailed && owner.StartsWith("usb:", StringComparison.Ordinal));
        if (!kept) Forget();
        bool otherModel = OtherModels.ContainsKey(model ?? "");
        if (last is { } previous)
        {
            double when = clock.UnixSeconds; token.ThrowIfCancellationRequested();
            if (when - previous.When < AsleepKeep) return [new(Key, NameFor(model), previous.Level, charging, false, Name, Kind: "mouse", ChargingKnown: !otherModel)];
        }
        return [new(Key, NameFor(model), null, false, false, Name, Kind: "mouse", ChargingKnown: !otherModel)];
    }
    private async Task<IReadOnlyList<DeviceStatus>> PollAlt(IReadOnlySet<(ushort VendorId, ushort ProductId)> enabledTargets, CancellationToken token)
    {
        var output = new List<DeviceStatus>(); var cache = new Dictionary<ushort, IReadOnlyList<HidDeviceInfo>>(); var failed = new HashSet<ushort>();
        foreach (var target in AltTargets)
        {
            if (!enabledTargets.Contains((target.VendorId, target.ProductId))) continue;
            if (!cache.TryGetValue(target.VendorId, out var infos))
            {
                try { token.ThrowIfCancellationRequested(); infos = transport.Enumerate(target.VendorId).Where(d => d.VendorId == target.VendorId).ToArray(); token.ThrowIfCancellationRequested(); }
                catch (Exception e) when (e is not OperationCanceledException) { diagnostics.Add("hid.enumerate(ajazz alt): " + e.Message); infos = []; failed.Add(target.VendorId); }
                cache[target.VendorId] = infos;
            }
            var mine = infos.Where(d => d.ProductId == target.ProductId).ToArray();
            if (!alt.TryGetValue(target.ProductId, out var state)) alt[target.ProductId] = state = new(null, null, false);
            (int Level, string Kind, bool? Charging)? got = null; int? keyboard = null; HidDeviceInfo? asked = null;
            if (mine.Length != 0)
            {
                var control = mine.Where(d => d.UsagePage == 0xffff && d.Usage == 2).ToArray();
                if (control.Length == 0) diagnostics.Add("  no ffff:0002 control collection: nothing sent");
                else
                {
                    if (state.Chosen is not null) control = control.OrderBy(d => !d.Path.AsSpan().SequenceEqual(state.Chosen)).ToArray();
                    var answer = await AskSeries(control[0], token).ConfigureAwait(false); token.ThrowIfCancellationRequested(); got = answer.Reading; keyboard = seriesKeyboard; asked = control[0];
                    if (answer.Accepted) { state = state with { Chosen = control[0].Path.ToArray() }; alt[target.ProductId] = state; }
                }
            }
            string key = $"ajazz:{target.ProductId:x4}"; string label = AltLabel(target.ProductId, target.Name, mine);
            if (got is { } reading)
            {
                bool currentCharging = reading.Charging ?? state.Charging; double now = clock.UnixSeconds; token.ThrowIfCancellationRequested();
                state = state with { Last = (reading.Level, now), Charging = currentCharging }; alt[target.ProductId] = state;
                output.Add(new(key, label, reading.Level, currentCharging, true, Name, Kind: "mouse", ChargingKnown: false));
            }
            else if (mine.Length != 0)
            {
                bool fresh = false;
                if (state.Last is { } cached) { double now = clock.UnixSeconds; token.ThrowIfCancellationRequested(); fresh = now - cached.When < AsleepKeep; }
                output.Add(fresh ? new(key, label, state.Last!.Value.Level, state.Charging, false, Name, Kind: "mouse", ChargingKnown: false) : new(key, label, null, false, false, Name, Kind: "mouse", ChargingKnown: false));
            }
            // A receiver gone from an enumeration that worked loses its kept keyboard level (a failed
            // enumeration lists nothing and proves nothing).
            if (mine.Length == 0 && !failed.Contains(target.VendorId)) altKeyboards.Forget(k => k == $"{key}:keyboard");
            if (mine.Length != 0)
            {
                if (keyboard is not null) diagnostics.Add($"  keyboard slot -> {keyboard}%");
                var from = asked ?? mine[0]; string product = (from.Product ?? "").Trim(), receiver = Convert.ToHexString(from.Path);   // name and path of the receiver read
                if (altKeyboards.Row($"{key}:keyboard", receiver, RongyuanSlots.SlotName(product, RongyuanSlots.Keyboard), RongyuanSlots.Keyboard, Name, keyboard, () => { token.ThrowIfCancellationRequested(); double now = clock.UnixSeconds; token.ThrowIfCancellationRequested(); return now; }) is { } row) output.Add(row);
            }
        }
        return output;
    }
}
