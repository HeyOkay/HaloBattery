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

/// <summary>What each slot last read: a slot gets a row only once it has been seen online; after
/// that its last level stays greyed for <see cref="RongyuanSlots.HoldSeconds"/> while the receiver
/// reports it offline or does not answer, then the row goes away (no unbounded offline icon).</summary>
public sealed class RongyuanSlotMemory
{
    private Dictionary<string, (int Level, double When)> seen = new(StringComparer.Ordinal);
    public IReadOnlyDictionary<string, (int Level, double When)> Snapshot() => new Dictionary<string, (int Level, double When)>(seen, StringComparer.Ordinal);
    public void Restore(IReadOnlyDictionary<string, (int Level, double When)> snapshot) => seen = new(snapshot, StringComparer.Ordinal);
    public bool Seen(string key) => seen.ContainsKey(key);

    /// <param name="now">Read only when needed (a live level, or a slot seen before).</param>
    public DeviceStatus? Row(string key, string name, string slot, string source, int? onlineLevel, Func<double> now)
    {
        if (onlineLevel is int level) { seen[key] = (level, now()); return new(key, name, level, false, true, source, Kind: slot, ChargingKnown: false); }
        if (!seen.TryGetValue(key, out var kept) || now() - kept.When >= RongyuanSlots.HoldSeconds) return null;
        return new(key, name, kept.Level, false, false, source, Kind: slot, ChargingKnown: false);
    }
}
