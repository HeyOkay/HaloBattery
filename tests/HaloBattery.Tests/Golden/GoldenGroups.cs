namespace HaloBattery.Tests.Golden;

/// <summary>
/// Shared comparison for grouped replays: an adapter reconstructs one named Python source
/// scenario, computes its observation keys, and this compares them with the recorded group.
/// A record replays when the scenario ran, produced the record's key, and produced no key
/// that the group does not record (the group is compared as a whole, as before). Every record
/// not listed in golden-pending.json must replay; a listed record must not (once it does, its
/// line must go). So a scenario whose Python behaviour changed lists all its records.
/// </summary>
public static class GoldenGroups
{
    public static Task ReplayAsync<TKey>(IEnumerable<GoldenObservation> records, Func<GoldenObservation, TKey> groupBy,
        Func<IGrouping<TKey, GoldenObservation>, Task<IEnumerable<string>>> actualKeys, Func<GoldenObservation, string> recordedKey,
        Func<TKey, string>? label = null, bool distinctRecords = true) where TKey : notnull
        => ReplayCoreAsync(records.GroupBy(groupBy).Select(group => (label?.Invoke(group.Key) ?? group.Key.ToString()!,
            (IReadOnlyList<GoldenObservation>)group.ToArray(), (Func<Task<IEnumerable<string>>>)(() => actualKeys(group)))), recordedKey, distinctRecords);

    public static Task ReplayAsync<TKey>(IEnumerable<GoldenObservation> records, Func<GoldenObservation, TKey> groupBy,
        Func<IGrouping<TKey, GoldenObservation>, IEnumerable<string>> actualKeys, Func<GoldenObservation, string> recordedKey,
        Func<TKey, string>? label = null, bool distinctRecords = true) where TKey : notnull
        => ReplayAsync(records, groupBy, group => Task.FromResult(actualKeys(group)), recordedKey, label, distinctRecords);

    private static async Task ReplayCoreAsync(IEnumerable<(string Name, IReadOnlyList<GoldenObservation> Records, Func<Task<IEnumerable<string>>> Actual)> groups,
        Func<GoldenObservation, string> recordedKey, bool distinctRecords)
    {
        var failures = new List<string>();
        foreach (var (name, records, actualKeys) in groups)
        {
            IReadOnlyCollection<string>? actual = null; Exception? error = null;
            try { actual = (await actualKeys()).ToHashSet(StringComparer.Ordinal); }
            catch (Exception exception) when (exception is not OperationCanceledException) { error = exception; }
            if (Compare(name, records, recordedKey, actual, error, distinctRecords) is { } failure) failures.Add(failure);
        }
        Assert.True(failures.Count == 0, string.Join(Environment.NewLine, failures));
        GoldenPending.FailIfDiscovering();
    }

    /// <summary>One group: null when it agrees with the recording and the pending list, else the failure.</summary>
    public static string? Compare(string name, IReadOnlyList<GoldenObservation> records, Func<GoldenObservation, string> recordedKey,
        IReadOnlyCollection<string>? actual, Exception? error, bool distinctRecords = true)
    {
        var keys = new string?[records.Count];
        var problems = new List<string>();
        for (int index = 0; index < records.Count; index++)
        {
            try { keys[index] = recordedKey(records[index]); }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                if (!GoldenPending.IsPending(records[index]) && !GoldenPending.Discovering)
                    problems.Add("recorded key of " + records[index].Identity + ": " + Short(exception));
                else if (!GoldenPending.IsPending(records[index])) GoldenPending.Discover(records[index], name + ": recorded key: " + Short(exception));
            }
        }
        var recorded = keys.Where(key => key is not null).Select(key => key!).ToArray();
        if (distinctRecords && recorded.Distinct(StringComparer.Ordinal).Count() != recorded.Length)
            problems.Add($"expected {records.Count} distinct recorded keys, found {recorded.Distinct(StringComparer.Ordinal).Count()}");
        var observed = actual as IReadOnlySet<string> ?? actual?.ToHashSet(StringComparer.Ordinal);
        var extra = observed?.Except(recorded, StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray() ?? [];
        string? firstMissing = null;
        for (int index = 0; index < records.Count; index++)
        {
            var record = records[index];
            bool reproduced = observed is not null && keys[index] is { } key && observed.Contains(key);
            bool replays = reproduced && extra.Length == 0;
            if (GoldenPending.IsPending(record))
            {
                if (replays) problems.Add(record.Identity + " replays now; remove its line from " + GoldenPending.FileName);
            }
            else if (!replays && keys[index] is not null)
            {
                string reason = error is not null ? Short(error) : !reproduced ? "not reproduced" : $"its scenario produced {extra.Length} unrecorded key(s)";
                if (GoldenPending.Discovering) GoldenPending.Discover(record, name + ": " + reason);
                else { problems.Add(reason + ": " + record.Identity); if (!reproduced) firstMissing ??= keys[index]; }
            }
        }
        bool allPending = records.All(GoldenPending.IsPending);
        if (problems.Count > 0 && extra.Length > 0 && !allPending)
            problems.Add($"{extra.Length} unrecorded actual key(s)" + Difference(firstMissing ?? recorded.FirstOrDefault() ?? "", extra[0]));
        if (problems.Count == 0) return null;
        if (error is not null) problems.Insert(0, "scenario failed: " + Short(error));
        return name + ": " + string.Join("; ", problems.Take(12)) + (problems.Count > 12 ? $"; ... {problems.Count - 12} more" : "");
    }

    /// <summary>Order-independent JSON text for comparing a computed value with a recorded one.</summary>
    public static string Canonical(System.Text.Json.JsonElement value) => value.ValueKind switch
    {
        System.Text.Json.JsonValueKind.Object => "{" + string.Join(",", value.EnumerateObject().OrderBy(property => property.Name, StringComparer.Ordinal)
            .Select(property => System.Text.Json.JsonSerializer.Serialize(property.Name) + ":" + Canonical(property.Value))) + "}",
        System.Text.Json.JsonValueKind.Array => "[" + string.Join(",", value.EnumerateArray().Select(Canonical)) + "]",
        System.Text.Json.JsonValueKind.Number when value.TryGetDecimal(out decimal number) => number.ToString("G29", System.Globalization.CultureInfo.InvariantCulture),
        _ => value.GetRawText()
    };
    public static string Canonical(object? value) => Canonical(System.Text.Json.JsonSerializer.SerializeToElement(value));

    private static string Short(Exception error) => error.GetType().Name + ": " + error.Message[..Math.Min(900, error.Message.Length)];

    private static string Difference(string expected, string actual)
    {
        int offset = 0;
        while (offset < Math.Min(expected.Length, actual.Length) && expected[offset] == actual[offset]) offset++;
        string Context(string value) => value.Substring(Math.Max(0, offset - 80), Math.Min(220, value.Length - Math.Max(0, offset - 80)));
        return $"; first difference at {offset}. Expected context: {Context(expected)}; actual context: {Context(actual)}";
    }
}
