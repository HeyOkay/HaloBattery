using HaloBattery.Core.Abstractions;

namespace HaloBattery.Core.Providers.Vendors;

/// <summary>The two device slots of a Rongyuan (RY, ROYUAN) 2.4 GHz receiver's status reply.
/// The receiver answers the read-only `00 F7` feature request (report id 0, zero padded) with one
/// frame that describes a paired keyboard AND a paired mouse. Counting the report-id byte as [0]:
///   [2] keyboard level, [3] mouse level, [4] keyboard link, [5] mouse link (0 = connected),
///   [7] connected device types (1 keyboard, 2 mouse, 3 both).
/// Byte meanings: MonsGeek / EPOMAKER Driver v4 `___dongleCheck24GStatusByF7` (see the MonsGeek
/// FUN60 Pro and ROYUAN sections of docs/protocols.md). Reading both slots from the same reply, and
/// listing a slot only after it has been seen online, follows qu1ncky/BatteryTray
/// src/providers/rongyuan.rs @0d0cb99 (MIT; facts only, no code taken).
/// Halo is narrower than that source on purpose: a slot counts as online only with a level of
/// 1-100 AND its device-type bit set. A ROYUAN keyboard receiver answers `00 01 4d 00 00 00 01 01`
/// (mouse link 0, mouse level 0, type 1), which a link-byte-only rule would list as a mouse that
/// is not there; a level of 0 is the receiver answering before the device has reported.</summary>
public static class RongyuanSlots
{
    public const string Keyboard = "keyboard", Mouse = "mouse";
    public const double HoldSeconds = 300;
    public const string NeutralMouse = "Rongyuan 2.4 GHz mouse", NeutralKeyboard = "Rongyuan 2.4 GHz keyboard";

    /// <summary>The slot's level while that device is online, else null. <paramref name="reply"/>
    /// starts with the report-id byte (any id: the AJ-series path reads report 5).</summary>
    public static int? OnlineLevel(ReadOnlySpan<byte> reply, string slot)
    {
        if (reply.Length < 8 || reply[7] is < 1 or > 3) return null;
        bool mouse = slot == Mouse;
        int level = reply[mouse ? 3 : 2], link = reply[mouse ? 5 : 4], bit = mouse ? 2 : 1;
        return link == 0 && (reply[7] & bit) != 0 && level is >= 1 and <= 100 ? level : null;
    }

    private static readonly HashSet<string> GenericWords = new(StringComparer.OrdinalIgnoreCase)
    { "2.4g", "2.4ghz", "2.4", "g", "ghz", "wireless", "receiver", "dongle", "mouse", "keyboard", "usb", "gaming", "rf", "hid", "device", "adapter", "1k", "2k", "4k", "8k" };

    /// <summary>One shared receiver id ships with mice and keyboards of several brands and the reply
    /// never names the device, so the row is named from the receiver's product string only when that
    /// string names something beyond generic words ("2.4G Wireless Mouse" names nobody).</summary>
    public static string SlotName(string? product, string slot)
    {
        string p = (product ?? "").Trim().Trim('\u001c', '\u001d', '\u001e', '\u001f').Trim();
        bool named = p.Split([' ', '-', '_', '/', '(', ')'], StringSplitOptions.RemoveEmptyEntries).Any(word => !GenericWords.Contains(word));
        if (!named) return slot == Mouse ? NeutralMouse : NeutralKeyboard;
        return p.Contains(slot, StringComparison.OrdinalIgnoreCase) ? p : $"{p} ({slot})";
    }
}

/// <summary>A slot's last online level, when it was read, and the receiver collection (HID path)
/// whose reply carried it.</summary>
public readonly record struct RongyuanSlotSample(int Level, double When, string Receiver);

/// <summary>What each slot last read: a slot gets a row only once it has been seen online; after
/// that its last level stays greyed for <see cref="RongyuanSlots.HoldSeconds"/> while the receiver
/// reports it offline or does not answer, then the row goes away (no unbounded offline icon).
/// The row key names only the receiver id, so a kept level is bound to the receiver path it was
/// read from: a same-id receiver at another path (another physical receiver) never shows it, and
/// the sample is dropped. The readers also <see cref="Forget"/> a receiver's samples when an
/// enumeration that worked no longer lists it (never after a failed one), which covers another
/// receiver plugged into the same port later. A swap into the same port between two polls has the
/// same path and is not seen.</summary>
public sealed class RongyuanSlotMemory
{
    private Dictionary<string, RongyuanSlotSample> seen = new(StringComparer.Ordinal);
    public IReadOnlyDictionary<string, RongyuanSlotSample> Snapshot() => new Dictionary<string, RongyuanSlotSample>(seen, StringComparer.Ordinal);
    public void Restore(IReadOnlyDictionary<string, RongyuanSlotSample> snapshot) => seen = new(snapshot, StringComparer.Ordinal);
    public bool Seen(string key) => seen.ContainsKey(key);
    /// <summary>Drops every kept sample whose key matches.</summary>
    public void Forget(Func<string, bool> key) { foreach (string k in seen.Keys.Where(key).ToArray()) seen.Remove(k); }

    /// <summary>The one receiver collection (HID path) whose own reply may fill the row of
    /// <paramref name="key"/> when several same-id receivers are listed: the one its kept sample came
    /// from while that one is still listed, else the first listed. A level read from another
    /// receiver's reply is never stored under this one's path.</summary>
    public string Owner(string key, IReadOnlyList<string> receivers) => Holder(key, receivers) ?? receivers[0];

    /// <summary>The listed receiver the row's kept sample came from, or null (no sample, or its
    /// receiver is not listed). The readers ask this receiver in every poll even when another
    /// same-id receiver already answered the other slot, so its level stays live.</summary>
    public string? Holder(string key, IReadOnlyList<string> receivers) => seen.TryGetValue(key, out var kept) && receivers.Contains(kept.Receiver) ? kept.Receiver : null;

    /// <param name="receiver">The receiver collection's path this poll read (or would have read).</param>
    /// <param name="now">Read only when needed (a live level, or a slot seen before on this receiver).</param>
    public DeviceStatus? Row(string key, string receiver, string name, string slot, string source, int? onlineLevel, Func<double> now)
    {
        if (onlineLevel is int level) { seen[key] = new(level, now(), receiver); return new(key, name, level, false, true, source, Kind: slot, ChargingKnown: false); }
        if (!seen.TryGetValue(key, out var kept)) return null;
        if (!string.Equals(kept.Receiver, receiver, StringComparison.Ordinal)) { seen.Remove(key); return null; }
        if (now() - kept.When >= RongyuanSlots.HoldSeconds) return null;
        return new(key, name, kept.Level, false, false, source, Kind: slot, ChargingKnown: false);
    }
}
