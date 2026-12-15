using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers.Vendors.Shared;
using HaloBattery.Core.Transport;

namespace HaloBattery.Core.Providers.Vendors;

// Two more HyperX headset families, clean-room ports of BatteryHub (krisgfx9/Wireless-Device-Battery-Monitor,
// GPL-3.0) src/drivers/hyperx.cpp and hyperx_stinger2_gate.h at 1f964ae1, protocol reference only. Both run on the
// enumerations HyperXProvider already makes (03F0 and 0951), so nothing new is enumerated.
//
// Cloud Stinger Core Wireless (03F0:0A93 / 0A8E DTS / 0B93, 0951:170B / 1713), from BatteryHub's StingerCore after
// davidsantanaalves/HyperBatteryMonitor. Feature report FF on the FF00:0001 collection:
//   connection  FF 07 00 FD 04 00 00 02 82 03 05 29 0F 00 00 03 68 10 00 00   reply [11] = 01 headset on
//   battery     FF 07 00 FD 04 0C F1 02 01 04 F0 0C                           reply FF 12 05 .. [9] 03 / 05 / 06
//               (on battery / charging / full), [11..12] millivolts (little endian)
// Each request is sent once (padded to the feature report length), then the reply is read up to 10 times 20 ms
// apart, because the receivers first return a stale FF 01 00 report. The millivolts map to a percentage with the
// source's 10 %-step curves (one for charging, one on battery), so the level is shown as approximate. BatteryHub's
// README marks the DTS receiver (0A8E) and 0951:1713 tested on hardware; the other ids are not marked. Halo has
// tested none of them. Like BatteryHub, a collection whose feature report is shorter than 32 bytes is not written.
// A headset that is off, or a reply that never comes, gives no status.
//
// Cloud Stinger 2 Wireless (03F0:0D93), from BatteryHub's QueryStinger2 / PollStinger2 (bytes from esdedev/nogenuity):
// the Cloud II Wireless request 06 FF BB <cmd> on FF90:0303; 01 -> [4] 01 = headset linked, 02 -> [7] %, 03 -> [4]
// 01 charging / 02 full. BatteryHub reports that querying this receiver often knocks the headset off its link, so it
// is asked at most once a minute, a receiver that appears while the app runs is left alone for 15 s, and failed rounds
// back off 2, 4, 8, 16, then 30 minutes. Between rounds the last reading is shown again; while backing off it is
// shown asleep (dimmed) for at most 300 s after it was read. Untested in BatteryHub and here.
public sealed partial class HyperXProvider
{
    public static IReadOnlyDictionary<(ushort Vid, ushort Pid), string> StingerCorePids { get; } = new Dictionary<(ushort Vid, ushort Pid), string>
    {
        [(0x03f0, 0x0a93)] = "HyperX Cloud Stinger Core Wireless", [(0x03f0, 0x0b93)] = "HyperX Cloud Stinger Core Wireless",
        [(0x03f0, 0x0a8e)] = "HyperX Cloud Stinger Core Wireless DTS",
        [(0x0951, 0x170b)] = "HyperX Cloud Stinger Core Wireless", [(0x0951, 0x1713)] = "HyperX Cloud Stinger Core Wireless",
    };
    private static readonly byte[] StingerConnection = [0xff, 7, 0, 0xfd, 4, 0, 0, 2, 0x82, 3, 5, 0x29, 0x0f, 0, 0, 3, 0x68, 0x10, 0, 0];
    private static readonly byte[] StingerBattery = [0xff, 7, 0, 0xfd, 4, 0x0c, 0xf1, 2, 1, 4, 0xf0, 0x0c];
    private static readonly int[] StingerPercent = [100, 90, 80, 70, 60, 50, 40, 30, 20, 10, 0];
    private static readonly int[] StingerChargingMv = [4130, 4090, 4050, 4000, 3967, 3946, 3930, 3916, 3871, 3831, 3400];
    private static readonly int[] StingerDischargingMv = [4121, 4042, 3954, 3905, 3838, 3785, 3763, 3738, 3700, 3651, 3517];
    public const int StingerReads = 10;
    public const double StingerReadGapSeconds = .02;
    public static byte[] StingerRequest(bool battery, int length = 64)
    {
        var source = battery ? StingerBattery : StingerConnection; var r = new byte[Math.Max(length, source.Length)]; source.CopyTo(r, 0); return r;
    }
    /// <summary>The source's piecewise-linear curve lookup (descending millivolt knots, integer arithmetic).</summary>
    public static int Interpolate(int mv, IReadOnlyList<int> volts, IReadOnlyList<int> percent)
    {
        if (mv >= volts[0]) return percent[0];
        for (int i = 1; i < volts.Count; i++)
            if (mv >= volts[i]) { int span = volts[i - 1] - volts[i]; return percent[i] + (percent[i - 1] - percent[i]) * (mv - volts[i]) / (span != 0 ? span : 1); }
        return percent[^1];
    }
    public static bool IsStaleStinger(byte[] r) => r.Length >= 13 && r[1] == 1 && r[2] == 0;
    public static bool IsFreshStingerConnection(byte[] r) => r.Length >= 13 && !(r[1] == 1 && r[2] == 0) && !(r[1] == 0x12 && r[2] == 5);
    public static bool IsStingerBattery(byte[] r) => r.Length >= 13 && r[0] == 0xff && r[1] == 0x12 && r[2] == 5;
    public static (int Level, bool Charging, bool Full, int Millivolts)? ParseStingerBattery(byte[] r)
    {
        if (!IsStingerBattery(r) || r[9] is not (3 or 5 or 6)) return null;
        int mv = r[11] | r[12] << 8; bool charging = r[9] == 5;
        return (r[9] == 6 ? 100 : Interpolate(mv, charging ? StingerChargingMv : StingerDischargingMv, StingerPercent), charging, r[9] == 6, mv);
    }
    private async Task<(bool Good, byte[]? Last)> StingerExchange(IHidDevice dev, byte[] request, int length, Func<byte[], bool> good, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (dev.SendFeatureReport(request) < 0) { diagnostics.Add("  feature write refused"); return (false, null); }
        byte[]? last = null;
        for (int i = 0; i < StingerReads; i++)
        {
            await clock.DelayAsync(TimeSpan.FromSeconds(StingerReadGapSeconds), token).ConfigureAwait(false); token.ThrowIfCancellationRequested();
            var r = dev.GetFeatureReport(0xff, length);
            if (r.Length < 13) { diagnostics.Add("  short feature reply: " + Hex(r)); return (false, last); }
            last = r;
            if (good(r)) { diagnostics.Add("  feature reply: " + Hex(r)); return (true, r); }
        }
        diagnostics.Add("  no fresh feature reply in " + StingerReads + " reads: " + (last is null ? "" : Hex(last))); return (false, last);
    }
    private async Task<DeviceStatus?> ReadStingerCore(HidDeviceInfo d, string name, CancellationToken token)
    {
        IHidDevice? dev = null;
        try
        {
            try { token.ThrowIfCancellationRequested(); dev = transport.OpenPath(d.Path); token.ThrowIfCancellationRequested(); }
            catch (Exception e) when (IsIo(e)) { diagnostics.Add("  open: " + e.Message); return null; }
            var caps = dev.GetReportLengths();
            if (caps is { Feature: < 32 }) { diagnostics.Add($"  feature report {caps.Feature} bytes, not at least 32; not writing"); return null; }
            int length = caps?.Feature ?? 64;
            var (linkGood, link) = await StingerExchange(dev, StingerRequest(false, length), length, IsFreshStingerConnection, token).ConfigureAwait(false);
            // Some receivers only ever return the FF 01 00 form to the connection request: its byte 11 is used then.
            if (!linkGood && !(link is not null && IsStaleStinger(link))) return null;
            if (link![11] != 1) { diagnostics.Add("  the headset is off or out of range"); return null; }
            var (batteryGood, battery) = await StingerExchange(dev, StingerRequest(true, length), length, IsStingerBattery, token).ConfigureAwait(false);
            if (!batteryGood || ParseStingerBattery(battery!) is not { } reading) { diagnostics.Add("  no usable battery reply"); return null; }
            diagnostics.Add($"  {reading.Millivolts} mV -> {reading.Level}%{(reading.Charging ? ", charging" : "")}");
            string approx = reading.Full ? "" : $"about {reading.Level}%";
            return new($"hyperx:{d.ProductId:x4}", name, reading.Level, reading.Charging || reading.Full, true, Name, approx, Kind: "headset", Full: reading.Full,
                UiMessage: approx.Length != 0 ? "state.approx" : "", UiParams: approx.Length != 0 ? new Dictionary<string, object?> { ["level"] = reading.Level } : null);
        }
        catch (Exception e) when (IsIo(e)) { diagnostics.Add("  error: " + e.Message); return null; }
        finally { if (dev is not null) try { dev.Dispose(); } catch (Exception e) when (e is not OperationCanceledException) { } }
    }
    private async Task PollStingerCore(IEnumerable<HidDeviceInfo> infos, List<DeviceStatus> output, CancellationToken token)
    {
        foreach (var group in infos.Where(d => StingerCorePids.ContainsKey((d.VendorId, d.ProductId)) && d.UsagePage == 0xff00 && d.Usage == 1).GroupBy(d => (d.VendorId, d.ProductId)))
        {
            token.ThrowIfCancellationRequested(); string name = StingerCorePids[group.Key];
            foreach (var d in group)
            {
                diagnostics.Add($"[HyperX] pid={group.Key.VendorId:x4}:{group.Key.ProductId:x4} '{name}' iface={d.InterfaceNumber} {d.UsagePage:x4}:{d.Usage:x4}");
                if (await ReadStingerCore(d, name, token).ConfigureAwait(false) is { } status) { output.Add(status); break; }
            }
        }
    }

    public const ushort Stinger2ProductId = 0x0d93;
    // The round limits live in Shared/GatedReceivers (shared with the Razer Barracuda X (2022) YS-Tech receivers).
    private readonly GatedReceivers stinger2 = new();
    // Which receiver holds the plain key, and every receiver that was given a suffixed key (see PollStinger2).
    private string? stinger2PlainReceiver;
    private readonly HashSet<string> stinger2Suffixed = new(StringComparer.Ordinal);
    private byte[]? AskStinger2(IHyperXSession dev, int cmd, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (dev.Write(MakeRequest(cmd)) < 0) { diagnostics.Add($"  cmd {cmd:x2}: write failed"); return null; }
        double end = monotonic() + 1;
        while (true)
        {
            token.ThrowIfCancellationRequested(); int left = (int)Math.Ceiling((end - monotonic()) * 1000); if (left <= 0) break;
            var r = dev.Read(20, left);
            if (r.Length >= 8 && r[0] == 6 && r[1] == 0xff && r[2] == 0xbb && r[3] == cmd) { diagnostics.Add($"  cmd {cmd:x2} reply: " + Hex(r)); return r; }
            if (r.Length != 0) diagnostics.Add($"  cmd {cmd:x2} ignored: " + Hex(r));
        }
        diagnostics.Add($"  cmd {cmd:x2}: no reply"); return null;
    }
    /// <summary>One Stinger 2 round: null when the receiver did not answer; otherwise whether the headset is
    /// linked, and its level and charge state when it answered them.</summary>
    private (bool Linked, int? Level, int? State)? QueryStinger2(byte[] path, CancellationToken token)
    {
        IHyperXSession? dev = null;
        try
        {
            try { token.ThrowIfCancellationRequested(); dev = sessions.Open(path); token.ThrowIfCancellationRequested(); }
            catch (Exception e) when (IsIo(e)) { diagnostics.Add("  open: " + e.Message); return null; }
            var link = AskStinger2(dev, 1, token); if (link is null) return null;
            if (link[4] != 1) return (false, null, null);
            var battery = AskStinger2(dev, 2, token);
            int? level = battery is not null && battery[7] <= 100 ? battery[7] : null; int? state = null;
            if (level is not null && AskStinger2(dev, 3, token) is { } charge && charge[4] <= 2) state = charge[4];
            return (true, level, state);
        }
        catch (Exception e) when (IsIo(e)) { diagnostics.Add("  error: " + e.Message); return null; }
        finally { Close(dev); }
    }
    /// <summary>Which physical receiver a Stinger 2 collection belongs to: in a Windows HID path
    /// (<c>\\?\hid#vid_..&amp;pid_..&amp;mi_..&amp;col..#&lt;instance&gt;&amp;&lt;collection&gt;#{guid}</c>) the instance without its last
    /// field, which every collection of one USB interface shares. A path of another shape stands for itself.</summary>
    public static string Stinger2Receiver(byte[] path)
    {
        string text = System.Text.Encoding.Latin1.GetString(path).ToLowerInvariant(); var parts = text.Split('#');
        if (parts.Length < 3) return text;
        int cut = parts[2].LastIndexOf('&'); return cut > 0 ? parts[2][..cut] : parts[2];
    }
    private void PollStinger2(IReadOnlyList<HidDeviceInfo> infos, List<DeviceStatus> output, CancellationToken token)
    {
        // One collection per physical receiver, each behind its own gate. Keys follow the receiver, not its place in
        // the list (review on #788): one receiver holds the plain key, so a single receiver's key is the same as
        // before, and every other receiver gets its instance appended and keeps that key for as long as the app runs,
        // also after the plain-key holder is unplugged, so it never takes over the holder's settings or history.
        // The plain key moves to another receiver only while no receiver has been given a suffixed key: a lone
        // receiver moved to another USB port gets a new instance and still has to find its settings. Once a second
        // receiver is known, the plain key stays reserved for its holder, so a receiver attached while the holder is
        // unplugged gets its own suffixed key instead of the holder's settings and history (review on #788).
        // Only the instance identifies a receiver, so after a restart the first receiver seen holds the plain key.
        var receivers = infos.Where(d => d.ProductId == Stinger2ProductId && d.UsagePage == 0xff90 && d.Usage == 0x303)
            .GroupBy(d => Stinger2Receiver(d.Path), StringComparer.Ordinal).OrderBy(g => g.Key, StringComparer.Ordinal).ToArray();
        bool appRunning = stinger2.StartPoll(receivers.Select(g => g.Key));
        if (stinger2PlainReceiver is null || (stinger2Suffixed.Count == 0 && !receivers.Any(g => g.Key == stinger2PlainReceiver)))
            stinger2PlainReceiver = receivers.Select(g => g.Key).FirstOrDefault(r => !stinger2Suffixed.Contains(r)) ?? stinger2PlainReceiver;
        for (int i = 0; i < receivers.Length; i++)
        {
            token.ThrowIfCancellationRequested();
            var d = receivers[i].First(); string receiver = receivers[i].Key;
            bool plain = receiver == stinger2PlainReceiver; if (!plain) stinger2Suffixed.Add(receiver);
            string key = plain ? $"hyperx:{Stinger2ProductId:x4}" : $"hyperx:{Stinger2ProductId:x4}:{receiver}";
            double now = monotonic();
            diagnostics.Add($"[HyperX] pid={Stinger2ProductId:x4} 'HyperX Cloud Stinger 2 Wireless' receiver={receiver} iface={d.InterfaceNumber} {d.UsagePage:x4}:{d.Usage:x4}");
            // A repeated reading carries the key this receiver has now (another receiver may have come or gone).
            if (!stinger2.TryBegin(receiver, now, appRunning, diagnostics, out var shown)) { if (shown is not null) output.Add(shown with { Key = key }); continue; }
            var round = QueryStinger2(d.Path, token);
            bool answered = round is { } value && (!value.Linked || value.Level is not null);
            DeviceStatus? reading = null;
            if (answered && round!.Value.Linked)
            {
                int? state = round.Value.State;
                reading = new(key, "HyperX Cloud Stinger 2 Wireless", round.Value.Level, state is 1 or 2, true, Name, Kind: "headset", ChargingKnown: state is not null, Full: state == 2);
            }
            else if (answered) diagnostics.Add("  the headset is off or out of range");
            if (stinger2.Complete(receiver, now, answered, reading, diagnostics) is { } status) output.Add(status with { Key = key });
        }
    }
}
