using System.Text.Json;
using HaloBattery.Tests.Golden;

namespace HaloBattery.Tests;

/// <summary>The pending list is exact, strict and enforced in both directions.</summary>
public sealed class GoldenPendingTests
{
    private static readonly Lazy<GoldenCorpus> Corpus = new(() => GoldenCorpus.Load(Path.Combine(AppContext.BaseDirectory, "golden"), ProviderContractTests.FindRepository()));

    [Fact]
    public void EveryEntryNamesExactlyOneCorpusObservation()
    {
        var identities = Corpus.Value.Observations.GroupBy(GoldenPending.Identity, StringComparer.Ordinal).ToDictionary(group => group.Key, group => group.Count(), StringComparer.Ordinal);
        Assert.NotEmpty(GoldenPending.Entries);
        Assert.All(GoldenPending.Entries, entry => Assert.Equal(1, identities.GetValueOrDefault(entry.Identity)));
        Assert.Equal(GoldenPending.Entries.Count, Corpus.Value.Observations.Count(GoldenPending.IsPending));
    }

    [Fact]
    public void EveryProviderWithoutAPortIsPendingWhole()
    {
        var ported = GoldenCoverageHarness.Stages.SelectMany(stage => stage.Families).SelectMany(family => family.Providers).ToHashSet(StringComparer.Ordinal);
        foreach (var (provider, count) in GoldenIndex.ProviderCounts.Where(pair => !ported.Contains(pair.Key)))
            Assert.Equal(count, GoldenPending.Entries.Count(entry => entry.Provider == provider));
    }

    [Fact]
    public void ListIsOneSortedEntryPerLineEndingWithTheMarker()
    {
        var lines = File.ReadAllLines(Path.Combine(AppContext.BaseDirectory, "Fixtures", GoldenPending.FileName));
        var entries = lines.Where(line => line.TrimStart().StartsWith("{\"provider\"", StringComparison.Ordinal)).ToArray();
        Assert.Equal(GoldenPending.Entries.Count, entries.Length);
        Assert.All(entries, line => Assert.EndsWith("},", line));
        Assert.Contains(lines, line => line.Trim() == "\"" + GoldenPending.EndMarker + "\"");
    }

    [Theory]
    [InlineData("[{\"provider\":\"b\",\"callable\":\"c\",\"test\":\"t\",\"sha256\":\"S\"},{\"provider\":\"a\",\"callable\":\"c\",\"test\":\"t\",\"sha256\":\"S\"},\"end of pending list\"]")]
    [InlineData("[{\"provider\":\"a\",\"callable\":\"c\",\"test\":\"t\",\"sha256\":\"S\"},{\"provider\":\"a\",\"callable\":\"c\",\"test\":\"t\",\"sha256\":\"S\"},\"end of pending list\"]")]
    [InlineData("[{\"provider\":\"a\",\"callable\":\"c\",\"test\":\"t\",\"sha256\":\"S\"}]")]
    [InlineData("[{\"provider\":\"a\",\"callable\":\"c\",\"test\":\"t\",\"sha256\":\"S\",\"why\":\"x\"},\"end of pending list\"]")]
    [InlineData("[{\"provider\":\"a\",\"callable\":\"c\",\"test\":\"t\",\"sha256\":\"ABC\"},\"end of pending list\"]")]
    public void ParserRejectsUnsortedDuplicateUnterminatedOrMalformedLists(string pending)
    {
        string text = "{\"schema_version\":1,\"about\":\"x\",\"pending\":" + pending.Replace("\"S\"", "\"" + new string('a', 64) + "\"") + "}";
        Assert.ThrowsAny<Exception>(() => GoldenPending.Parse(text));
    }

    [Fact]
    public void GroupComparisonFailsUnlistedMismatchesAndListedRecordsThatReplay()
    {
        var unlisted = Corpus.Value.Observations.First(observation => !GoldenPending.IsPending(observation));
        var listed = Corpus.Value.Observations.First(GoldenPending.IsPending);
        string Key(GoldenObservation observation) => observation.Record.GetRawText();

        Assert.Null(GoldenGroups.Compare("exact", [unlisted], Key, [Key(unlisted)], null));
        Assert.Contains("not reproduced", GoldenGroups.Compare("missing", [unlisted], Key, [], null));
        Assert.Contains("unrecorded", GoldenGroups.Compare("extra", [unlisted], Key, [Key(unlisted), "other"], null));
        Assert.Contains("scenario failed", GoldenGroups.Compare("threw", [unlisted], Key, null, new InvalidDataException("boom")));
        Assert.Contains("replays now", GoldenGroups.Compare("ported", [listed], Key, [Key(listed)], null));
        Assert.Null(GoldenGroups.Compare("still pending", [listed], Key, ["old behaviour"], null));
        Assert.Null(GoldenGroups.Compare("still pending", [listed], Key, null, new InvalidDataException("unported")));
        // A listed record next to an unlisted one: the unlisted one must still replay exactly.
        Assert.Contains("unrecorded", GoldenGroups.Compare("mixed", [unlisted, listed], Key, [Key(unlisted), "old behaviour"], null));
    }

    [Fact]
    public async Task PerRecordRunnerFailsAListedObservationThatReplays()
    {
        var listed = Corpus.Value.Observations.First(GoldenPending.IsPending);
        var registry = new GoldenAdapterRegistry([new AlwaysReplays(listed)]);
        var error = await Assert.ThrowsAnyAsync<Exception>(() => new GoldenReplayRunner(registry).ReplayAsync([listed]));
        Assert.Contains("replay now", error.Message);
    }

    /// <summary>Answers with the recorded result, as a finished port would.</summary>
    private sealed class AlwaysReplays(GoldenObservation target) : IGoldenScenarioAdapter
    {
        public string Name => "test.always";
        public bool Supports(GoldenObservation observation) => observation == target;
        public ValueTask InitializeAsync(GoldenScenarioContext context, CancellationToken cancellationToken) => ValueTask.CompletedTask;
        public ValueTask<GoldenResult> InvokeAsync(GoldenScenarioContext context, CancellationToken cancellationToken) =>
            ValueTask.FromResult(context.Observation.Expected.TryGetProperty("return", out var value)
                ? new GoldenResult(value.Clone(), null)
                : GoldenResult.Raised(context.Observation.Expected.GetProperty("raises").GetString()!));
    }
}
