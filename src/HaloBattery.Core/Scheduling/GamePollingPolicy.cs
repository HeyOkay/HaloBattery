using HaloBattery.Core.Abstractions;

namespace HaloBattery.Core.Scheduling;

/// <summary>Immutable thresholds copied on the settings owner, never read from the live profile on a worker.</summary>
public sealed class GamePollingPolicy(int low = 20, int critical = 5,
    IReadOnlyDictionary<string, int>? overrides = null, IReadOnlySet<string>? hidden = null)
{
    private readonly Dictionary<string, int> lows = overrides is null ? [] : new(overrides, StringComparer.Ordinal);
    private readonly HashSet<string> excluded = hidden is null ? [] : new(hidden, StringComparer.Ordinal);

    public double IntervalSeconds(DeviceStatus status, double normalSeconds)
    {
        double quiet = Math.Max(300, normalSeconds);
        if (!status.Online || status.Asleep || status.PollingPaused || status.PollingStale ||
            status.Charging || !status.ChargingKnown || status.Full || status.Level is not (>= 0 and < 100) ||
            excluded.Contains(status.Key)) return quiet;

        int threshold = lows.GetValueOrDefault(status.Key, low);
        if (critical > 0 && status.Level <= critical + 5) return Math.Min(normalSeconds, 30);
        return threshold > 0 && status.Level <= threshold + 5 ? Math.Min(normalSeconds, 60) : quiet;
    }
}
