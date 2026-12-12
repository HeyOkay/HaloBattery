using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace HaloBattery.Tests.Golden;

public sealed record GoldenPendingEntry(string Provider, string Callable, string Test, string Sha256)
{
    public string Identity => Provider + "\t" + Callable + "\t" + Test + "\t" + Sha256;
}

/// <summary>
/// Golden observations the C# port cannot replay yet: Python behaviour changed after the
/// port, or the provider is not ported. Fixtures/golden-pending.json lists each one on its own
/// line, sorted by provider, callable, test and SHA-256 of the vector's raw JSON text in
/// tests/golden/&lt;provider&gt;.json (the exporter writes one vector per line: the hash covers
/// that line without its indentation and trailing comma). Every adapter skips a listed observation but checks that it
/// still fails: one that replays must be removed from the list, and an observation that is
/// not listed must replay. Porting a provider therefore means deleting its lines.
///
/// Discovery: with HALOBATTERY_GOLDEN_PENDING_DISCOVERY=&lt;file&gt;, an unlisted observation that
/// does not replay is appended to that file (tab-separated identity and reason) instead of
/// failing at once. Use it only to rebuild the list after a new export. Discovery never
/// passes: each replay entry point (<see cref="FailIfDiscovering"/>) still fails once it has
/// written its records, so the variable can never turn a run green.
/// </summary>
public static class GoldenPending
{
    public const string EndMarker = "end of pending list";
    public const string FileName = "golden-pending.json";
    private static readonly Lazy<IReadOnlyList<GoldenPendingEntry>> List = new(() =>
        Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", FileName), Encoding.UTF8)));
    private static readonly Lazy<HashSet<string>> Identities = new(() => List.Value.Select(entry => entry.Identity).ToHashSet(StringComparer.Ordinal));
    private static readonly object DiscoveryGate = new();
    private static readonly AsyncLocal<string?> DiscoveryPathOverride = new();
    private static readonly AsyncLocal<bool> Deferred = new();
    private static readonly AsyncLocal<IReadOnlyList<GoldenPendingEntry>?> TestEntries = new();
    private static int discovered;

    public static IReadOnlyList<GoldenPendingEntry> Entries => TestEntries.Value ?? List.Value;
    public static bool IsPending(GoldenObservation observation) => TestEntries.Value is { } entries
        ? entries.Any(entry => entry.Identity == Identity(observation)) : Identities.Value.Contains(Identity(observation));
    public static string Sha256(GoldenObservation observation) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(observation.Record.GetRawText())));
    public static string Identity(GoldenObservation observation) =>
        new GoldenPendingEntry(observation.Provider, observation.Callable, observation.Test, Sha256(observation)).Identity;

    public const string DiscoveryVariable = "HALOBATTERY_GOLDEN_PENDING_DISCOVERY";
    public static string? DiscoveryPath => DiscoveryPathOverride.Value ??
        (Environment.GetEnvironmentVariable(DiscoveryVariable) is { Length: > 0 } path ? path : null);
    public static bool Discovering => DiscoveryPath is not null;

    /// <summary>Records an unlisted observation that does not replay (discovery mode only).</summary>
    public static void Discover(GoldenObservation observation, string reason)
    {
        string path = DiscoveryPath ?? throw new InvalidOperationException("Not in golden pending discovery mode.");
        string line = Identity(observation) + "\t" + reason.ReplaceLineEndings(" ").Replace('\t', ' ') + "\n";
        lock (DiscoveryGate) { File.AppendAllText(path, line, new UTF8Encoding(false)); discovered++; }
    }

    /// <summary>
    /// The end of a replay entry point: in discovery mode, fail after the records are written
    /// (unless an enclosing <see cref="DeferDiscoveryFailure"/> scope fails at its own end).
    /// </summary>
    public static void FailIfDiscovering()
    {
        if (!Discovering || Deferred.Value) return;
        int count; lock (DiscoveryGate) count = discovered;
        Assert.Fail($"Golden pending discovery mode ({DiscoveryVariable}): {count} record(s) written to {DiscoveryPath} so far in this run. " +
            "Discovery never passes; unset the variable for a real run.");
    }

    /// <summary>
    /// Lets a caller that runs several replay entry points (the coverage harness) discover
    /// across all of them, then call <see cref="FailIfDiscovering"/> once after disposing.
    /// </summary>
    public static IDisposable DeferDiscoveryFailure()
    {
        bool previous = Deferred.Value; Deferred.Value = true;
        return new Scope(() => Deferred.Value = previous);
    }

    /// <summary>Test hook: discovery mode into <paramref name="path"/> for this async flow only (no process-wide variable).</summary>
    internal static IDisposable DiscoverInto(string path)
    {
        string? previous = DiscoveryPathOverride.Value; DiscoveryPathOverride.Value = path;
        return new Scope(() => DiscoveryPathOverride.Value = previous);
    }

    /// <summary>Exercise rejection of pending records without keeping a real corpus
    /// observation unported. Scoped to this test's async flow, never a process switch.</summary>
    internal static IDisposable PendingForTest(params GoldenObservation[] observations)
    {
        var previous = TestEntries.Value;
        TestEntries.Value = observations.Select(record => new GoldenPendingEntry(record.Provider, record.Callable, record.Test, Sha256(record))).ToArray();
        return new Scope(() => TestEntries.Value = previous);
    }

    private sealed class Scope(Action restore) : IDisposable
    {
        public void Dispose() => restore();
    }

    /// <summary>Strict reader: one entry object per pending element, sorted, unique, then the end marker.</summary>
    public static IReadOnlyList<GoldenPendingEntry> Parse(string text)
    {
        using var document = JsonDocument.Parse(text);
        var root = document.RootElement;
        GoldenValues.RequireKeys(root, "about", "pending", "schema_version");
        if (root.GetProperty("schema_version").GetInt32() != 1) throw new InvalidDataException("Unknown golden pending schema.");
        var items = root.GetProperty("pending").EnumerateArray().ToArray();
        if (items.Length == 0 || items[^1].ValueKind != JsonValueKind.String || items[^1].GetString() != EndMarker)
            throw new InvalidDataException("The golden pending list must end with \"" + EndMarker + "\".");
        var entries = new List<GoldenPendingEntry>();
        foreach (var item in items[..^1])
        {
            GoldenValues.RequireKeys(item, "callable", "provider", "sha256", "test");
            string Text(string name) => item.GetProperty(name).GetString() is { Length: > 0 } value ? value : throw new InvalidDataException("Empty golden pending " + name + ".");
            var entry = new GoldenPendingEntry(Text("provider"), Text("callable"), Text("test"), Text("sha256"));
            if (entry.Sha256.Length != 64 || entry.Sha256.Any(c => c is not (>= '0' and <= '9' or >= 'a' and <= 'f')))
                throw new InvalidDataException("Invalid golden pending SHA-256: " + entry.Identity);
            if (entries.Count > 0 && Compare(entries[^1], entry) >= 0)
                throw new InvalidDataException("Golden pending entries must be unique and sorted by provider, callable, test, sha256: " + entry.Identity);
            entries.Add(entry);
        }
        return entries;
    }

    public static int Compare(GoldenPendingEntry left, GoldenPendingEntry right)
    {
        int result = string.CompareOrdinal(left.Provider, right.Provider);
        if (result == 0) result = string.CompareOrdinal(left.Callable, right.Callable);
        if (result == 0) result = string.CompareOrdinal(left.Test, right.Test);
        return result != 0 ? result : string.CompareOrdinal(left.Sha256, right.Sha256);
    }
}
