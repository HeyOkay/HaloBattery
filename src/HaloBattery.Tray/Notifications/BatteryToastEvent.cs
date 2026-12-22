using System.Text.Json.Nodes;

namespace HaloBattery.Tray.Notifications;

/// <summary>Shared by the native presenter and the existing, optional Windows toast channel.
/// Timestamp is UTC Unix milliseconds. EventKind describes the trigger, GlyphId the device.</summary>
public sealed record BatteryToastEvent(
    string DeviceKey, string EventKind, string DisplayName, string GlyphId,
    int? BatteryPercent, bool HasChargingState, bool IsCharging, bool IsFull,
    string? EtaText, long Timestamp, string Status)
{
    public JsonObject ToJson() => new()
    {
        ["deviceKey"] = DeviceKey, ["eventKind"] = EventKind, ["displayName"] = DisplayName,
        ["glyphId"] = GlyphId, ["batteryPercent"] = BatteryPercent, ["hasChargingState"] = HasChargingState,
        ["isCharging"] = IsCharging, ["isFull"] = IsFull, ["etaText"] = EtaText,
        ["timestamp"] = Timestamp, ["status"] = Status
    };

    // Old senders and update notifications only supply title/text.
    public static BatteryToastEvent? FromJson(JsonObject notification)
    {
        if (notification["toast"] is not JsonObject item) return null;
        string Read(string key) => item[key]?.GetValue<string>() ?? throw new InvalidDataException(key);
        return new(Read("deviceKey"), Read("eventKind"), Read("displayName"), Read("glyphId"),
            item["batteryPercent"]?.GetValue<int>(), item["hasChargingState"]!.GetValue<bool>(),
            item["isCharging"]!.GetValue<bool>(), item["isFull"]!.GetValue<bool>(),
            item["etaText"]?.GetValue<string>(), item["timestamp"]!.GetValue<long>(), Read("status"));
    }
}
