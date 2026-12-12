using System.Text.Json.Nodes;

namespace HaloBattery.Core.Config;

/// <summary>One-time metadata migration from halo_battery.pyw:migrate_device_keys.
/// A provider-proven alias never overwrites an existing choice at the current key.</summary>
public static class DeviceKeyMigration
{
    public static bool Apply(JsonObject config, IReadOnlyDictionary<string, string> aliases)
    {
        bool changed = false;
        foreach (string field in new[] { "names", "hidden", "icons", "lows", "controller_brands", "controller_colors", "custom_icons" })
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
        return changed;
    }
}
