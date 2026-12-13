using System.Text.Json.Nodes;

namespace HaloBattery.Core.Config;

// Saved slots start at the tray chevron. Preserve the slots of hidden and
// disconnected devices when dragging only the currently visible subset.
public static class WidgetOrder
{
    private const int Limit = 1024;

    public static bool Valid(JsonNode? value)
    {
        if (value is not JsonArray keys || keys.Count > Limit) return false;
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var item in keys)
            if (item is not JsonValue key || !key.TryGetValue<string>(out var text) ||
                string.IsNullOrWhiteSpace(text) || text.Length > 512 || !seen.Add(text)) return false;
        return true;
    }

    public static string[] Read(JsonObject config) => config["widget_order"] is JsonArray order
        ? order.Select(key => key!.GetValue<string>()).ToArray() : [];

    public static JsonArray Merge(IReadOnlyList<string> saved, IReadOnlyList<string> visible)
    {
        var live = visible.ToHashSet(StringComparer.Ordinal);
        if (visible.Count != live.Count || visible.Count > Limit)
            throw new ArgumentException("Invalid widget order.", nameof(visible));
        int next = 0, vacant = Limit - live.Count;
        var result = new JsonArray();
        foreach (string key in saved)
        {
            if (live.Contains(key)) result.Add((JsonNode?)JsonValue.Create(visible[next++]));
            else if (vacant > 0) { result.Add((JsonNode?)JsonValue.Create(key)); vacant--; }
        }
        while (next < visible.Count) result.Add((JsonNode?)JsonValue.Create(visible[next++]));
        if (!Valid(result)) throw new ArgumentException("Invalid device key.", nameof(visible));
        return result;
    }
}
