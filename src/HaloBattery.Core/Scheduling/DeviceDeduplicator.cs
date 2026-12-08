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

    public static IReadOnlyList<DeviceStatus> Merge(IEnumerable<DeviceStatus> values)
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
