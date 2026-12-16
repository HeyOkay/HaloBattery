namespace HaloBattery.Core.Providers.Vendors;

public sealed partial class SteelSeriesProvider
{
    private static readonly (int? Level, bool Charging, bool Online) NoReading = (null, false, false);
    public static bool ValidLevel(int? level, int maximum = 100) => level is int value && value >= 0 && value <= maximum;
    private static int?[] Values(ReadOnlySpan<byte> reply)
    { var values = new int?[reply.Length]; for (int i = 0; i < reply.Length; i++) values[i] = reply[i]; return values; }
    public static (int? Level, bool Charging, bool Online) ParseNova7(ReadOnlySpan<byte> r) => ParseNova7Values(Values(r));
    public static (int? Level, bool Charging, bool Online) ParseNova7Discrete(ReadOnlySpan<byte> r) => ParseNova7DiscreteValues(Values(r));
    public static (int? Level, bool Charging, bool Online) ParseNova5(ReadOnlySpan<byte> r) => ParseNova5Values(Values(r));
    public static (int? Level, bool Charging, bool Online) ParseArctis7Plus(ReadOnlySpan<byte> r) => ParseArctis7PlusValues(Values(r));
    public static (int? Level, bool Charging, bool Online) ParseGameBuds(ReadOnlySpan<byte> r) => ParseGameBudsValues(Values(r));
    public static (int? Level, bool Charging, bool Online) ParseRival3(ReadOnlySpan<byte> r) => ParseRival3Values(Values(r));
    public static (int? Level, bool Charging, bool Online) ParseAerox3(ReadOnlySpan<byte> r) => ParseAerox3Values(Values(r));
    public static (int? Level, bool Charging, bool Online) ParseAerox3Wired(ReadOnlySpan<byte> r) => ParseAeroxValues(Values(r), 0x92);
    public static (int? Level, bool Charging, bool Online) ParseAeroxGen2(ReadOnlySpan<byte> r, int echo) => ParseAeroxGen2Values(Values(r), echo);
    // Nullable integer fields expose the exact source's strict integer validation
    // to pure malformed-input tests; native HID bytes take these same branches.
    public static (int? Level, bool Charging, bool Online) ParseNova7Values(ReadOnlySpan<int?> r)
    {
        if (r.Length < 4 || r[0] != 0xb0 || r[1] != 3 || r[3] == 0 || !ValidLevel(r[2])) return NoReading;
        return (r[2], r[3] is 1 or 2, true);
    }
    public static (int? Level, bool Charging, bool Online) ParseNova7DiscreteValues(ReadOnlySpan<int?> r)
    { var result = ParseNova7Values(r); return !ValidLevel(result.Level, 4) ? NoReading : (result.Level * 25, result.Charging, result.Online); }
    public static (int? Level, bool Charging, bool Online) ParseNova5Values(ReadOnlySpan<int?> r)
    { return r.Length < 5 || r[0] != 0xb0 || r[1] == 2 || !ValidLevel(r[3]) ? NoReading : (r[3], r[4] == 1, true); }
    public static (int? Level, bool Charging, bool Online) ParseArctis7PlusValues(ReadOnlySpan<int?> r)
    { return r.Length < 4 || r[0] != 0xb0 || r[1] == 1 || !ValidLevel(r[2], 4) ? NoReading : (r[2] * 25, r[3] == 1, true); }
    public static (int? Level, bool Charging, bool Online) ParseGameBudsValues(ReadOnlySpan<int?> r)
    {
        if (r.Length < 7 || r[0] != 0xb0) return NoReading;
        int? level = null;
        for (int i = 0; i < 2; i++)
        {
            if (r[3 + i] != 3) continue;
            if (!ValidLevel(r[5 + i])) return NoReading;
            int value = r[5 + i]!.Value; level = level is int old ? Math.Min(old, value) : value;
        }
        return level is null ? NoReading : (level, false, true);
    }
    public static (int? Level, bool Charging, bool Online) ParseRival3Values(ReadOnlySpan<int?> r)
    {
        if (r.Length == 0) return NoReading;
        int m = r[0] == 0 && r.Length > 1 ? 1 : 0;
        if (r.Length >= m + 4 && r[m] == 0xaa)
            return !ValidLevel(r[m + 1]) ? NoReading : (r[m + 1], r[m + 3] != 0, true);
        if (r.Length >= m + 3 && ValidLevel(r[m]) && r[m + 2] is 0 or 1) return (r[m], r[m + 2] == 1, true);
        return NoReading;
    }
    public static (int? Level, bool Charging, bool Online) ParseAerox3Values(ReadOnlySpan<int?> r) => ParseAeroxValues(r, 0xd2);
    /// <summary>The Aerox reply after <paramref name="echo"/>: D2 through the receiver, 92 on the cable
    /// (the same level byte either way, rivalcfg).</summary>
    public static (int? Level, bool Charging, bool Online) ParseAeroxValues(ReadOnlySpan<int?> r, int echo)
    {
        if (r.Length == 0) return NoReading;
        int m = r[0] == 0 && r.Length > 1 ? 1 : 0;
        if (r.Length < m + 2 || r[m] != echo || !ValidLevel(r[m + 1], 255)) return NoReading;
        int b = r[m + 1]!.Value, v = b & ~0x80;
        return v is <= 0 or > 100 ? NoReading : (v > 21 ? v : (v - 1) * 5, (b & 0x80) != 0, true);
    }
    /// <summary>Aerox 3 Wireless Gen 2 (qu1ncky/BatteryTray src/providers/steelseries.rs @0d0cb99, from an owner's
    /// log over a full discharge and charge in rivalcfg issue 276): [echo, status, level %]. Status 0 is on
    /// battery, 1 charging, 2 charged on the cable (both shown as charging). A level of FF (unknown for about a
    /// minute after the cable goes in or out) and an asleep or switched-off mouse's 40 FF 00 00 give no reading.</summary>
    public static (int? Level, bool Charging, bool Online) ParseAeroxGen2Values(ReadOnlySpan<int?> r, int echo)
    {
        if (r.Length == 0) return NoReading;
        int m = r[0] == 0 && r.Length > 1 ? 1 : 0;
        if (r.Length < m + 3 || r[m] != echo || r[m + 1] is not (0 or 1 or 2) || !ValidLevel(r[m + 2])) return NoReading;
        return (r[m + 2], r[m + 1] is 1 or 2, true);
    }
    public static (int? Level, bool Charging, bool Online) Parse(SteelSeriesParser parser, ReadOnlySpan<byte> reply) => parser switch
    {
        SteelSeriesParser.Nova7 => ParseNova7(reply), SteelSeriesParser.Nova7Discrete => ParseNova7Discrete(reply),
        SteelSeriesParser.Nova5 => ParseNova5(reply), SteelSeriesParser.Arctis7Plus => ParseArctis7Plus(reply),
        SteelSeriesParser.GameBuds => ParseGameBuds(reply), SteelSeriesParser.Rival3 => ParseRival3(reply),
        SteelSeriesParser.Aerox3 => ParseAerox3(reply), SteelSeriesParser.Aerox3Wired => ParseAerox3Wired(reply),
        SteelSeriesParser.AeroxGen2 => ParseAeroxGen2(reply, 0xd2), SteelSeriesParser.AeroxGen2Wired => ParseAeroxGen2(reply, 0x92),
        _ => throw new ArgumentOutOfRangeException(nameof(parser))
    };
    public static Func<byte[], bool> Echo(int a, int b) => r => r.Length >= 4 && r[0] == a && r[1] == b;
    public static (int? Level, bool Charging, bool Online) ExchangeArctis1(SteelSeriesAsk ask)
    { var r = ask([6, 0x12], Echo(6, 0x12)); return r is null || r[2] == 1 || !ValidLevel(r[3]) ? NoReading : (r[3], false, true); }
    public static (int? Level, bool Charging, bool Online) ExchangeArctis7_2018(SteelSeriesAsk ask)
    {
        var r = ask([6, 0x14], Echo(6, 0x14)); if (r is null || r[2] != 3) return NoReading;
        r = ask([6, 0x18], Echo(6, 0x18)); return r is null || !ValidLevel(r[2], 255) ? NoReading : (Math.Min((int)r[2], 100), false, true);
    }
    public static (int? Level, bool Charging, bool Online) ExchangeArctis7(SteelSeriesAsk ask)
    { var r = ask([6, 0x18], Echo(6, 0x18)); return r is null || r[2] == 0 || !ValidLevel(r[2]) ? NoReading : (r[2], false, true); }
    public static (int? Level, bool Charging, bool Online) ExchangeArctis9(SteelSeriesAsk ask)
    {
        var r = ask([0, 0x20], r => r.Length >= 5 && r[0] is 0xaa or 0x55);
        if (r is null || r[0] != 0xaa || r[1] != 1 || !ValidLevel(r[3], 255)) return NoReading;
        int raw = Math.Clamp((int)r[3], 0x64, 0x9a); return ((raw - 0x64) * 100 / 54, r[4] == 1, true);
    }
    public static (int? Level, bool Charging, bool Online) ExchangeProWireless(SteelSeriesAsk ask)
    {
        var request = new byte[31]; request[0] = 0x41; request[1] = 0xaa;
        var r = ask(request, r => r.Length >= 1 && r[0] is 2 or 4); if (r is null || r[0] == 2) return NoReading;
        request = new byte[31]; request[0] = 0x40; request[1] = 0xaa;
        r = ask(request, r => r.Length >= 1 && ValidLevel(r[0], 4)); return r is null ? NoReading : (r[0] * 25, false, true);
    }
    public static (int? Level, bool Charging, bool Online) ExchangeNovaPro(SteelSeriesAsk ask)
    {
        var r = ask(NovaProRequest(), r => r.Length >= 16 && r[15] is 1 or 2 or 8);
        return r is null || r[15] == 1 || !ValidLevel(r[6], 8) ? NoReading : (r[6] * 100 / 8, r[15] == 2, true);
    }
    // Omni status block (BatteryHub steelseries_elite.cpp @ 1f964ae1): [6] headset level (99 reads as full),
    // [14] 08 = headset linked, [15] 01 = headset off, 02 = charging. Unlinked or off yields no reading.
    public static (int? Level, bool Charging, bool Online) ParseNovaProOmni(ReadOnlySpan<byte> r)
    {
        if (r.Length < 17 || r[0] != 1 || r[1] != 0xb0 || r[14] != 8 || r[15] == 1 || r[6] > 100) return NoReading;
        return (r[6] >= 99 ? 100 : r[6], r[15] == 2, true);
    }
    public static (int? Level, bool Charging, bool Online) ExchangeNovaProOmni(SteelSeriesAsk ask)
    {
        var r = ask(NovaProOmniRequest(), r => r.Length >= 17 && r[0] == 1 && r[1] == 0xb0);
        return r is null ? NoReading : ParseNovaProOmni(r);
    }
    public static (int? Level, bool Charging, bool Online) Exchange(SteelSeriesClassicExchange exchange, SteelSeriesAsk ask) => exchange switch
    {
        SteelSeriesClassicExchange.Arctis1 => ExchangeArctis1(ask), SteelSeriesClassicExchange.Arctis7_2018 => ExchangeArctis7_2018(ask),
        SteelSeriesClassicExchange.Arctis7 => ExchangeArctis7(ask), SteelSeriesClassicExchange.Arctis9 => ExchangeArctis9(ask),
        SteelSeriesClassicExchange.ProWireless => ExchangeProWireless(ask), SteelSeriesClassicExchange.NovaPro => ExchangeNovaPro(ask),
        SteelSeriesClassicExchange.NovaProOmni => ExchangeNovaProOmni(ask),
        _ => throw new ArgumentOutOfRangeException(nameof(exchange))
    };
    /// <summary>The full-charge answer of the <see cref="FullChargeMarkerModels"/>: a D2 echo whose level bits
    /// are 0x7F reads as 100 %, with bit 7 as the charging flag. Any other reply gives no reading.</summary>
    public static (int? Level, bool Charging, bool Online) ParseAeroxFullCharge(ReadOnlySpan<byte> r)
    {
        int m = r.Length > 1 && r[0] == 0 ? 1 : 0;
        return r.Length >= m + 2 && r[m] == 0xd2 && (r[m + 1] & 0x7f) == 0x7f ? (100, (r[m + 1] & 0x80) != 0, true) : NoReading;
    }
}
