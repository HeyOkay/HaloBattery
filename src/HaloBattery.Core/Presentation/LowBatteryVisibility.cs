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

    public static bool Enabled(JsonObject config, string key) =>
        (config[MapKey] as JsonObject)?[key] is JsonValue value && value.TryGetValue<bool>(out bool enabled) && enabled;

    /// <summary>A known level at or below the device's low battery level. An unknown level is not low.</summary>
    public static bool IsLow(int? level, int low) =>
        level is >= 0 and <= 100 && level <= (low is > 0 and <= 100 ? low : LevelWithoutAlert);

    /// <summary>
    /// Whether the device has an icon now. A disconnected device that is kept keeps its last
    /// level, so one that ran out stays visible until it is charged above the level.
    /// </summary>
    public static bool Shown(JsonObject config, DeviceStatus status, int low) =>
        !Enabled(config, status.Key) || IsLow(status.Level, low);
}
