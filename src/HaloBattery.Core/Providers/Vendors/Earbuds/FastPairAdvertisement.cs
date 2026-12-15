namespace HaloBattery.Core.Providers.Vendors.Earbuds;

/// <summary>One battery value of a Fast Pair battery notification: 0..100, or null when the
/// earbuds report it as not known.</summary>
public readonly record struct FastPairBatteryValue(int? Level, bool Charging);

/// <summary>The battery values of one Fast Pair advertisement, in left, right, case order
/// (one value: a single-battery headphone). <see cref="Shown"/> is false for the "hide UI"
/// field type, which still carries the values.</summary>
public sealed record FastPairBattery(IReadOnlyList<FastPairBatteryValue> Values, bool Shown);

/// <summary>
/// Google Fast Pair earbuds (Pixel Buds and many Android earbuds) advertise the Fast Pair
/// service, 16-bit UUID 0xFE2C. Outside pairing mode its service data is "Fast Pair Account
/// Data", to which earbuds can add a battery notification - typically while the case is open.
/// Windows hands over the service data; the two UUID bytes are removed before it gets here.
/// <code>
///   [0]      version and flags, 0x00 (another version is ignored)
///   then     fields, each one byte 0bLLLLTTTT (L = length of what follows, T = type):
///     T 0 / 2  account key filter (show / hide UI)
///     T 1      salt
///     T 3 / 4  battery values (show / hide UI): left earbud, right earbud, case,
///              each 0bSVVVVVVV - S = charging, V = 0..100 %, 0x7F = not known
///     T 7, 8   model id and capability map (pairing mode; no battery there)
/// </code>
/// A bare three-byte service data is the pairing-mode model id and carries no battery.
/// Source: Google's Fast Pair specification (developers.google.com/nearby/fast-pair/specifications,
/// "Advertising: When not discoverable" and "Battery Notification", CC BY 4.0).
/// </summary>
public static class FastPairAdvertisement
{
    public const ushort ServiceUuid = 0xFE2C;
    public const int BatteryShow = 0x3, BatteryHide = 0x4;

    private static FastPairBatteryValue Value(byte b)
    {
        int level = b & 0x7F;
        return level > 100 ? new(null, false) : new(level, (b & 0x80) != 0);   // 0x7F: not known
    }

    /// <summary>The batteries in one Fast Pair service data (UUID removed), or null when it has none.</summary>
    public static FastPairBattery? Parse(ReadOnlySpan<byte> data)
    {
        if (data.Length <= 3 || data[0] >> 4 != 0) return null;    // pairing-mode model id, or another version
        int i = 1;
        ReadOnlySpan<byte> battery = default;
        bool shown = false;
        while (i < data.Length)
        {
            int length = data[i] >> 4, kind = data[i] & 0x0F;
            int end = i + 1 + length;
            if (end > data.Length) return null;                    // cut short: trust nothing in it
            if (kind is BatteryShow or BatteryHide)
            {
                battery = data[(i + 1)..end];
                shown = kind == BatteryShow;
            }
            i = end;
        }
        if (battery.IsEmpty) return null;
        var values = new FastPairBatteryValue[Math.Min(battery.Length, 3)];
        for (int index = 0; index < values.Length; index++) values[index] = Value(battery[index]);
        return new(values, shown);
    }
}
