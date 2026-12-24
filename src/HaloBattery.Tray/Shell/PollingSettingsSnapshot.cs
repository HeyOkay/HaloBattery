using System.Text.Json.Nodes;
using HaloBattery.Core.Scheduling;
namespace HaloBattery.Tray.Shell;

// Only the application actor reads mutable config. Publish all thresholds together.
internal sealed class PollingSettingsSnapshot
{
    private GamePollingPolicy? policy = new();
    internal GamePollingPolicy? Policy => Volatile.Read(ref policy);
    internal bool QuietFullscreen => Policy is not null;
    internal void Configure(JsonObject settings)
    {
        var preferences = new TrayPreferences(settings);
        GamePollingPolicy? next = null;
        if (preferences.Flag("quiet_fullscreen", true))
        {
            bool notify = preferences.Flag("notify", true);
            int low = notify ? Math.Clamp(preferences.Integer("low", 20), 0, 100) : 0;
            int critical = notify && preferences.Flag("notify_critical", true)
                ? Math.Clamp(preferences.Integer("critical_alert_at", 5), 1, 100) : 0;
            Dictionary<string, int> overrides = new(StringComparer.Ordinal);
            if (notify && settings["lows"] is JsonObject custom)
                foreach (var (key, node) in custom)
                    if (node is JsonValue entry && entry.TryGetValue<int>(out int level) && level is >= 0 and <= 100)
                        overrides[key] = level;
            var hidden = (settings["hidden"] as JsonObject)?.Select(pair => pair.Key).ToHashSet(StringComparer.Ordinal);
            next = new(low, critical, overrides, hidden);
        }
        Volatile.Write(ref policy, next);
    }
}
