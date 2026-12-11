using System.Text.Json;

namespace HaloBattery.Tests.Golden;

/// <summary>
/// Counts taken from the frozen golden index (tests/golden/index.json), so a corpus count is
/// written in one place: the export. GoldenCorpus.Load pins the index bytes through the
/// provenance manifest; tests compare what they replay with these numbers exactly.
/// </summary>
public static class GoldenIndex
{
    private sealed record Data(int VectorCount, IReadOnlyDictionary<string, int> ProviderCounts, int TestSourceCount);
    private static readonly Lazy<Data> Index = new(Load);

    public static int VectorCount => Index.Value.VectorCount;
    public static IReadOnlyDictionary<string, int> ProviderCounts => Index.Value.ProviderCounts;
    public static int TestSourceCount => Index.Value.TestSourceCount;

    /// <summary>The exported vector count of one provider module (0 for a module without vectors).</summary>
    public static int Count(string provider) => ProviderCounts.GetValueOrDefault(provider);

    /// <summary>Provider name to exported vector count, for an adapter family's providers.</summary>
    public static IReadOnlyDictionary<string, int> Family(params string[] providers) =>
        providers.ToDictionary(provider => provider, Count, StringComparer.Ordinal);

    /// <summary>Callable to vector count of one provider file, read straight from its JSON.</summary>
    public static IReadOnlyDictionary<string, int> CallableCounts(string provider)
    {
        using var document = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "golden", provider + ".json")));
        return document.RootElement.GetProperty("vectors").EnumerateArray().GroupBy(vector => vector.GetProperty("callable").GetString()!, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.Count(), StringComparer.Ordinal);
    }

    private static Data Load()
    {
        using var document = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "golden", "index.json")));
        var root = document.RootElement;
        var counts = root.GetProperty("provider_counts").EnumerateObject()
            .ToDictionary(item => item.Name, item => item.Value.GetInt32(), StringComparer.Ordinal);
        return new(root.GetProperty("vector_count").GetInt32(), counts, root.GetProperty("test_source_sha256").EnumerateObject().Count());
    }
}
