using System.Text;
using System.Text.Json.Nodes;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Config;
using HaloBattery.Core.Presentation;

namespace HaloBattery.Tray.Shell;

public sealed record DevicePreferenceEdit(JsonObject Settings, bool Changed, bool ResetLow, bool ClearCustom);

/// <summary>Source: halo/settings_model.py155-210. Pure cloned edit; the runtime actor owns persistence.</summary>
public static class DevicePreferenceEditor
{
    public static bool IsPictogram(string value) => SettingsParityCatalog.IsPictogram(value) || value is "dualshock" or "dualsense";
    public static DevicePreferenceEdit Apply(JsonObject source, IReadOnlyList<DeviceStatus> devices,
        string key, string field, JsonNode? value)
    {
        ArgumentNullException.ThrowIfNull(source);
        var next = (JsonObject)source.DeepClone();
        var device = devices.FirstOrDefault(item => item.Key == key);
        // A disappearing device is explicitly a no-op in the Python editor.
        if (device is null) return new(next, false, false, false);
        if (string.IsNullOrEmpty(key) || key.EnumerateRunes().Count() > 512) throw new ArgumentException("Invalid device key.");
        string Text() => value is JsonValue text && text.TryGetValue<string>(out string? result) && result is not null
            ? result : throw new ArgumentException("A string is required.");
        bool Boolean() => value is JsonValue boolean && boolean.TryGetValue<bool>(out bool result)
            ? result : throw new ArgumentException("A boolean is required.");
        JsonObject Map(string name)
        {
            if (next[name] is not JsonObject map) next[name] = map = new JsonObject();
            return map;
        }
        string mapName;
        bool remove = false;
        switch (field)
        {
            case "hidden":
                if (Boolean()) Map("hidden")[key] = SavedName(next, device); else Map("hidden").Remove(key);
                return new(next, true, false, false);
            case "name":
                string name = Text().Trim();
                if (name.Length == 0) throw new ArgumentException("Name cannot be empty.");
                name = string.Concat(name.EnumerateRunes().Take(60).Select(rune => rune.ToString()));
                value = JsonValue.Create(name); remove = name == device.Name; mapName = "names"; break;
            case "reset_name": mapName = "names"; remove = true; break;
            case "pictogram":
                string pictogram = Text();
                if (!IsPictogram(pictogram)) throw new ArgumentException("Invalid pictogram.");
                mapName = "icons"; remove = pictogram.Length == 0; break;
            case "brand":
                string brand = Text();
                if (!SettingsParityCatalog.IsBrand(brand)) throw new ArgumentException("Invalid controller brand.");
                mapName = "controller_brands"; remove = brand == "default"; break;
            case "brand_color": mapName = "controller_colors"; remove = !Boolean(); break;
            case "low_only": mapName = LowBatteryVisibility.MapKey; remove = !Boolean(); break;
            case "mute_connected": mapName = "mute_connected"; remove = !Boolean(); break;
            case "low_override":
                if (value is not null && (value is not JsonValue number || !number.TryGetValue<int>(out int threshold) || threshold is < 0 or > 100))
                    throw new ArgumentException("Invalid battery threshold.");
                mapName = "lows"; remove = value is null; break;
            default: throw new ArgumentException("Invalid device field.");
        }
        var target = Map(mapName);
        if (remove) target.Remove(key); else target[key] = value?.DeepClone();
        if (field == "pictogram") Map("custom_icons").Remove(key);
        if (field is "name" or "reset_name" && next["hidden"] is JsonObject hidden && hidden.ContainsKey(key))
            hidden[key] = SavedName(next, device);
        return new(next, true, field == "low_override", field == "pictogram");
    }
    private static string SavedName(JsonObject config, DeviceStatus device) =>
        (config["names"] as JsonObject)?[device.Key] is JsonValue value && value.TryGetValue<string>(out string? name) && !string.IsNullOrEmpty(name) ? name : device.Name;

    public static JsonObject CustomIcon(JsonObject source, IReadOnlyList<DeviceStatus> devices, string key, string? assetId)
    {
        if (string.IsNullOrWhiteSpace(key) || key.EnumerateRunes().Count() > 512 ||
            assetId is not null && (assetId.Length != 64 || assetId.Any(c => c is not (>= '0' and <= '9') and not (>= 'a' and <= 'f'))))
            throw new ArgumentException("Invalid custom icon selection.");
        // Invoked on the actor after asynchronous catalog acquisition. A known
        // hidden/offline device is valid; a device no longer in the model is not.
        if (!devices.Any(device => device.Key == key)) throw new InvalidDataException("Device no longer available.");
        var next = (JsonObject)source.DeepClone();
        if (next["custom_icons"] is not JsonObject map) next["custom_icons"] = map = new JsonObject();
        if (assetId is null) map.Remove(key); else map[key] = assetId;
        if (!ConfigStore.IsValidSetting("custom_icons", map)) throw new ArgumentException("Invalid custom icon map.");
        return next;
    }

    public static JsonObject IconContent(JsonObject source, string mode)
    {
        if (mode is not ("pictogram" or "percent" or "ring")) throw new ArgumentException("Invalid icon content mode.");
        var next = (JsonObject)source.DeepClone();
        next["percent_in_icon"] = mode == "percent";
        if (mode != "percent") next["badges"] = mode == "pictogram";
        return next;
    }
}
