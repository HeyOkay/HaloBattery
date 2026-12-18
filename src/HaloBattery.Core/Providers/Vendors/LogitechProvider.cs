using System.Text;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Transport;

namespace HaloBattery.Core.Providers.Vendors;

// Read-only protocol sources: providers/logitech.py; Solaar e7304c4
// lib/logitech_receiver/hidpp20_constants.py L37-55,90 and hidpp10_constants.py
// L130-138,188-190. G535 register/calibration: HeadsetControl logitech_g535.hpp.
// PRO X3 FF43 collection scope: OpenLogi PR2191 / HaloBattery PR465.
// This is HID++ only; Centurion and G435/RTK are separate protocols.
public sealed class LogitechProvider(IHidTransport transport, IClock? clock = null) : IDeviceProvider
{
    private readonly IClock clock = clock ?? new SystemClock();
    private readonly SemaphoreSlim pollGate = new(1, 1);
    private readonly List<string> diagnostics = [];
    private readonly Dictionary<(int Pid, string Instance, int Index), (string Name, string Kind, string Unit)> identities = [];
    private readonly HashSet<(int Pid, string Instance, int Index)> asleep = [];
    private readonly Dictionary<string, (DeviceStatus Status, double At)> last = [];
    private readonly Dictionary<(int Pid, string Instance, int Index), string> slotKeys = [];
    private readonly Dictionary<string, int> discharge = [];
    public string Name => "logitech";
    public IReadOnlyList<string> Diagnostics => diagnostics.ToArray();
    public const double AsleepKeep = 300;
    public const double Timeout = .6;
    public const double PingTimeout = 2;
    // Every 046D:C5xx id is a receiver (Unifying, Bolt, LIGHTSPEED, Nano), as qu1ncky/BatteryTray
    // src/providers/logitech.rs @0d0cb99 (MIT) treats them; the 24-id list this replaced lay inside that range.
    public static bool IsReceiver(int pid, string product) => pid is >= 0xc500 and <= 0xc5ff || product.Contains("receiver", StringComparison.OrdinalIgnoreCase);
    // Webcams (046D:0800-09FF) are never opened: BatteryTray logitech.rs @0d0cb99 skips them because they lock up.
    public static bool IsWebcam(int pid) => pid is >= 0x0800 and <= 0x09ff;
    private static readonly IReadOnlyDictionary<int, string> Headsets = new Dictionary<int, string>
    {
        [0x0a66] = "Logitech G533", [0x0ac4] = "Logitech G535", [0x0a5c] = "Logitech G633", [0x0a89] = "Logitech G635",
        [0x0a5b] = "Logitech G933", [0x0a87] = "Logitech G935", [0x0ab5] = "Logitech G733", [0x0afe] = "Logitech G733",
        [0x0b1f] = "Logitech G733", [0x0aa7] = "Logitech G PRO", [0x0aaa] = "Logitech G PRO X", [0x0aba] = "Logitech G PRO X",
        [0x0afb] = "Logitech G PRO X 2", [0x0afc] = "Logitech G PRO X 2"
    };
    private static readonly (int Mv, int Level)[] VoltageCurve = [(4186, 100), (4067, 90), (3989, 80), (3922, 70), (3859, 60), (3811, 50), (3778, 40), (3751, 30), (3717, 20), (3671, 10), (3646, 5), (3579, 2), (3500, 0)];
    private static readonly (int Mv, int Level)[] HeadsetCurve = [(4175, 100), (3817, 50), (3766, 30), (3730, 20), (3664, 5), (3310, 0)];
    public static int VoltageToPercent(int mv) => Curve(mv, VoltageCurve);
    public static int HeadsetVoltageToPercent(int mv) => Curve(mv, HeadsetCurve);
    private static int Curve(int mv, (int Mv, int Level)[] curve)
    {
        if (mv >= curve[0].Mv) return 100;
        for (int i = 1; i < curve.Length; i++)
            if (mv >= curve[i].Mv) return (int)Math.Round(curve[i].Level + (mv - curve[i].Mv) * (double)(curve[i - 1].Level - curve[i].Level) / (curve[i - 1].Mv - curve[i].Mv), MidpointRounding.ToEven);
        return 0;
    }
    private static (int Level, string Grade)? Grade(int flags) => flags switch { 8 => (90, "full"), 4 => (50, "good"), 2 => (20, "low"), 1 => (5, "critical"), _ => null };
    private static (int Level, string Grade)? RegisterGrade(int flags) => flags switch { 7 => (90, "full"), 5 => (50, "good"), 3 => (20, "low"), 1 => (5, "critical"), _ => null };
    public static bool ChargeComplete(int feature, byte[]? parameters) => feature == 0x1001 && parameters is { Length: >= 3 } && (parameters[2] & 0x80) != 0 && (parameters[2] & 3) == 1;
    public static (int? Level, bool Charging, string Approx) ParseBattery(int feature, byte[]? p)
    {
        if (p is not { Length: >= 3 }) return (null, false, "");
        bool charging = p[2] is 1 or 2 or 3 or 4;
        if (feature == 0x1004)
        {
            if (p[0] is > 0 and <= 100) return (p[0], charging, "");
            if (p[0] == 0 && Grade(p[1]) is { } grade) return (grade.Level, charging, $"about {grade.Level}% ({grade.Grade})");
            return (null, false, "");
        }
        if (feature == 0x1000)
        {
            // Battery status: [level][next level][status]. Some devices send level 0 while on their cable
            // (an MX Ergo answered 00 00 03, #878). Status 3 is "charge complete": full, so 100 %. Statuses
            // 1, 2 and 4 are charging with no level, which the poll shows like a voltage device that
            // gives none while it charges. Level 0 on battery stays unknown.
            if (p[0] is > 0 and <= 100) return (p[0], charging, "");
            if (p[0] == 0 && p[2] == 3) return (100, true, "");
            return (null, p[0] == 0 && charging, "");
        }
        if (feature is 0x1001 or 0x1f20)
        {
            int mv = p[0] * 256 + p[1];
            if (feature == 0x1f20 && (p[2] & 1) == 0 || mv is < 2500 or > 5000) return (null, false, "");
            return (VoltageToPercent(mv), (p[2] & (feature == 0x1001 ? 0x80 : 2)) != 0, "");
        }
        return (null, false, "");
    }
    public static (int? Level, bool Charging, string Approx) ParseRegisterBattery(int register, byte[]? p)
    {
        if (register == 0x0d && p is { Length: >= 3 } && p[0] is > 0 and <= 100) return (p[0], (p[2] & 0xf0) is 0x50 or 0x90, "");
        if (register == 7 && p is { Length: >= 2 })
        {
            bool charging = (p[1] & 0x21) == 0x21 || (p[1] & 0x22) == 0x22;
            return RegisterGrade(p[0]) is { } grade ? (grade.Level, charging, $"about {grade.Level}% ({grade.Grade})") : (null, charging, "");
        }
        return (null, false, "");
    }
    public static (int? Level, bool Charging) ParseHeadsetVoltage(byte[]? report)
    {
        if (report is not { Length: >= 7 }) return (null, false);
        int mv = report[4] * 256 + report[5];
        return mv is >= 2500 and <= 5000 ? (HeadsetVoltageToPercent(mv), report[6] == 3) : (null, false);
    }
    public static string Instance(HidDeviceInfo info)
    {
        var parts = Encoding.ASCII.GetString(info.Path.Where(value => value < 128).ToArray()).Split('#');
        string instance = parts.Length > 2 ? parts[2].ToLowerInvariant() : "";
        int end = instance.LastIndexOf('&');
        return end < 0 ? instance : instance[..end];
    }
    public static Dictionary<(int Pid, string Instance), Dictionary<int, byte[]>> Collections(IReadOnlyList<HidDeviceInfo> infos)
    {
        Dictionary<(int Pid, string Instance), Dictionary<int, byte[]>> groups = [], pro = [];
        Dictionary<(int Pid, string Instance), byte[]> headsets = [], alternatives = [];
        static Dictionary<int, byte[]> Paths(Dictionary<(int, string), Dictionary<int, byte[]>> map, (int, string) key)
        {
            if (!map.TryGetValue(key, out var value)) map[key] = value = [];
            return value;
        }
        foreach (var info in infos)
        {
            if (IsWebcam(info.ProductId)) continue;
            var key = ((int)info.ProductId, Instance(info));
            if (info.UsagePage == 0xff00 && info.Usage is 1 or 2) Paths(groups, key)[info.Usage] = info.Path;
            else if (info.ProductId is 0xc54f or 0xc0a9 && info.UsagePage == 0xff43 && info.Usage is 0x301 or 0x302) Paths(pro, key)[info.Usage - 0x300] = info.Path;
            else if (Headsets.ContainsKey(info.ProductId) && (info.ProductId == 0x0ac4 ? info.UsagePage == 0xc && info.Usage == 1 : info.UsagePage == 0xff43 && info.Usage == 0x202))
            {
                headsets[key] = info.Path;
                if (info.ProductId == 0x0ac4 && infos.FirstOrDefault(other => other.ProductId == info.ProductId && other.UsagePage == 0xff43 && other.Usage == 0x202) is { } alternative) alternatives[key] = alternative.Path;
            }
        }
        foreach (var (key, paths) in pro) foreach (var (usage, path) in paths) Paths(groups, key).TryAdd(usage, path);
        foreach (var (key, path) in headsets)
            if (!groups.TryGetValue(key, out var paths) || !paths.ContainsKey(2))
            {
                Paths(groups, key)[2] = path;
                if (alternatives.TryGetValue(key, out var alternative)) groups[key][3] = alternative;
            }
        return groups;
    }
    public async Task<IReadOnlyList<DeviceStatus>> PollAsync(CancellationToken cancellationToken = default)
    {
        await pollGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            diagnostics.Clear();
            IReadOnlyList<HidDeviceInfo> infos;
            // An enumeration failure is global, not device absence (#653): the poll fails.
            try { infos = transport.Enumerate(0x046d); }
            catch (Exception error) when (error is not OperationCanceledException) { diagnostics.Add("[Logitech] enumeration failed"); throw; }
            var groups = Collections(infos);
            var repeats = groups.Keys.GroupBy(key => key.Pid).Where(group => group.Count() > 1).Select(group => group.Key).ToHashSet();
            Dictionary<string, DeviceStatus> found = [];
            HashSet<string> failedKeys = [];
            int groupNumber = 0;
            foreach (var ((pid, instance), paths) in groups)
            {
                groupNumber++;
                cancellationToken.ThrowIfCancellationRequested();
                if (!paths.TryGetValue(2, out var longPath)) continue;
                string product = infos.FirstOrDefault(info => info.ProductId == pid)?.Product ?? "";
                bool receiver = IsReceiver(pid, product);
                diagnostics.Add($"[Logitech] pid={pid:x4} '{product}' group={groupNumber}{(Headsets.ContainsKey(pid) ? " (headset)" : "")}");
                diagnostics.Add("  collections=" + string.Join(",", infos.Where(info => paths.Values.Any(path => path.AsSpan().SequenceEqual(info.Path)))
                    .Select(info => $"{info.UsagePage:x4}:{info.Usage:x4}")));
                // Each physical receiver is isolated (#653): its readings are kept only when all of
                // its I/O completed. ReadAsync can replace a slot key or remember a discharge level;
                // those cache changes are rolled back when the receiver fails.
                List<DeviceStatus> readings = [];
                List<string> ioErrors = [];
                var previous = (Last: new Dictionary<string, (DeviceStatus Status, double At)>(last), SlotKeys: new Dictionary<(int Pid, string Instance, int Index), string>(slotKeys), Discharge: new Dictionary<string, int>(discharge));
                bool failed = false;
                LogitechHidppChannel? channel = null;
                int? index = null;
                string phase = "open";
                // Any exception that escapes this receiver (cancellation, a TimeoutException, or an
                // unexpected error) ends the poll; ReadAsync may already have replaced a slot key,
                // dropped a kept reading or remembered a discharge level, so roll those back first.
                try
                {
                    try
                    {
                        channel = LogitechHidppChannel.Open(transport, paths.GetValueOrDefault(1), longPath, paths.GetValueOrDefault(3), clock, ioErrors);
                        phase = "request";
                        foreach (int slot in receiver ? Enumerable.Range(1, 6) : [255])
                        {
                            index = slot;
                            var status = await ReadAsync(channel, pid, slot, instance, repeats.Contains(pid), cancellationToken).ConfigureAwait(false);
                            // A directly connected HID++ 1.0 device answers on index 0x00 instead of 0xFF; 0xFF
                            // said "no such device" (error 08), so it is asked there (BatteryTray logitech.rs
                            // @0d0cb99). Headsets and the PRO X3 cable keep 0xFF only.
                            if (status is null && slot == 255 && noDevice && RetriesIndexZero(pid))
                            {
                                index = 0;
                                status = await ReadAsync(channel, pid, 0, instance, repeats.Contains(pid), cancellationToken).ConfigureAwait(false);
                            }
                            if (status is not null) readings.Add(status);
                        }
                    }
                    catch (Exception error) when (error is IOException or ArgumentException or System.ComponentModel.Win32Exception)
                    {
                        failed = true;
                        diagnostics.Add($"  I/O failed phase={phase} idx={(index is { } value ? value.ToString(System.Globalization.CultureInfo.InvariantCulture) : "None")} {error.GetType().Name} errno={LogitechHidppChannel.Errno(error)}");
                    }
                    finally
                    {
                        try { channel?.Close(); }
                        finally
                        {
                            string at = index is { } value ? value.ToString(System.Globalization.CultureInfo.InvariantCulture) : "None";
                            foreach (string error in ioErrors) diagnostics.Add($"  I/O failed idx={at} {error}");
                            failed |= ioErrors.Count > 0;
                        }
                    }
                }
                catch
                {
                    RestoreCaches(previous.Last, previous.SlotKeys, previous.Discharge);
                    throw;
                }
                if (failed)
                {
                    RestoreCaches(previous.Last, previous.SlotKeys, previous.Discharge);
                    foreach (var (slot, key) in slotKeys)
                        if (slot.Pid == pid && slot.Instance == instance) failedKeys.Add(key);
                    diagnostics.Add("  device readings discarded; cached values are stale");
                    continue;
                }
                // The same device on the cable and through the receiver: charging wins.
                foreach (var status in readings)
                    if (!found.ContainsKey(status.Key) || status.Charging) found[status.Key] = status;
            }
            double now = clock.UnixSeconds;
            var output = found.Values.ToList();
            foreach (var status in output) last[status.Key] = (status, now);
            foreach (var (key, previous) in last.ToArray())
                if (!found.ContainsKey(key))
                {
                    if (now - previous.At < AsleepKeep && groups.Count > 0)
                    {
                        bool stale = failedKeys.Contains(key);
                        output.Add(previous.Status with
                        {
                            Online = false, PollingStale = stale, Charging = !stale && previous.Status.Charging,
                            ChargingKnown = !stale && previous.Status.ChargingKnown, WakeOnInput = false,
                            UiParams = new Dictionary<string, object?>(previous.Status.UiParams)
                        });
                    }
                    else last.Remove(key);
                }
            return output;
        }
        finally { pollGate.Release(); }
    }
    private void RestoreCaches(Dictionary<string, (DeviceStatus Status, double At)> lastBefore,
        Dictionary<(int Pid, string Instance, int Index), string> slotKeysBefore, Dictionary<string, int> dischargeBefore)
    {
        last.Clear(); foreach (var pair in lastBefore) last[pair.Key] = pair.Value;
        slotKeys.Clear(); foreach (var pair in slotKeysBefore) slotKeys[pair.Key] = pair.Value;
        discharge.Clear(); foreach (var pair in dischargeBefore) discharge[pair.Key] = pair.Value;
    }
    // Set by the last ping: it answered HID++ error 08 (no device at that index).
    private bool noDevice;
    private static bool RetriesIndexZero(int pid) => !Headsets.ContainsKey(pid) && pid != 0xc0a9;
    public async Task<bool> PingAsync(LogitechHidppChannel channel, int pid, string instance, int index, CancellationToken cancellationToken = default)
    {
        var slot = (pid, instance, index); noDevice = false;
        var reply = await channel.RequestAsync(index, 0, 1, timeout: asleep.Contains(slot) ? Timeout : PingTimeout, cancellationToken: cancellationToken).ConfigureAwait(false);
        if (reply is { Length: >= 3 }) { asleep.Remove(slot); return true; }
        noDevice = channel.Error && channel.ErrorCode == 8;
        string name = identities.GetValueOrDefault(slot).Name;
        if (string.IsNullOrEmpty(name)) name = "paired device";
        if (!channel.Error) { asleep.Add(slot); diagnostics.Add($"  idx={index} '{name}': no answer (asleep)"); return false; }
        asleep.Remove(slot);
        if (channel.ErrorCode == 8) identities.Remove(slot);
        else diagnostics.Add(channel.ErrorCode switch { 9 or 4 => $"  idx={index} '{name}': switched off or out of range", 1 => $"  idx={index}: HID++ 1.0 device", _ => $"  idx={index}: error {channel.ErrorCode:x2}" });
        return false;
    }
    private string Key((int Pid, string Instance, int Index) slot, bool multi, string unit = "")
    {
        string key = unit.Length > 0 ? "logitech:" + unit : $"logitech:{(multi ? slot.Instance + ":" : "")}{slot.Pid:x4}:{slot.Index}";
        if (slotKeys.TryGetValue(slot, out var old) && old != key) last.Remove(old);
        slotKeys[slot] = key;
        return key;
    }
    public async Task<DeviceStatus?> ReadAsync(LogitechHidppChannel channel, int pid, int index, string instance = "", bool multi = false, CancellationToken cancellationToken = default)
    {
        var slot = (pid, instance, index);
        if (pid == 0x0ac4 && !channel.HasShort)
        {
            var report = await channel.ReadHeadsetRegisterAsync(index, 0x0d, cancellationToken: cancellationToken).ConfigureAwait(false);
            var headset = ParseHeadsetVoltage(report);
            if (headset.Level is not null)
            {
                diagnostics.Add($"  idx={index} '{Headsets[pid]}': register 0d: {report![4] * 256 + report[5]} mV -> {headset.Level}%{(headset.Charging ? " (charging)" : "")}");
                return new(Key(slot, multi), Headsets[pid], headset.Level, headset.Charging, Source: Name, Kind: "headset");
            }
            diagnostics.Add($"  idx={index}: register 0d: {(report is null ? "no answer" : string.Join(" ", report.Take(7).Select(value => value.ToString("x2"))) + " (no battery voltage)")}");
        }
        if (!await PingAsync(channel, pid, instance, index, cancellationToken).ConfigureAwait(false))
        {
            if (!channel.Error || channel.ErrorCode != 1) return null;
            var oldProtocol = await RegisterBatteryAsync(channel, slot, multi, cancellationToken).ConfigureAwait(false);
            if (oldProtocol is null) diagnostics.Add($"  idx={index}: no battery register answered");
            return oldProtocol;
        }
        if (!identities.TryGetValue(slot, out var identity))
        {
            identity = await channel.IdentityAsync(index, cancellationToken).ConfigureAwait(false);
            if (identity.Name.Length > 0 || identity.Unit.Length > 0) identities[slot] = identity;
        }
        var (name, kind, unit) = identity;
        if (Headsets.TryGetValue(pid, out var headsetName)) { if (name.Length == 0) name = headsetName; kind = "headset"; }
        if (pid == 0xc525) { name = "Logitech MX Revolution"; kind = "mouse"; }
        if (name.Length == 0) name = "Logitech device";
        // 0x1000 "charging" with level 0 is kept as a last resort: a later feature or the 1.0 registers
        // may still give a usable reading (e.g. a charge-complete voltage report), PR #879 review.
        bool chargingWithoutLevel = false;
        foreach (int feature in new[] { 0x1004, 0x1000, 0x1001, 0x1f20 })
        {
            int fi = await channel.FeatureIndexAsync(index, feature, cancellationToken).ConfigureAwait(false);
            if (fi == 0) continue;
            var parameters = await channel.RequestAsync(index, fi, feature == 0x1004 ? 1 : 0, cancellationToken: cancellationToken).ConfigureAwait(false);
            if (parameters is null)
            {
                if (feature == 0x1f20 && channel.Error) diagnostics.Add($"  idx={index} '{name}': headset connected but inactive");
                continue;
            }
            var (level, charging, approx) = ParseBattery(feature, parameters);
            diagnostics.Add($"  idx={index} '{name}' unit={(unit.Length > 0 ? unit : "?")} feature {feature:x4}: {string.Join(" ", parameters.Take(4).Select(value => value.ToString("x2")))} -> {(approx.Length > 0 ? approx : (level?.ToString() ?? "None") + "%")}{(charging ? " (charging)" : "")}");
            if (level is null)
            {
                if (feature == 0x1000 && charging) chargingWithoutLevel = true;
                continue;
            }
            string key = Key(slot, multi, unit);
            if (feature == 0x1000 && !charging) discharge[key] = level.Value;
            if (feature is 0x1001 or 0x1f20)
            {
                if (!charging) discharge[key] = level.Value;
                else if (!ChargeComplete(feature, parameters)) return ChargingWithoutLevel(key, name, kind);
                else level = 100;
            }
            return new(key, name, level, charging, Source: Name, Kind: kind, Approx: approx, UiMessage: approx.Length > 0 ? "state.approx_grade" : "", UiParams: approx.Length > 0 ? new Dictionary<string, object?> { ["level"] = level, ["grade"] = Grade(parameters[1])!.Value.Grade } : null);
        }
        var fallback = await RegisterBatteryAsync(channel, slot, multi, cancellationToken).ConfigureAwait(false);
        if (fallback is null && chargingWithoutLevel) return ChargingWithoutLevel(Key(slot, multi, unit), name, kind);
        if (fallback is null) diagnostics.Add($"  idx={index} '{name}': no battery reading");
        return fallback;
    }
    /// <summary>Charging with no level from the device: the level it had on battery before, or unknown.</summary>
    private DeviceStatus ChargingWithoutLevel(string key, string name, string kind)
    {
        if (discharge.TryGetValue(key, out var before)) return new(key, name, before, true, Source: Name, Kind: kind, Approx: $"charging (about {before}% before it was plugged in)", UiMessage: "state.charging_was", UiParams: new Dictionary<string, object?> { ["level"] = before });
        return new(key, name, Charging: true, Source: Name, Kind: kind, Approx: "charging (level not reported while charging)", UiMessage: "state.charging_level_unknown");
    }
    private async Task<DeviceStatus?> RegisterBatteryAsync(LogitechHidppChannel channel, (int Pid, string Instance, int Index) slot, bool multi, CancellationToken cancellationToken)
    {
        foreach (int register in new[] { 0x0d, 7 })
        {
            var parameters = await channel.ReadRegisterAsync(slot.Index, register, cancellationToken: cancellationToken).ConfigureAwait(false);
            var (level, charging, approx) = ParseRegisterBattery(register, parameters);
            if (level is null) continue;
            string name = identities.GetValueOrDefault(slot).Name ?? "", kind = "";
            if (name.Length == 0) name = "Logitech device";
            if (slot.Pid == 0xc525) { name = "Logitech MX Revolution"; kind = "mouse"; }
            diagnostics.Add($"  idx={slot.Index} '{name}': register {register:x2}: {(approx.Length > 0 ? approx : level + "%")}{(charging ? " (charging)" : "")}");
            return new(Key(slot, multi), name, level, charging, Source: Name, Approx: approx, Kind: kind, UiMessage: approx.Length > 0 ? "state.approx_grade" : "", UiParams: approx.Length > 0 ? new Dictionary<string, object?> { ["level"] = level, ["grade"] = RegisterGrade(parameters![0])!.Value.Grade } : null);
        }
        return null;
    }
}
