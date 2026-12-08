using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Scheduling;

namespace HaloBattery.Tests;

public sealed class CoordinatorSnapshotOwnershipTests
{
    private sealed class Clock : TimeProvider
    {
        public long Seconds = 100;
        public override long TimestampFrequency => 1;
        public override long GetTimestamp() => Seconds;
    }

    private sealed class Provider(string name, Func<Task<IReadOnlyList<DeviceStatus>>> poll) : IDeviceProvider
    {
        public string Name => name;
        public int Calls;
        public string[] Lines = [];
        public Dictionary<string, string> Aliases = new(StringComparer.Ordinal);
        public IReadOnlyList<string> Diagnostics => Lines;
        public IReadOnlyDictionary<string, string> LegacyKeyAliases => Aliases;
        public Task<IReadOnlyList<DeviceStatus>> PollAsync(CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref Calls);
            return poll();
        }
    }

    private static Task<IReadOnlyList<DeviceStatus>> Result(params DeviceStatus[] statuses) =>
        Task.FromResult<IReadOnlyList<DeviceStatus>>(statuses);
    private static Dictionary<string, object?> Parameters(int value) => new() { ["number"] = value };

    [Fact]
    public async Task RepeatedSnapshotsAndUnchangedPeerPublicationsOwnAllMutableContainers()
    {
        var clock = new Clock();
        var primary = new Provider("primary", () => Result(new DeviceStatus("device", "Original", 65, UiParams: Parameters(1))));
        var peer = new Provider("empty", () => Result());
        using var scheduler = new PollingCoordinator([
            new(primary, TimeSpan.FromHours(1)), new(peer, TimeSpan.FromSeconds(5))], clock);
        var first = await scheduler.PollOnceAsync();
        var original = Assert.Single(first.Statuses);
        var second = scheduler.Snapshot;
        Assert.NotSame(original, Assert.Single(second.Statuses));
        Assert.NotSame(original.UiParams, second.Statuses[0].UiParams);
        Assert.NotSame(first.Statuses, second.Statuses);
        Assert.NotSame(first.FreshKeys, second.FreshKeys);
        Assert.NotSame(first.Errors, second.Errors);

        Assert.IsAssignableFrom<IDictionary<string, object?>>(original.UiParams)["number"] = 999;
        Assert.IsAssignableFrom<IList<DeviceStatus>>(first.Statuses)[0] = original with { Key = "outside", Name = "Poison" };
        Assert.IsAssignableFrom<ISet<string>>(first.FreshKeys).Add("outside");
        Assert.IsAssignableFrom<IDictionary<string, string>>(first.Errors)["outside"] = "Poison";
        peer.Lines = ["empty peer observed again"];
        clock.Seconds += 5;
        var next = await scheduler.PollOnceAsync();
        var status = Assert.Single(next.Statuses);
        Assert.Equal("device", status.Key);
        Assert.Equal("Original", status.Name);
        Assert.Equal(1, status.UiParams["number"]);
        Assert.Empty(next.FreshKeys);
        Assert.Empty(next.Errors);
        Assert.Equal(1, primary.Calls);
        Assert.Equal(2, peer.Calls);
        Assert.True(next.Revision > second.Revision);
        Assert.Equal("empty peer observed again", Assert.Single(next.Diagnostics.Single(row => row.Name == "empty").Lines));
        Assert.Equal(1, Assert.Single(scheduler.Snapshot.Statuses).UiParams["number"]);
    }

    [Fact]
    public async Task ProviderArrayAndParametersCannotRewriteCompletedPublicationsWithoutAnotherPoll()
    {
        var parameters = Parameters(1);
        DeviceStatus[] source = [new("old", "Old reading", 65, UiParams: parameters)];
        var provider = new Provider("source", () => Task.FromResult<IReadOnlyList<DeviceStatus>>(source));
        using var scheduler = new PollingCoordinator([new(provider)]);
        var previous = await scheduler.PollOnceAsync();
        parameters["number"] = 2;
        source[0] = new("new", "New reading", 40, UiParams: parameters);
        foreach (var snapshot in new[] { previous, scheduler.Snapshot, scheduler.Snapshot })
        {
            var kept = Assert.Single(snapshot.Statuses);
            Assert.Equal("old", kept.Key);
            Assert.Equal(65, kept.Level);
            Assert.Equal(1, kept.UiParams["number"]);
        }
        var refreshed = await scheduler.PollOnceAsync(force: true);
        var changed = Assert.Single(refreshed.Statuses);
        Assert.Equal("new", changed.Key);
        Assert.Equal(40, changed.Level);
        Assert.Equal(2, changed.UiParams["number"]);
        Assert.Equal("old", Assert.Single(previous.Statuses).Key);
        Assert.Equal(1, previous.Statuses[0].UiParams["number"]);
    }

    [Fact]
    public async Task ChangedObservationRecomputesBluetoothDeduplicationWhilePeerKeepsItsReading()
    {
        var clock = new Clock();
        var hidStatus = new DeviceStatus("hid:one", "Audeze Maxwell Headset", 65, Source: "audeze");
        var hid = new Provider("hid", () => Result(hidStatus));
        var bluetooth = new Provider("bluetooth", () => Result(new DeviceStatus("bt:one", "Audeze Maxwell BT", 80, Source: "bluetooth")));
        using var scheduler = new PollingCoordinator([
            new(hid, TimeSpan.FromSeconds(5)), new(bluetooth, TimeSpan.FromHours(1))], clock);
        await scheduler.PollOnceAsync();
        Assert.Equal("hid:one", Assert.Single(scheduler.Snapshot.Statuses).Key);
        _ = scheduler.Snapshot;
        hidStatus = hidStatus with { Online = false };
        clock.Seconds += 5;
        var offline = await scheduler.PollOnceAsync();
        Assert.Equal(2, offline.Statuses.Count);
        Assert.Contains(offline.Statuses, status => status.Key == "bt:one" && status.Online);
        hidStatus = hidStatus with { Online = true, Level = 45 };
        clock.Seconds += 5;
        var recovered = await scheduler.PollOnceAsync();
        Assert.Equal("hid:one", Assert.Single(recovered.Statuses).Key);
        Assert.Equal(45, recovered.Statuses[0].Level);
        Assert.Equal(1, bluetooth.Calls);
        Assert.Equal(2, offline.Statuses.Count);
    }

    [Fact]
    public async Task FailureRecoveryAndSuspendCannotReuseOldProjectionOrFreshAliases()
    {
        var clock = new Clock();
        bool fail = false;
        int level = 65;
        var provider = new Provider("source", () => fail ?
            Task.FromException<IReadOnlyList<DeviceStatus>>(new IOException("fixture failure")) :
            Result(new DeviceStatus("device", "Reading", level, UiParams: Parameters(level))));
        provider.Aliases["legacy"] = "device";
        using var scheduler = new PollingCoordinator([new(provider)], clock);
        var healthy = await scheduler.PollOnceAsync();
        _ = scheduler.Snapshot;
        fail = true;
        var failed = await scheduler.PollOnceAsync(force: true);
        var stale = Assert.Single(failed.Statuses);
        Assert.False(stale.Online);
        Assert.True(stale.PollingStale);
        Assert.False(stale.ChargingKnown);
        Assert.Single(failed.Errors);
        Assert.Empty(failed.FreshKeys);
        Assert.Empty(failed.Aliases);
        Assert.IsAssignableFrom<IDictionary<string, object?>>(stale.UiParams)["number"] = -1;
        Assert.Equal(65, Assert.Single(scheduler.Snapshot.Statuses).UiParams["number"]);
        fail = false; level = 40; clock.Seconds += 5;
        var recovered = await scheduler.PollOnceAsync();
        Assert.True(Assert.Single(recovered.Statuses).Online);
        Assert.False(recovered.Statuses[0].PollingStale);
        Assert.Equal(40, recovered.Statuses[0].Level);
        Assert.Equal("device", recovered.Aliases["legacy"]);
        Assert.Empty(recovered.Errors);
        scheduler.Suspend();
        int calls = provider.Calls;
        var suspended = await scheduler.PollOnceAsync(force: true);
        Assert.Equal(calls, provider.Calls);
        Assert.Empty(suspended.FreshKeys);
        Assert.Empty(suspended.Aliases);
        Assert.Equal(40, Assert.Single(suspended.Statuses).Level);
        level = 20;
        scheduler.Resume();
        var resumed = await scheduler.PollOnceAsync();
        Assert.Equal(20, Assert.Single(resumed.Statuses).Level);
        Assert.Equal("device", Assert.Single(resumed.FreshKeys));
        Assert.Equal(65, Assert.Single(healthy.Statuses).Level);
        Assert.False(healthy.Statuses[0].PollingStale);
    }

    [Fact]
    public async Task EmptyPeerPublicationClearsAliasesWithoutDiscardingTheUnchangedTarget()
    {
        var clock = new Clock();
        var emptyResult = new TaskCompletionSource<IReadOnlyList<DeviceStatus>>(TaskCreationOptions.RunContinuationsAsynchronously);
        var aliasPublished = new TaskCompletionSource<PollSnapshot>(TaskCreationOptions.RunContinuationsAsynchronously);
        var target = new Provider("target", () => Result(new DeviceStatus("device", "Target", 65)));
        target.Aliases["legacy"] = "device";
        var empty = new Provider("empty", () => emptyResult.Task);
        using var scheduler = new PollingCoordinator([
            new(target, TimeSpan.FromSeconds(5)), new(empty, TimeSpan.FromHours(1))], clock);
        scheduler.Updated += snapshot =>
        {
            if (snapshot.Aliases.ContainsKey("legacy")) aliasPublished.TrySetResult(snapshot);
        };
        var polling = scheduler.PollOnceAsync();
        try
        {
            var publication = await aliasPublished.Task.WaitAsync(TimeSpan.FromSeconds(2));
            Assert.Equal("device", Assert.Single(publication.FreshKeys));
            Assert.IsAssignableFrom<IDictionary<string, string>>(publication.Aliases)["legacy"] = "outside";
            Assert.Equal("device", scheduler.Snapshot.Aliases["legacy"]);
        }
        finally { emptyResult.TrySetResult([]); }
        var final = await polling;
        Assert.Equal("device", Assert.Single(final.Statuses).Key);
        Assert.Empty(final.FreshKeys);
        Assert.Empty(final.Aliases);
        Assert.Empty(scheduler.Snapshot.Aliases);
        Assert.Single(target.Aliases);
        clock.Seconds += 5;
        var fresh = await scheduler.PollOnceAsync();
        Assert.Equal("device", fresh.Aliases["legacy"]);
        Assert.Equal("device", Assert.Single(fresh.FreshKeys));
        Assert.Equal(1, empty.Calls);
    }

    [Fact]
    public async Task ChangedAliasMetadataUsesCurrentFreshObservationAndDoesNotMutateOlderSnapshots()
    {
        var status = new DeviceStatus("device", "Reading", 65);
        var provider = new Provider("source", () => Result(status));
        provider.Aliases["legacy-a"] = "device";
        using var scheduler = new PollingCoordinator([new(provider)]);
        var previous = await scheduler.PollOnceAsync();
        _ = scheduler.Snapshot;
        provider.Aliases.Clear();provider.Aliases["legacy-b"] = "device";
        Assert.Equal("device", scheduler.Snapshot.Aliases["legacy-a"]);
        var current = await scheduler.PollOnceAsync(force: true);
        Assert.False(current.Aliases.ContainsKey("legacy-a"));
        Assert.Equal("device", current.Aliases["legacy-b"]);
        Assert.Equal("device", previous.Aliases["legacy-a"]);
        Assert.False(previous.Aliases.ContainsKey("legacy-b"));
        Assert.Equal(65, Assert.Single(current.Statuses).Level);
        Assert.True(current.Revision > previous.Revision);
    }
}
