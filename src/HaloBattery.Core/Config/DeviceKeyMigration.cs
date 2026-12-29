using System.Text.Json.Nodes;

namespace HaloBattery.Core.Config;

/// <summary>One-time metadata migration from halo_battery.pyw:migrate_device_keys.
/// A provider-proven alias never overwrites an existing choice at the current key.</summary>
public static class DeviceKeyMigration
{
    public static bool Apply(JsonObject config, IReadOnlyDictionary<string, string> aliases)
    {
        bool changed = false;
        foreach (string field in new[] { "names", "hidden", "icons", "lows", "low_only", "controller_brands", "controller_colors", "custom_icons", "mute_connected" })
        {
            if (config[field] is not JsonObject values) continue;
            foreach (var (oldKey, currentKey) in aliases.Take(256))
            {
                if (oldKey == currentKey || !values.ContainsKey(oldKey)) continue;
                var previous = values[oldKey];
                values.Remove(oldKey);
                if (!values.ContainsKey(currentKey)) values[currentKey] = previous;
                changed = true;
            }
        }
        if (config["widget_order"] is JsonArray { Count: > 0 } order && WidgetOrder.Valid(order))
        {
            var keys = WidgetOrder.Read(config).ToList();
            foreach (var (oldKey, currentKey) in aliases.Take(256))
            {
                int index = keys.IndexOf(oldKey);
                if (index < 0 || currentKey == oldKey) continue;
                if (keys.Contains(currentKey)) keys.RemoveAt(index);
                else keys[index] = currentKey;
            }
            var migrated = new JsonArray(keys.Select(key => (JsonNode?)JsonValue.Create(key)).ToArray());
            if (!JsonNode.DeepEquals(order, migrated) && WidgetOrder.Valid(migrated))
            {
                config["widget_order"] = migrated;
                changed = true;
            }
        }
        return changed;
    }
}
