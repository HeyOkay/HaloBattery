using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers.Generic;
using HaloBattery.Core.Providers.Vendors.Shared;
using HaloBattery.Core.Transport;

namespace HaloBattery.Core.Providers.Vendors;

// PMO Hub keyboards (PMO / WOBKEY Wave 75 RGB, Aurora 80, PMO P75, PMO 80) on the shared
// "Wireless 2.4G Dongle" 36B0:3002 or their own USB cable. Clean-room port (protocol reference
// only, no code copied) of the PMO Hub half of BatteryHub 1.1.4 src/drivers/via_dongle.cpp at
// commit 1f964ae1 (GPL-3.0). BatteryHub tested the Wave 75 RGB on the dongle and the cable (from
// a reverse engineering of pmohub.cn's web driver, protocol 1); the other boards are untested
// there. Halo has not tested any of them.
//   collection  interface 1, FF60:0061, equal input/output reports: 33 bytes on the dongle,
//               65 bytes on the cable (report id 0 + payload)
//   frame       00 | AA <cmd> 00 00 <len> 00 ..; replies echo AA <cmd> 00 00, payload [7] = 55 ok
//   START_COMM  cmd 10, len = payload - 8; the dongle's reply carries the paired keyboard at
//               [9..12] as vid/pid little-endian (55 00 B0 36 09 30 = 36B0:3009)
//   GET_BATTERY cmd 30, len 18; reply [8] = percent (the byte after it is not a usable charge flag)
//   STOP_COMM   cmd 11, same len as START, always sent to close the session
// Without START the keyboard answers GET_BATTERY with 0F. A keyboard on its cable leaves the dongle
// silent, so the dongle is skipped while the cable of the board it last named answers; a cable of
// another model doesn't stop it (two PMO boards, one per link). Until the dongle has named its board
// it is asked, and a reply naming a board whose cable answered is dropped (the cable wins: both
// would share that board's key). The named board is tied to the dongle's HID path: a poll without
// the dongle, or with it at another path, forgets it, so a dongle that comes back paired with
// another board is asked again. The URX Core75 owns this dongle through
// its VIA reader (urx.json); a dongle whose product string names URX or Core75 is never sent these
// frames. A dongle or cable that stays silent is asked less and less often (30 s doubling to 300 s).
// That delay belongs to the collection that stayed silent: a dongle or cable found at another HID
// path (another receiver or board took its place) is asked on the next poll. The same goes for the
// dongle's held (asleep) reading: it is dropped when the dongle leaves or moves.
public sealed class PmoHubProvider : IDeviceProvider
{
    public const ushort VendorId = 0x36b0, DonglePid = 0x3002;
    public const int DongleReportLength = 33, CableReportLength = 65, ReplyTimeoutMs = 600;
    public const double AsleepKeepSeconds = 1800;
    public static IReadOnlyDictionary<ushort, string> Boards { get; } = new Dictionary<ushort, string>
    {
        [0x3009] = "PMO Wave 75", [0x3004] = "PMO Aurora 80", [0x302b] = "PMO P75", [0x3012] = "PMO 80",
    };

    private readonly IHidTransport transport;
    private readonly Func<double> monotonic;
    private readonly IGenericHidReportCaps? caps;
    private readonly bool nativeWriteErrorsAsNegative;
    private readonly SemaphoreSlim gate = new(1, 1);
    private readonly List<string> diagnostics = [];
    private readonly Dictionary<string, (int Level, string Name, string Via, double When)> last = new(StringComparer.Ordinal);
    private readonly Dictionary<ushort, (int Misses, double NextTry)> backoff = [];
    private readonly Dictionary<ushort, string> cablePaths = [];   // the collections each cable backoff entry belongs to
    private ushort pairedBoard;
    // The dongle collection chosen on the last poll that saw one, whether or not it ever replied.
    // pairedBoard, the dongle's backoff entry and its held reading all belong to this collection.
    private byte[]? donglePath;
    public string Name => "pmo";
    public IReadOnlyList<string> Diagnostics => diagnostics.ToArray();

    public PmoHubProvider(IHidTransport transport, IClock? clock = null, IGenericHidReportCaps? caps = null, bool? nativeWriteErrorsAsNegative = null,
        Func<double>? monotonicSeconds = null)
    {
        this.transport = transport; monotonic = ProviderMonotonic.Resolve(monotonicSeconds, clock); this.caps = caps ?? BatteryHubHid.DefaultCaps(transport);
        this.nativeWriteErrorsAsNegative = nativeWriteErrorsAsNegative ?? transport is HidApiNative;
    }

    public static string KeyOf(ushort boardPid) => $"pmo:{VendorId:x4}:{boardPid:x4}";

    public static byte[] Frame(int reportLength, byte command, int length)
    {
        var f = new byte[reportLength]; f[1] = 0xaa; f[2] = command; f[5] = (byte)length; return f;
    }

    public static int SessionLength(int reportLength) => reportLength - 1 - 8;

    private static ReadOnlySpan<byte> Payload(ReadOnlySpan<byte> report, int reportLength) =>
        report.Length == reportLength && report[0] == 0 ? report[1..] : report;

    public static bool IsEcho(ReadOnlySpan<byte> report, int reportLength, byte command)
    {
        var r = Payload(report, reportLength);
        return r.Length >= 10 && r[0] == 0xaa && r[1] == command && r[2] == 0 && r[3] == 0;
    }

    public static bool IsOk(ReadOnlySpan<byte> report, int reportLength) { var r = Payload(report, reportLength); return r.Length > 8 && r[7] == 0x55; }

    /// <summary>The paired keyboard's product id from a START_COMM reply, when it names a 36B0 keyboard.</summary>
    public static ushort? PairedPid(ReadOnlySpan<byte> report, int reportLength)
    {
        var r = Payload(report, reportLength);
        return r.Length > 12 && (r[9] | r[10] << 8) == VendorId ? (ushort)(r[11] | r[12] << 8) : null;
    }

    public static int? ParseBattery(ReadOnlySpan<byte> report, int reportLength)
    {
        var r = Payload(report, reportLength);
        return IsEcho(report, reportLength, 0x30) && IsOk(report, reportLength) && r[8] <= 100 ? r[8] : null;
    }

    private bool Matches(HidDeviceInfo d, int reportLength, CancellationToken token) =>
        d.InterfaceNumber == 1 && d.UsagePage == 0xff60 && d.Usage == 0x61
        && BatteryHubHid.Fits(caps, d, HidReportField.Output, reportLength, token)
        && BatteryHubHid.Fits(caps, d, HidReportField.Input, reportLength, token);

    private static bool NamesUrx(HidDeviceInfo d) =>
        (d.Product ?? "").Contains("URX", StringComparison.OrdinalIgnoreCase) || (d.Product ?? "").Contains("Core75", StringComparison.OrdinalIgnoreCase);

    private async Task<T> Guarded<T>(Func<T> operation, CancellationToken token)
    {
        await gate.WaitAsync(token).ConfigureAwait(false);
        try { token.ThrowIfCancellationRequested(); var result = operation(); token.ThrowIfCancellationRequested(); return result; }
        finally { gate.Release(); }
    }

    public Task<IReadOnlyList<DeviceStatus>> PollAsync(CancellationToken cancellationToken = default) => Guarded(() => Poll(cancellationToken), cancellationToken);

    private byte[]? Ask(IHidDevice device, int reportLength, byte[] request, byte command, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (BatteryHubHid.Write(device, request, nativeWriteErrorsAsNegative) < 0) return null;
        double deadline = monotonic() + ReplyTimeoutMs / 1000.0;
        for (int reads = 0; reads < 32; reads++)
        {
            int left = (int)Math.Ceiling((deadline - monotonic()) * 1000);
            if (left <= 0) break;
            token.ThrowIfCancellationRequested(); var reply = device.Read(reportLength, Math.Min(left, ReplyTimeoutMs)); token.ThrowIfCancellationRequested();
            if (reply.Length == 0) continue;
            if (IsEcho(reply, reportLength, command)) return reply;
            diagnostics.Add("  other report: " + VendorHid.Hex(reply, 10));
        }
        return null;
    }

    // START, GET_BATTERY, STOP. Level and the paired board (dongle only), or null.
    private (int Level, ushort? Paired)? Query(byte[] path, int reportLength, CancellationToken token)
    {
        IHidDevice device;
        token.ThrowIfCancellationRequested();
        try { device = transport.OpenPath(path); }
        catch (Exception e) when (BatteryHubHid.IsIo(e)) { diagnostics.Add("  open: " + e.Message); return null; }
        try
        {
            int session = SessionLength(reportLength);
            var start = Ask(device, reportLength, Frame(reportLength, 0x10, session), 0x10, token)
                ?? Ask(device, reportLength, Frame(reportLength, 0x10, session), 0x10, token);   // the link can be waking up
            if (start is null || !IsOk(start, reportLength))
            {
                diagnostics.Add(start is null ? "  START: no reply" : "  START refused: " + VendorHid.Hex(start, 10));
                if (start is null) BatteryHubHid.Write(device, Frame(reportLength, 0x11, session), nativeWriteErrorsAsNegative);
                else Ask(device, reportLength, Frame(reportLength, 0x11, session), 0x11, token);
                return null;
            }
            var battery = Ask(device, reportLength, Frame(reportLength, 0x30, 0x18), 0x30, token);
            Ask(device, reportLength, Frame(reportLength, 0x11, session), 0x11, token);   // always close the session
            int? level = battery is null ? null : ParseBattery(battery, reportLength);
            diagnostics.Add(level is null ? "  no battery" : $"  battery -> {level}%");
            return level is { } l ? (l, PairedPid(start, reportLength)) : null;
        }
        catch (Exception e) when (BatteryHubHid.IsIo(e)) { diagnostics.Add("  query: " + e.Message); return null; }
        finally { BatteryHubHid.Close(device); }
    }

    private bool Due(ushort pid) => !backoff.TryGetValue(pid, out var b) || monotonic() >= b.NextTry;

    private void Missed(ushort pid)
    {
        int misses = (backoff.TryGetValue(pid, out var b) ? b.Misses : 0) + 1;
        backoff[pid] = (misses, monotonic() + Math.Min(300, 30 << Math.Min(misses - 1, 4)));
    }

    private void Remember(List<DeviceStatus> output, string key, string name, string via, int level)
    {
        last[key] = (level, name, via, monotonic());
        output.Add(new(key, name, level, false, true, Name, Kind: "keyboard", Via: via, ChargingKnown: false));
    }

    private void Kept(List<DeviceStatus> output, string key)
    {
        if (!last.TryGetValue(key, out var old)) return;
        if (monotonic() - old.When > AsleepKeepSeconds) { last.Remove(key); return; }
        output.Add(new(key, old.Name, old.Level, false, false, Name, Kind: "keyboard", Via: old.Via, WakeOnInput: true, ChargingKnown: false, Asleep: true));
    }

    // The pairing, the retry delay and the held reading belong to one dongle: a removed or replaced
    // dongle may come back with another board, and a new receiver must not wait out the old one's delay.
    private void ForgetDongle(string why)
    {
        if (donglePath is not null) diagnostics.Add(pairedBoard != 0 ? $"[PMO] {why}: pairing with {pairedBoard:x4} and retry delay forgotten" : $"[PMO] {why}: retry delay forgotten");
        pairedBoard = 0; donglePath = null;
        backoff.Remove(DonglePid);
        foreach (var k in last.Where(p => p.Value.Via == "2.4 GHz receiver").Select(p => p.Key).ToArray()) last.Remove(k);
    }

    private static string PathsOf(IEnumerable<HidDeviceInfo> cols) => string.Join("|", cols.Select(d => Convert.ToHexString(d.Path)).Order(StringComparer.Ordinal));

    private IReadOnlyList<DeviceStatus> Poll(CancellationToken token)
    {
        diagnostics.Clear(); token.ThrowIfCancellationRequested(); IReadOnlyList<HidDeviceInfo> infos;
        try { infos = transport.Enumerate(VendorId); }
        catch (Exception e) when (e is not OperationCanceledException) { diagnostics.Add("enumerate: " + e.Message); return []; }
        token.ThrowIfCancellationRequested();
        var output = new List<DeviceStatus>(); var cableAnswered = new HashSet<ushort>();
        foreach (var (pid, boardName) in Boards)
        {
            var cols = infos.Where(d => d.ProductId == pid && Matches(d, CableReportLength, token)).ToArray();
            string key = KeyOf(pid);
            if (cols.Length == 0) { backoff.Remove(pid); cablePaths.Remove(pid); if (last.TryGetValue(key, out var o) && o.Via == "USB cable") last.Remove(key); continue; }
            string paths = PathsOf(cols);
            if (cablePaths.TryGetValue(pid, out var was) && was != paths) backoff.Remove(pid);   // another board on this cable id
            cablePaths[pid] = paths;
            if (!Due(pid)) continue;
            (int Level, ushort? Paired)? got = null;
            foreach (var d in cols)
            {
                diagnostics.Add($"[PMO] cable {pid:x4} iface={d.InterfaceNumber}");
                if ((got = Query(d.Path, CableReportLength, token)) is not null) break;
            }
            if (got is { } reading) { backoff.Remove(pid); cableAnswered.Add(pid); Remember(output, key, boardName, "USB cable", reading.Level); }
            else Missed(pid);
        }

        var dongles = infos.Where(d => d.ProductId == DonglePid && Matches(d, DongleReportLength, token)).ToArray();
        if (dongles.Length == 0) { ForgetDongle("dongle gone"); return output; }
        var dongle = dongles[0];
        if (donglePath is not null && !donglePath.AsSpan().SequenceEqual(dongle.Path)) ForgetDongle("dongle at another path");
        donglePath = dongle.Path.ToArray();
        if (dongles.Any(NamesUrx)) { diagnostics.Add("[PMO] dongle names URX/Core75: left to the URX reader"); return output; }
        string dongleKey = KeyOf(pairedBoard != 0 ? pairedBoard : DonglePid);
        if (cableAnswered.Contains(pairedBoard)) { diagnostics.Add($"[PMO] cable {pairedBoard:x4} answered: its dongle not asked"); return output; }
        if (!Due(DonglePid)) { Kept(output, dongleKey); return output; }
        diagnostics.Add($"[PMO] dongle iface={dongle.InterfaceNumber}");
        if (Query(dongle.Path, DongleReportLength, token) is { } got2)
        {
            backoff.Remove(DonglePid);
            if (got2.Paired is { } paired) pairedBoard = paired;
            if (cableAnswered.Contains(pairedBoard)) { diagnostics.Add($"[PMO] dongle names {pairedBoard:x4}, which answered on its cable: cable kept"); return output; }
            ushort board = pairedBoard != 0 ? pairedBoard : DonglePid;
            Remember(output, KeyOf(board), Boards.TryGetValue(board, out var n) ? n : "PMO Hub keyboard", "2.4 GHz receiver", got2.Level);
        }
        else { Missed(DonglePid); Kept(output, dongleKey); }
        return output;
    }
}
