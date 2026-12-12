using System.Globalization;

namespace HaloBattery.Core.Providers.Vendors.Pulsar;

// Source: providers/pulsar.py (761a1f2a) ME5_VOLTAGES, me5_voltage_level,
// me5_display_level, Me5Charge, pulsar_voltage_level, PulsarBattery and
// pulsar_charge_start. ME5 rules are from the installed Dark Project ME5 Pro
// HIDUsb.dll 1.0.0.32 (#607/#651, RVAs 0x5e78, 0x61c0, 0x624a-0x6254 and
// 0x6425-0x648e); the Pulsar rules are from Pulsar's web driver app.js
// (bbb.pulsar.gg/cMouse: P(), R(), M(), the $() and T() timers; #660/#694).
// These are pure display rules: nothing here is written to a device.
public static class PulsarLevels
{
    /// <summary>providers/pulsar.py ME5_VOLTAGES: the 21-step 5 % table (mV).</summary>
    public static IReadOnlyList<int> Me5Voltages { get; } =
        [3050, 3420, 3480, 3540, 3600, 3660, 3720, 3760, 3800, 3840, 3880, 3920, 3940, 3960, 3980, 4000, 4020, 4040, 4060, 4080, 4110];

    /// <summary>app.js R(): an older reading on battery is not a starting point.</summary>
    public const double PulsarAnchorSeconds = 1800;

    // Python bisect.bisect_right over the sorted table.
    private static int BisectRight(int mv)
    {
        int index = 0;
        while (index < Me5Voltages.Count && Me5Voltages[index] <= mv) index++;
        return index;
    }

    /// <summary>A millivolt reading the ME5/Pulsar rules accept (2500..4500 mV).</summary>
    public static bool ValidMv(int? mv) => mv is >= 2500 and <= 4500;

    /// <summary>providers/pulsar.py me5_voltage_level (HIDUsb.dll interpolation).</summary>
    public static int Me5VoltageLevel(int mv)
    {
        int band = BisectRight(mv) - 1;
        if (band == Me5Voltages.Count - 1) return 100;
        if (band < 0) return 1;
        int lower = Me5Voltages[band], upper = Me5Voltages[band + 1];
        // Python floor division; mv >= lower here, so both operands are non-negative.
        int level = band * 5 + (mv - lower) / ((upper - lower) / 5);
        // HIDUsb.dll 1.0.0.32 (0x624a-0x6254) increments interpolated results of 0 and 15.
        return level is 0 or 15 ? level + 1 : level;
    }

    /// <summary>providers/pulsar.py me5_display_level: single-report estimate when the
    /// start of the charge was not observed.</summary>
    public static int Me5DisplayLevel(int raw, bool charging, int? mv)
    {
        if (!charging) return raw;
        if (raw < 95 || !ValidMv(mv)) return Math.Min(raw, 99);
        int voltageLevel = Me5VoltageLevel(mv!.Value);
        if (raw == 100 && voltageLevel == 100) return 100;
        return Math.Min(99, Math.Max(raw, voltageLevel));
    }

    /// <summary>providers/pulsar.py pulsar_voltage_level = app.js P(voltage, charging).
    /// A voltage exactly at the top entry is treated as the top, as in the source.</summary>
    public static int PulsarVoltageLevel(int mv, bool charging = false)
    {
        if (mv >= Me5Voltages[^1]) return charging ? 99 : 100;
        int upper = BisectRight(mv);
        double level;
        if (upper == 0) level = 0.0;
        else
        {
            double step = (Me5Voltages[upper] - Me5Voltages[upper - 1]) / 5.0;
            level = (mv - Me5Voltages[upper - 1]) / step + 5 * (upper - 1);
        }
        if (level == 0 || level == 15) level += 1;
        return (int)(level + 0.5);                     // Math.round for non-negative values
    }

    /// <summary>providers/pulsar.py pulsar_charge_start = app.js R(stored, current, seconds):
    /// the level a charge starts from, or null without a usable reading on battery.</summary>
    public static int? PulsarChargeStart((double When, int Level)? anchor, int target, double now)
    {
        if (anchor is not { } stored) return null;
        double elapsed = now - stored.When;
        if (elapsed < 0 || elapsed > PulsarAnchorSeconds) return null;
        if (elapsed < 60) return stored.Level;
        double upper = Math.Min(100.0, stored.Level + 0.028 * elapsed);
        double lower = Math.Max(0.0, stored.Level - 0.014 * elapsed);
        double chosen = target > upper ? upper : target < lower ? lower : stored.Level;
        return (int)Math.Round(chosen, MidpointRounding.ToEven);   // Python round()
    }
}

/// <summary>providers/pulsar.py Me5Charge: one wired charge, advanced in 10-second ticks.</summary>
public sealed class Me5Charge
{
    public int Level { get; private set; }
    public double? NextTick { get; set; }
    /// <summary>The step from 85 %: HIDUsb.dll 300 s, Pulsar app.js 60 s.</summary>
    public double SlowSeconds { get; }

    public Me5Charge(int level, double now, double slowSeconds = 300)
    { Level = level; NextTick = now + 10; SlowSeconds = slowSeconds; }

    private Me5Charge(int level, double? nextTick, double slowSeconds) { Level = level; NextTick = nextTick; SlowSeconds = slowSeconds; }
    public Me5Charge Clone() => new(Level, NextTick, SlowSeconds);
    public string Describe() => string.Create(CultureInfo.InvariantCulture, $"charge({Level},{NextTick?.ToString("R", CultureInfo.InvariantCulture) ?? "None"},{SlowSeconds})");

    public int Update(int raw, int? mv, double now)
    {
        // HIDUsb.dll 1.0.0.32, 0x6425-0x648e. Account for elapsed ticks, so the
        // percentage advances at the same rate for slow and fast tray polling.
        // After a missed report or a gap longer than any supported poll interval,
        // resume from the last estimate without replaying unobserved ticks.
        if (NextTick is not { } next || now - next > 7200) NextTick = now + 10;
        bool validMv = PulsarLevels.ValidMv(mv);
        if (raw == 100 && validMv && mv >= PulsarLevels.Me5Voltages[^1])
        { Level = 100; NextTick = now + 10; return 100; }
        Level = Math.Min(99, Level);
        int target = validMv ? PulsarLevels.Me5VoltageLevel(mv!.Value) : raw;
        while (NextTick <= now)
        {
            bool slow = target >= 95 && Level >= 85;
            if (slow || target - Level > 10) Level = Math.Min(99, Level + 1);
            NextTick += slow ? SlowSeconds : 10;
        }
        return Level;
    }
}

/// <summary>providers/pulsar.py PulsarBattery: the number Pulsar's driver shows off the
/// charger; it only falls, one point per 10-second tick, towards the voltage level.</summary>
public sealed class PulsarBattery
{
    public int Level { get; private set; }
    public double? NextTick { get; set; }
    public bool Snapped15 { get; private set; }
    /// <summary>The last live sample it was fed.</summary>
    public double Seen { get; private set; }

    public PulsarBattery(int level, double now) { Level = level; NextTick = now + 10; Seen = now; }
    private PulsarBattery(int level, double? nextTick, bool snapped15, double seen) { Level = level; NextTick = nextTick; Snapped15 = snapped15; Seen = seen; }
    public PulsarBattery Clone() => new(Level, NextTick, Snapped15, Seen);
    public string Describe() => string.Create(CultureInfo.InvariantCulture, $"battery({Level},{NextTick?.ToString("R", CultureInfo.InvariantCulture) ?? "None"},{Snapped15},{Seen.ToString("R", CultureInfo.InvariantCulture)})");

    public int Update(int raw, int? mv, double now)
    {
        Seen = now;
        int target = PulsarLevels.ValidMv(mv) ? PulsarLevels.PulsarVoltageLevel(mv!.Value) : raw;
        if (NextTick is not { } next || now - next > 7200) NextTick = now + 10;   // resume without replaying a long gap
        while (NextTick <= now)
        {
            if (target < Level && Level > 0) Level--;
            NextTick += 10;
        }
        if (raw == 0) Level = 0;
        else if (raw <= 15 && Level >= 15 && !Snapped15) { Snapped15 = true; Level = 15; }
        return Level;
    }
}
