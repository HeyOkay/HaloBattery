using System.Text.Json;

namespace HaloBattery.Tests.Golden;

/// <summary>
/// The exporter records every Python return value that is a non-empty list of device dictionaries
/// as an "enumeration". Under the Python 3.11 that exported the pre-release corpus a list
/// comprehension runs in its own frame, so a filter such as <c>[d for d in infos if ...]</c> is
/// recorded as one more enumeration right after the list it filters. Those lists are not device
/// I/O. <see cref="Normalize"/> drops exactly that artefact: a list that is an order-preserving
/// subsequence of its source, where the source is
/// <list type="bullet">
/// <item>the list immediately before it (a filter, or a filter of a filter),</item>
/// <item>the most recent kept list, i.e. the enumeration being filtered (sibling filters such as
/// <c>[d for d in infos if d["product_id"] == pid]</c> for each pid), or</item>
/// <item>for the first list only, a device list among the record's inputs (a helper filtering
/// the infos it was given).</item>
/// </list>
/// Anything else is kept: a re-enumeration after another list, a list in another order or one
/// that mixes devices from several lists is real I/O. Grouped adapters apply this to the recorded
/// and the computed side alike, so such an extra or missing enumeration fails the comparison.
/// (The previous rule dropped every list whose devices had all been seen anywhere before, which
/// also hid those.) A re-enumeration that repeats the list before it, or the enumeration being
/// filtered, is indistinguishable from an all-pass filter and is still dropped.
/// </summary>
public static class GoldenEnumerations
{
    public static JsonElement Normalize(JsonElement enumerations, JsonElement? inputs = null)
    {
        var inputLists = new List<string[]>();
        if (inputs is { } values) CollectLists(values, inputLists);
        string[]? previous = null, lastKept = null;
        var kept = new List<JsonElement>();
        foreach (var list in enumerations.EnumerateArray())
        {
            var keys = list.EnumerateArray().Select(GoldenGroups.Canonical).ToArray();
            IEnumerable<string[]> sources = previous is null ? inputLists : lastKept is null ? [previous] : [previous, lastKept];
            if (keys.Length == 0 || !sources.Any(source => IsSubsequence(keys, source)))
            {
                kept.Add(list);
                lastKept = keys;
            }
            previous = keys;
        }
        // Raw text, not JsonSerializer: a recorded path may hold an escaped lone surrogate.
        using var document = JsonDocument.Parse("[" + string.Join(",", kept.Select(list => list.GetRawText())) + "]");
        return document.RootElement.Clone();
    }

    /// <summary>Normalizes a record's enumeration with its input device lists as possible sources of the first list.</summary>
    public static JsonElement Recorded(GoldenObservation record) =>
        Normalize(record.Record.GetProperty("enumeration"), record.Inputs);

    private static bool IsSubsequence(string[] items, string[] source)
    {
        int next = 0;
        foreach (string item in source)
            if (next < items.Length && string.Equals(items[next], item, StringComparison.Ordinal)) next++;
        return next == items.Length;
    }

    /// <summary>Every non-empty array of device dictionaries (objects with a product_id) in the inputs.</summary>
    private static void CollectLists(JsonElement value, List<string[]> lists)
    {
        switch (value.ValueKind)
        {
            case JsonValueKind.Object:
                foreach (var property in value.EnumerateObject()) CollectLists(property.Value, lists);
                break;
            case JsonValueKind.Array:
                var items = value.EnumerateArray().ToArray();
                if (items.Length > 0 && items.All(item => item.ValueKind == JsonValueKind.Object && item.TryGetProperty("product_id", out _)))
                    lists.Add(items.Select(GoldenGroups.Canonical).ToArray());
                foreach (var item in items) CollectLists(item, lists);
                break;
        }
    }
}
