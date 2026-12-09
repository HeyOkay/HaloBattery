using System.Text.Json;

namespace HaloBattery.Tests.Golden;

/// <summary>
/// The exporter records every Python return value that is a non-empty list of device dictionaries
/// as an "enumeration". Under the Python 3.11 that exported the pre-release corpus a list
/// comprehension runs in its own frame, so a filter such as <c>[d for d in infos if ...]</c> is
/// recorded as one more enumeration right after the hid.enumerate result it filters (or after the
/// input list it filters). Those lists are not device I/O. <see cref="Normalize"/> drops every list
/// whose entries were all seen before, in an earlier kept list or in the record's inputs; grouped
/// adapters apply it to the recorded and the computed side alike, so a real second enumeration
/// that only repeats known devices is dropped on both sides.
/// </summary>
public static class GoldenEnumerations
{
    public static JsonElement Normalize(JsonElement enumerations, JsonElement? inputs = null)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        if (inputs is { } values) Collect(values, seen);
        var kept = new List<JsonElement>();
        foreach (var list in enumerations.EnumerateArray())
        {
            var keys = list.EnumerateArray().Select(GoldenGroups.Canonical).ToArray();
            if (keys.Length > 0 && keys.All(seen.Contains)) continue;
            kept.Add(list);
            seen.UnionWith(keys);
        }
        // Raw text, not JsonSerializer: a recorded path may hold an escaped lone surrogate.
        using var document = JsonDocument.Parse("[" + string.Join(",", kept.Select(list => list.GetRawText())) + "]");
        return document.RootElement.Clone();
    }

    /// <summary>Normalizes a record's enumeration with its input values as already-seen devices.</summary>
    public static JsonElement Recorded(GoldenObservation record) =>
        Normalize(record.Record.GetProperty("enumeration"), record.Inputs);

    private static void Collect(JsonElement value, HashSet<string> seen)
    {
        switch (value.ValueKind)
        {
            case JsonValueKind.Object:
                if (value.TryGetProperty("product_id", out _)) seen.Add(GoldenGroups.Canonical(value));
                foreach (var property in value.EnumerateObject()) Collect(property.Value, seen);
                break;
            case JsonValueKind.Array:
                foreach (var item in value.EnumerateArray()) Collect(item, seen);
                break;
        }
    }
}
