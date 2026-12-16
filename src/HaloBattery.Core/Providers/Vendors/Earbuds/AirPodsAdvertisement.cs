namespace HaloBattery.Core.Providers.Vendors.Earbuds;

/// <summary>One decoded proximity-pairing message. Levels are 0..100 in 10 % steps, or null
/// when the earbuds report them as not known. <see cref="Model"/> is null for a model id that is
/// not a known earbud model (AirPods Max, Beats, anything new): those are never guessed.</summary>
public sealed record AirPodsProximity(
    ushort ModelId, string? Model,
    int? Left, int? Right, int? Case,
    bool LeftCharging, bool RightCharging, bool CaseCharging,
    bool LeftInEar, bool RightInEar, bool InCase);

/// <summary>
/// AirPods battery from Apple's "proximity pairing" Bluetooth LE advertisement (issue #40) -
/// the packet an iPhone reads to show its battery card while the case is open or an earbud is
/// out of it. Windows strips the two company-id bytes (0x004C) from the manufacturer data; what
/// is left is a chain of [type][length][value] Continuity messages. The one read here is type
/// 0x07, length 0x19 (25):
/// <code>
///   [0]     0x07   message type: proximity pairing
///   [1]     0x19   length of what follows
///   [2]     0x01   prefix (paired mode; anything else is ignored)
///   [3..4]  model id, little endian (see Models)
///   [5]     status: bit 5 = the broadcasting ("primary") earbud is the left one,
///                   bit 1 / bit 3 = primary / other earbud in an ear, bit 2 = both in the case,
///                   bit 6 = the broadcasting earbud is in the case
///   [6]     earbuds: low nibble = primary earbud, high nibble = the other one
///   [7]     low nibble = case; bit 4 / bit 5 = primary / other earbud charging, bit 6 = case
///   [8..]   lid, colour, encrypted part - not read
/// </code>
/// A level nibble of 0..10 is 0..100 %; 0xF means "not known" (the case while both earbuds are
/// in ears) and 0xB..0xE are treated the same way.
/// Sources, consulted for the layout only (no code taken): furiousMAC/continuity
/// messages/proximity_pairing.md, after Celosia and Cunche, "Discontinued Privacy: Personal Data
/// Leaks in Apple Bluetooth-Low-Energy Continuity Protocols" (PoPETs 2020); bhemsen/PodBridge
/// docs/research/continuity-parser.md, which compares AirPodsDesktop, CAPod and librepods field
/// by field and is where the status-bit-5 left/right swap and the 0xF rule come from.
/// </summary>
public static class AirPodsAdvertisement
{
    public const ushort AppleCompanyId = 0x004C;
    public const byte ProximityPairing = 0x07, ProximityLength = 0x19, PairedPrefix = 0x01;

    /// <summary>Earbud models only: single-battery headphones (AirPods Max, Beats) use the
    /// nibbles differently, and an unknown id is not guessed. Little-endian ids, as
    /// AirPodsDesktop and PodBridge's table list them.</summary>
    public static IReadOnlyDictionary<ushort, string> Models { get; } = new Dictionary<ushort, string>
    {
        [0x2002] = "AirPods",
        [0x200F] = "AirPods 2",
        [0x2013] = "AirPods 3",
        [0x2019] = "AirPods 4",
        [0x201B] = "AirPods 4 (ANC)",
        [0x200E] = "AirPods Pro",
        [0x2014] = "AirPods Pro 2",
        [0x2024] = "AirPods Pro 2 (USB-C)",
        [0x2027] = "AirPods Pro 3",
    };

    private static int? Level(int nibble) => nibble <= 10 ? nibble * 10 : null;

    /// <summary>The 27-byte proximity-pairing message inside Apple's manufacturer data, or an
    /// empty span. The pairing message need not be the first message of the chain.</summary>
    public static ReadOnlySpan<byte> FindProximity(ReadOnlySpan<byte> data)
    {
        int i = 0;
        while (i + 2 <= data.Length)
        {
            byte kind = data[i], length = data[i + 1];
            int end = i + 2 + length;
            if (end > data.Length) return default;           // cut short: trust nothing in it
            if (kind == ProximityPairing)
                return length == ProximityLength ? data[i..end] : default;
            i = end;
        }
        return default;
    }

    /// <summary>Decode one advertisement's Apple manufacturer data; null unless it carries a
    /// paired-mode proximity message.</summary>
    public static AirPodsProximity? Parse(ReadOnlySpan<byte> data)
    {
        var message = FindProximity(data);
        if (message.IsEmpty || message[2] != PairedPrefix) return null;
        ushort modelId = (ushort)(message[3] | message[4] << 8);
        byte status = message[5], pods = message[6], flags = message[7];
        bool primaryLeft = (status & 0x20) != 0;
        int primary = pods & 0x0F, other = pods >> 4;
        bool primaryCharging = (flags & 0x10) != 0, otherCharging = (flags & 0x20) != 0;
        // The broadcasting earbud's nibble and charge bit come first; which side it is
        // depends on status bit 5.
        var (left, right) = primaryLeft ? (primary, other) : (other, primary);
        var (leftCharging, rightCharging) = primaryLeft ? (primaryCharging, otherCharging) : (otherCharging, primaryCharging);
        bool swappedEars = primaryLeft != ((status & 0x40) != 0);
        bool primaryInEar = (status & 0x02) != 0, otherInEar = (status & 0x08) != 0;
        var (leftInEar, rightInEar) = swappedEars ? (otherInEar, primaryInEar) : (primaryInEar, otherInEar);
        return new(modelId, Models.GetValueOrDefault(modelId), Level(left), Level(right), Level(flags & 0x0F),
            leftCharging, rightCharging, (flags & 0x40) != 0, leftInEar, rightInEar,
            (status & 0x04) != 0 || (status & 0x40) != 0);
    }
}
