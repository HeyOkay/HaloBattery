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
/// failing the test. Use it only to rebuild the list after a new export.
/// </summary>
public static class GoldenPending
{
    public const string EndMarker = "end of pending list";
    public const string FileName = "golden-pending.json";
    private static readonly Lazy<IReadOnlyList<GoldenPendingEntry>> List = new(() =>
        Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", FileName), Encoding.UTF8)));
    private static readonly Lazy<HashSet<string>> Identities = new(() => List.Value.Select(entry => entry.Identity).ToHashSet(StringComparer.Ordinal));
    private static readonly object DiscoveryGate = new();

    public static IReadOnlyList<GoldenPendingEntry> Entries => List.Value;
    public static bool IsPending(GoldenObservation observation) => Identities.Value.Contains(Identity(observation));
    public static string Sha256(GoldenObservation observation) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(observation.Record.GetRawText())));
    public static string Identity(GoldenObservation observation) =>
        new GoldenPendingEntry(observation.Provider, observation.Callable, observation.Test, Sha256(observation)).Identity;

    public static string? DiscoveryPath => Environment.GetEnvironmentVariable("HALOBATTERY_GOLDEN_PENDING_DISCOVERY") is { Length: > 0 } path ? path : null;
    public static bool Discovering => DiscoveryPath is not null;

    /// <summary>Records an unlisted observation that does not replay (discovery mode only).</summary>
    public static void Discover(GoldenObservation observation, string reason)
    {
        string path = DiscoveryPath ?? throw new InvalidOperationException("Not in golden pending discovery mode.");
        string line = Identity(observation) + "\t" + reason.ReplaceLineEndings(" ").Replace('\t', ' ') + "\n";
        lock (DiscoveryGate) File.AppendAllText(path, line, new UTF8Encoding(false));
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
