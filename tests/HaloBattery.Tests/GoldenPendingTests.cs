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

    /// <summary>
    /// The only kinds of observation that may be listed as pending: provider, callable, the
    /// exact number of listed records and why they cannot replay. Listing anything else (or
    /// more records of a listed callable) fails until this allowlist is consciously extended
    /// with a reason; an entry that no longer matches the list must be removed.
    /// </summary>
    private static readonly (string Provider, string Callable, int Count, string Reason)[] AllowedPending =
    [
        ("pulsar", "me5_awake_seconds", 8,
            "Returns the exporting PC's QueryUnbiasedInterruptTime uptime, which no C# run can reproduce; " +
            "Me5AwakeSecondsRecordsAndTheCSharpClockHaveTheSameShape checks the shape instead."),
    ];

    [Fact]
    public void OnlyAllowlistedProviderCallablePairsArePending()
    {
        Assert.All(AllowedPending, allowed => Assert.False(string.IsNullOrWhiteSpace(allowed.Reason)));
        var listed = GoldenPending.Entries.GroupBy(entry => (entry.Provider, entry.Callable))
            .Select(group => $"{group.Key.Provider}.{group.Key.Callable} x{group.Count()}").Order(StringComparer.Ordinal);
        var allowed = AllowedPending.Select(item => $"{item.Provider}.{item.Callable} x{item.Count}").Order(StringComparer.Ordinal);
        Assert.Equal(allowed, listed);
    }

    [Fact]
    public void Me5AwakeSecondsRecordsAndTheCSharpClockHaveTheSameShape()
    {
        // The pending records stay listed (their exact value is the exporting host's uptime),
        // but they and the C# clock must agree on shape: no inputs or I/O, and a finite,
        // non-negative number of seconds that does not run backwards.
        var records = Corpus.Value.Observations.Where(observation => observation.Provider == "pulsar" && observation.Callable == "me5_awake_seconds").ToArray();
        Assert.Equal(8, records.Length);
        Assert.All(records, record =>
        {
            Assert.True(GoldenPending.IsPending(record));
            Assert.Empty(record.Inputs.EnumerateObject());
            Assert.Equal(0, record.Record.GetProperty("transport").GetArrayLength());
            Assert.Equal(0, record.Record.GetProperty("enumeration").GetArrayLength());
            var value = record.Expected.GetProperty("return");
            Assert.Equal(JsonValueKind.Number, value.ValueKind);
            Assert.True(double.IsFinite(value.GetDouble()) && value.GetDouble() >= 0, value.GetRawText());
        });
        double first = Assert.NotNull(HaloBattery.Core.Providers.Vendors.PulsarProvider.Me5AwakeSeconds());
        double second = Assert.NotNull(HaloBattery.Core.Providers.Vendors.PulsarProvider.Me5AwakeSeconds());
        Assert.True(double.IsFinite(first) && first >= 0, first.ToString(System.Globalization.CultureInfo.InvariantCulture));
        Assert.True(second >= first, $"{second} < {first}");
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

    [Fact]
    public void TheDiscoveryVariableIsNeverSetForARealRun() =>
        Assert.True(Environment.GetEnvironmentVariable(GoldenPending.DiscoveryVariable) is not { Length: > 0 },
            GoldenPending.DiscoveryVariable + " is set: discovery mode rebuilds the pending list and must never produce a green run.");

    [Fact]
    public async Task DiscoveryInThePerRecordRunnerWritesTheRecordAndStillFails()
    {
        var unlisted = Corpus.Value.Observations.First(observation => !GoldenPending.IsPending(observation));
        string path = Path.Combine(Path.GetTempPath(), "golden-discovery-" + Guid.NewGuid().ToString("N") + ".tsv");
        try
        {
            using (GoldenPending.DiscoverInto(path))
            {
                var error = await Assert.ThrowsAnyAsync<Exception>(() => new GoldenReplayRunner(new GoldenAdapterRegistry([new AlwaysFails(unlisted)])).ReplayAsync([unlisted]));
                Assert.Contains("discovery mode", error.Message);
                Assert.Contains(path, error.Message);
            }
            Assert.StartsWith(GoldenPending.Identity(unlisted) + "\t", Assert.Single(File.ReadAllLines(path)));
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public async Task DiscoveryInAGroupedReplayWritesTheRecordAndStillFails()
    {
        var unlisted = Corpus.Value.Observations.First(observation => !GoldenPending.IsPending(observation));
        string path = Path.Combine(Path.GetTempPath(), "golden-discovery-" + Guid.NewGuid().ToString("N") + ".tsv");
        try
        {
            using (GoldenPending.DiscoverInto(path))
            {
                var error = await Assert.ThrowsAnyAsync<Exception>(() => GoldenGroups.ReplayAsync([unlisted], _ => "group", _ => new[] { "other" }, record => record.Record.GetRawText()));
                Assert.Contains("discovery mode", error.Message);
            }
            Assert.StartsWith(GoldenPending.Identity(unlisted) + "\t", Assert.Single(File.ReadAllLines(path)));
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public async Task ADeferredDiscoveryScopeDiscoversEverythingThenFailsOnceAtItsEnd()
    {
        var unlisted = Corpus.Value.Observations.Where(observation => !GoldenPending.IsPending(observation)).Take(2).ToArray();
        string path = Path.Combine(Path.GetTempPath(), "golden-discovery-" + Guid.NewGuid().ToString("N") + ".tsv");
        try
        {
            using (GoldenPending.DiscoverInto(path))
            {
                using (GoldenPending.DeferDiscoveryFailure())
                {
                    await GoldenGroups.ReplayAsync(unlisted.Take(1), _ => "group", _ => new[] { "other" }, record => record.Record.GetRawText());
                    var coverage = await new GoldenReplayRunner(new GoldenAdapterRegistry([new AlwaysFails(unlisted[1])])).ReplayAsync(unlisted.Skip(1));
                    Assert.Equal(1, coverage.Listed);
                }
                Assert.Contains("discovery mode", Assert.ThrowsAny<Exception>(GoldenPending.FailIfDiscovering).Message);
            }
            var lines = File.ReadAllLines(path);
            Assert.Equal(2, lines.Length);
            Assert.All(unlisted.Zip(lines), pair => Assert.StartsWith(GoldenPending.Identity(pair.First) + "\t", pair.Second));
            // Outside the discovery scope the same call is a no-op.
            GoldenPending.FailIfDiscovering();
        }
        finally { File.Delete(path); }
    }

    /// <summary>A port whose answer differs from the recording.</summary>
    private sealed class AlwaysFails(GoldenObservation target) : IGoldenScenarioAdapter
    {
        public string Name => "test.fails";
        public bool Supports(GoldenObservation observation) => observation == target;
        public ValueTask InitializeAsync(GoldenScenarioContext context, CancellationToken cancellationToken) => ValueTask.CompletedTask;
        public ValueTask<GoldenResult> InvokeAsync(GoldenScenarioContext context, CancellationToken cancellationToken) =>
            ValueTask.FromResult(GoldenResult.Raised("NotTheRecordedOutcome"));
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
