using HaloBattery.Core.Transport;
using HaloBattery.Core.Providers.Vendors.Controllers;

namespace HaloBattery.Core.Providers;

/// <summary>Which XInput slot is the 8BitDo Ultimate 3C+ when other pads are connected too
/// (#553; providers/xinput.py, Python PR #721), and the one other pad that pairing leaves
/// unambiguous. <see cref="Ultimate3cSlot"/> null means no slot is identified.</summary>
public readonly record struct Ultimate3cPairing(int? Ultimate3cSlot, int? NamedSlot = null, string? NamedSlotName = null)
{
    public static readonly Ultimate3cPairing None = new(null);
}

public sealed partial class ControllerProvider
{
    /// <summary>XInput's BATTERY_TYPE_WIRED.</summary>
    public const byte XInputWiredType = 1;
    /// <summary>XInput's BATTERY_TYPE_ALKALINE and BATTERY_TYPE_NIMH: a pad that reports a real
    /// battery, so it is not on a cable. DISCONNECTED (0) and UNKNOWN (0xFF) prove nothing.</summary>
    public static bool IsKnownBatteryType(byte type) => type is 2 or 3;

    /// <summary>
    /// With several pads, Windows.Gaming.Input's list cannot be lined up with the XInput slots,
    /// and the #553 reporter's XInputGetCapabilitiesEx returned no ids. The slot's own XInput
    /// answer does tell the pads apart: the 3C+ dongle presents its pad as battery type "wired",
    /// while a pad on a wireless adapter or on Bluetooth reports its real battery type. A pad on
    /// a USB cable also says "wired", so this only names a slot when all of these hold:
    /// <list type="bullet">
    /// <item>more than one slot is connected (one slot is the exact single-pad pairing instead);</item>
    /// <item>exactly one slot answered its battery query with "wired" - two name neither;</item>
    /// <item>every other slot answered its battery query with a real battery type (alkaline or
    /// NiMH). A failed query or an unknown type is not evidence of a wireless pad: a 3C+ whose
    /// query failed next to a USB pad would otherwise make the USB pad the only "wired" slot
    /// and give it the 3C+'s name and dongle level (review on #746);</item>
    /// <item>Windows lists exactly one 3C+ dongle with a pad on it (2dc8:2069; idle it is 2dc8:207d);</item>
    /// <item>no other 8BitDo device is listed, whose own pad could be the "wired" slot.</item>
    /// </list>
    /// When exactly one other slot and one other report are left and that report is from a vendor
    /// whose Windows.Gaming.Input identity is trusted (Microsoft, GameSir), that pair is
    /// unambiguous too: the slot takes the report's name. Only its name - its level stays its own.
    /// </summary>
    public static Ultimate3cPairing PairUltimate3c(IReadOnlyList<XInputReading> slots, IReadOnlyList<WgiReading> reports)
    {
        if (slots.Count < 2) return Ultimate3cPairing.None;
        var wired = slots.Where(s => s.BatteryAvailable && s.BatteryType == XInputWiredType).ToArray();
        var dongles = reports.Where(IsUltimate3cDongle).ToArray();
        bool other8bitdo = reports.Any(r => r.VendorId == Eightbitdo3cBatteryReader.Vid && !IsUltimate3cDongle(r));
        if (wired.Length != 1 || dongles.Length != 1 || other8bitdo) return Ultimate3cPairing.None;
        int ultimate3cSlot = wired[0].Slot;
        var otherSlots = slots.Where(s => s.Slot != ultimate3cSlot).ToArray();
        if (!otherSlots.All(s => s.BatteryAvailable && IsKnownBatteryType(s.BatteryType))) return Ultimate3cPairing.None;
        var otherReports = reports.Where(r => !IsUltimate3cDongle(r)).ToArray();
        if (otherSlots.Length == 1 && otherReports.Length == 1 && otherReports[0].VendorId is 0x045E or 0x3537
            && otherReports[0].DisplayName is { Length: > 0 } name)
            return new(ultimate3cSlot, otherSlots[0].Slot, name);
        return new(ultimate3cSlot);
    }

    private static bool IsUltimate3cDongle(WgiReading report) =>
        report.VendorId == Eightbitdo3cBatteryReader.Vid && report.ProductId == Eightbitdo3cBatteryReader.Pid;

    /// <summary>Numbers display names only where two entries would read the same ("Gamepad 1",
    /// "Gamepad 2"); a pad with a name of its own keeps it as it is (#553). Order is kept.</summary>
    public static string[] NumberCollidingNames(IReadOnlyList<string> names)
    {
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (string name in names) counts[name] = counts.GetValueOrDefault(name) + 1;
        var seen = new Dictionary<string, int>(StringComparer.Ordinal);
        var output = new string[names.Count];
        for (int i = 0; i < names.Count; i++)
        {
            string name = names[i];
            output[i] = counts[name] > 1 ? name + " " + (seen[name] = seen.GetValueOrDefault(name) + 1) : name;
        }
        return output;
    }
}
