using System.Text.Json.Nodes;
using HaloBattery.Core.Abstractions;

namespace HaloBattery.Core.Presentation;

/// <summary>
/// Per-device "Show only when battery is low" (#898). The device stays monitored: history,
/// alerts, the status file and Settings are unchanged, only its icon is withheld above the
/// low battery level. A hidden device stays hidden; hiding is decided before this rule.
/// </summary>
public static class LowBatteryVisibility
{
    /// <summary>Legacy-style per-device map; a device is opted in only by a boolean true.</summary>
    public const string MapKey = "low_only";
    /// <summary>Used when the low battery alert is off for the device: the ring is red from here down.</summary>
    public const int LevelWithoutAlert = 10;
    /// <summary>
    /// Once shown, the icon stays until the level is more than this above the low level: the margin at which the low
    /// battery alert re-arms (BatteryNotificationManager), so a reading that hovers on the threshold doesn't blink.
    /// </summary>
    public const int HideMargin = 5;

    public static bool Enabled(JsonObject config, string key) =>
        (config[MapKey] as JsonObject)?[key] is JsonValue value && value.TryGetValue<bool>(out bool enabled) && enabled;

    /// <summary>
    /// A known level at or below the device's low battery level; for an icon that is already shown (#903 review), at
    /// or below that level plus <see cref="HideMargin"/>. An unknown level is not low.
    /// </summary>
    public static bool IsLow(int? level, int low, bool wasShown = false) =>
        level is >= 0 and <= 100 && level <= (low is > 0 and <= 100 ? low : LevelWithoutAlert) + (wasShown ? HideMargin : 0);

    /// <summary>
    /// Whether the device has an icon now. A disconnected device that is kept keeps its last
    /// level, so one that ran out stays visible until it is charged above the level.
    /// </summary>
    public static bool Shown(JsonObject config, DeviceStatus status, int low, bool wasShown = false) =>
        !Enabled(config, status.Key) || IsLow(status.Level, low, wasShown);
}

/// <summary>
/// Which low-only devices have their icon now, for the hysteresis of <see cref="LowBatteryVisibility.IsLow"/>. The tray
/// keeps one for the tray icons and the widget; a device leaves it when it leaves the tray's rows (forgotten, removed,
/// hidden, its type turned off) or when its option is turned off, so it starts again from the plain threshold.
/// </summary>
public sealed class LowBatteryIcons
{
    private readonly HashSet<string> showing = new(StringComparer.Ordinal);

    /// <summary>Whether the device has an icon now, remembering the answer for the next reading.</summary>
    public bool Shown(JsonObject config, DeviceStatus status, int low)
    {
        if (!LowBatteryVisibility.Enabled(config, status.Key)) return true;
        bool shown = LowBatteryVisibility.IsLow(status.Level, low, showing.Contains(status.Key));
        if (shown) showing.Add(status.Key);
        else showing.Remove(status.Key);
        return shown;
    }

    /// <summary>Forgets every device that is not among <paramref name="keys"/> or no longer has the option on.</summary>
    public void Retain(JsonObject config, IEnumerable<string> keys)
    {
        var present = keys.ToHashSet(StringComparer.Ordinal);
        showing.RemoveWhere(key => !present.Contains(key) || !LowBatteryVisibility.Enabled(config, key));
    }
}
