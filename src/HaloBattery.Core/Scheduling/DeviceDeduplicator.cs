using System.Text;
using HaloBattery.Core.Abstractions;

namespace HaloBattery.Core.Scheduling;

/// <summary>Presentation merge from halo_battery.pyw dedupe_controllers/drop_bluetooth_duplicates.
/// Cable/dongle identity remains provider-owned: never infer a hardware identity from a model name.</summary>
public static class DeviceDeduplicator
{
    private static readonly HashSet<string> TransportWords = ["bt", "ble", "bluetooth", "wireless", "dongle", "receiver", "headset", "usb"];
    private static readonly string[] GamepadWords = ["controller", "gamepad", "joystick", "joy-con"];

    /// <summary>Shared cable/receiver priority used by VaxeeProvider.poll and WLmouseProvider.poll:
    /// a live charging observation wins, otherwise the cable is preferred. Call only with a
    /// provider-proven physical identity, never a display name, model or VID/PID alone.
    /// Providers with different transport policy keep their own merge in Phase 3.</summary>
    public static IReadOnlyList<DeviceStatus> MergeWiredAndDongle(IEnumerable<TransportReading> readings)
    {
        TransportReading[] all = readings.ToArray();
        if (all.Any(r => string.IsNullOrEmpty(r.PhysicalIdentity)))
            throw new ArgumentException("Cable/receiver merging requires an explicit proven physical identity.", nameof(readings));
        return all.GroupBy(r => (r.Status.Source, r.PhysicalIdentity))
            .Select(group => group.OrderByDescending(r => r.Status.Online && !r.Status.PollingStale && r.Status.Level is not null)
                .ThenByDescending(r => r.Status.ChargingKnown && r.Status.Charging)
                .ThenByDescending(r => r.Wired).First().Status).ToArray();
    }

    public static string Family(string name)
    {
        var text = new StringBuilder();
        foreach (Rune rune in name.ToLowerInvariant().EnumerateRunes())
            text.Append(Rune.IsLetterOrDigit(rune) ? rune.ToString() : " ");
        return string.Join(' ', text.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries).Where(word => !TransportWords.Contains(word)));
    }

    public static IReadOnlyList<DeviceStatus> Merge(IEnumerable<DeviceStatus> values) => Merge(values, null);

    /// <summary>Bluetooth merge, then the standard-HID fallback rule (halo_battery.pyw
    /// App.poll_all: a vendor protocol always wins over the standard-HID fallback).</summary>
    public static IReadOnlyList<DeviceStatus> Merge(IEnumerable<DeviceStatus> values, ISet<string>? hidDuplicatesLogged, Action<string>? log = null,
        ISet<string>? phoneFallbacksLogged = null) =>
        DropHidBatteryDuplicates(DropPhoneLinkFallbacks(MergeBluetooth(DropBluetoothCopiesOfDirectReads(values)), phoneFallbacksLogged ?? new HashSet<string>(StringComparer.Ordinal), log),
            hidDuplicatesLogged ?? new HashSet<string>(StringComparer.Ordinal), log);

    // Readers that talk to a Bluetooth device directly, by source, and the key prefix before the
    // device's 12-digit Bluetooth address in their entries' keys.
    private static readonly (string Source, string Prefix)[] DirectBluetoothReaders = [("huawei_buds", "huawei:")];

    /// <summary>A reader that read a Bluetooth device itself (HUAWEI FreeBuds, #663) proves its
    /// address in the entry key; Windows' own single-level entry for that address ("bt:&lt;address&gt;")
    /// is then a duplicate and is hidden, also while the direct reading is greyed. Matched by
    /// address, never by name.</summary>
    public static IReadOnlyList<DeviceStatus> DropBluetoothCopiesOfDirectReads(IEnumerable<DeviceStatus> values)
    {
        DeviceStatus[] all = values.ToArray();
        var read = new HashSet<string>(StringComparer.Ordinal);
        foreach (var status in all)
            foreach (var (source, prefix) in DirectBluetoothReaders)
                if (status.Source == source && status.Level is not null && status.Key.StartsWith(prefix, StringComparison.Ordinal) &&
                    status.Key.Length >= prefix.Length + 12 && status.Key.AsSpan(prefix.Length, 12).ToString() is var address &&
                    address.All(Uri.IsHexDigit) && (status.Key.Length == prefix.Length + 12 || status.Key[prefix.Length + 12] == ':'))
                    read.Add("bt:" + address.ToUpperInvariant());
        return read.Count == 0 ? all : all.Where(status => !(status.Source == "bluetooth" && read.Contains(status.Key))).ToArray();
    }

    private static bool Live(DeviceStatus status) => status.Online && !status.PollingStale && status.Level is not null;

    /// <summary>Port of drop_phone_link_fallbacks (halo_battery.pyw, f429396b and bcd34784): one phone
    /// icon when the phone is linked in Phone Link and live over Bluetooth. While Phone Link has a
    /// level (only its age is unconfirmed) that level stays on the one icon, still marked as last
    /// reported, and the Bluetooth copy is hidden. With no Phone Link level at all, the Bluetooth
    /// level is shown as "about NN%" (a phone reports five bars over hands-free) and the grey
    /// Phone Link entry is hidden. Without a live Bluetooth phone of the same name nothing changes.</summary>
    public static IReadOnlyList<DeviceStatus> DropPhoneLinkFallbacks(IEnumerable<DeviceStatus> results, ISet<string> logged, Action<string>? log = null)
    {
        static bool Same(string a, string b) => a.Length > 0 && b.Length > 0 &&
            (a == b || (Math.Min(a.Length, b.Length) >= 6 && (a.Contains(b, StringComparison.Ordinal) || b.Contains(a, StringComparison.Ordinal))));
        DeviceStatus[] all = results.ToArray();
        DeviceStatus[] phones = all.Where(s => IsBluetooth(s) && s.Kind == "phone" && Live(s)).ToArray();
        var hidden = new HashSet<string>(StringComparer.Ordinal);
        var fallback = new HashSet<string>(StringComparer.Ordinal);
        var output = new List<DeviceStatus>();
        foreach (var status in all)
        {
            if (status.Source != "phone_link" || Live(status)) { output.Add(status); continue; }
            string family = Family(status.Name);
            string[] twins = phones.Where(b => Same(family, Family(b.Name))).Select(b => b.Key).ToArray();
            if (twins.Length == 0) { logged.Remove(status.Key); output.Add(status); continue; }
            if (status.Level is not null && !status.PollingStale)
            {
                hidden.UnionWith(twins);
                if (logged.Add(status.Key))
                    log?.Invoke($"[Phone Link] {status.Name} is still connected over Bluetooth, Phone Link's last reported level is shown and the Bluetooth copy is not");
                output.Add(status);
            }
            else
            {
                fallback.UnionWith(twins);
                if (logged.Add(status.Key))
                    log?.Invoke($"[Phone Link] {status.Name} cannot be read, its Bluetooth reading is shown instead (approximate)");
            }
        }
        return output.Where(s => !hidden.Contains(s.Key)).Select(s => fallback.Contains(s.Key) && s.Approx.Length == 0
            ? s with { Approx = $"about {s.Level}%", UiMessage = "state.approx", UiParams = new Dictionary<string, object?> { ["level"] = s.Level } }
            : s).ToArray();
    }

    /// <summary>Port of drop_hid_battery_duplicates (#570): a vendor reading beats the
    /// standard-HID fallback for the same device. The device family name ties a vendor
    /// reading of another collection to the fallback copy, exactly as for Bluetooth
    /// copies; a fallback reading stays when no vendor provider reports the device.
    /// Each dropped key is logged once until it is shown again.</summary>
    public static IReadOnlyList<DeviceStatus> DropHidBatteryDuplicates(IEnumerable<DeviceStatus> results, ISet<string> logged, Action<string>? log = null)
    {
        DeviceStatus[] all = results.ToArray();
        string[] vendors = all.Where(s => s.Source != "hid_battery" && s.Level is not null).Select(s => Family(s.Name)).ToArray();
        var kept = new List<DeviceStatus>();
        foreach (var status in all)
        {
            if (status.Source == "hid_battery")
            {
                // both sides need enough of a name to be a device, not a fragment
                if (Duplicate(Family(status.Name), vendors))
                {
                    if (logged.Add(status.Key))
                        log?.Invoke($"[HID] {status.Name} is read by its own driver, the standard-HID copy is not shown");
                    continue;
                }
                logged.Remove(status.Key);
            }
            kept.Add(status);
        }
        return kept;
    }

    private static IReadOnlyList<DeviceStatus> MergeBluetooth(IEnumerable<DeviceStatus> values)
    {
        DeviceStatus[] all = values.ToArray();
        DeviceStatus[] bt = all.Where(IsBluetooth).ToArray();
        DeviceStatus[] btPads = bt.Where(s => s.Online && !s.PollingStale &&
            (s.Kind == "gamepad" || GamepadWords.Any(word => s.Name.Contains(word, StringComparison.OrdinalIgnoreCase)))).ToArray();
        var families = btPads.Select(s => Family(s.Name)).Where(s => s.Length > 0).ToHashSet(StringComparer.Ordinal);
        DeviceStatus[] merged = all.Where(s => !IsBluetooth(s) &&
            !(s.Source == "xinput" && btPads.Length > 0 && (s.Via == "bluetooth" || families.Contains(Family(s.Name))))).Concat(bt).ToArray();
        string[] hid = merged.Where(s => !IsBluetooth(s) && s.Source != "xinput" && s.Online && !s.PollingStale && s.Level is not null)
            .Select(s => Family(s.Name)).ToArray();
        string[] pads = merged.Where(s => s.Source == "xinput" && s.Online && !s.PollingStale).Select(s => Family(s.Name)).ToArray();
        return merged.Where(s => !IsBluetooth(s) || !Duplicate(Family(s.Name), s.PollingStale ? hid.Concat(pads) : hid)).ToArray();
    }

    private static bool IsBluetooth(DeviceStatus status) => status.Key.StartsWith("bt:", StringComparison.Ordinal) || status.Source == "bluetooth";
    private static bool Duplicate(string family, IEnumerable<string> peers) => family.Length > 0 && peers.Any(peer =>
        family == peer || (Math.Min(family.Length, peer.Length) >= 6 && (family.Contains(peer, StringComparison.Ordinal) || peer.Contains(family, StringComparison.Ordinal))));
}

public sealed record TransportReading(DeviceStatus Status, string PhysicalIdentity, bool Wired);
