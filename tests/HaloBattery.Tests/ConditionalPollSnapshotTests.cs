using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Scheduling;
using HaloBattery.Tray.Shell;

namespace HaloBattery.Tests;

public sealed class ConditionalPollSnapshotTests
{
    private sealed class Provider : IDeviceProvider
    {
        public string Name => "conditional-snapshot";
        public DeviceStatus Value = new("device", "Reading", 65, UiParams: new Dictionary<string, object?> { ["number"] = 1 });
        public Dictionary<string, string> Aliases = new() { ["legacy"] = "device" };
        public IReadOnlyDictionary<string, string> LegacyKeyAliases => Aliases;
        public IReadOnlyList<string> Diagnostics => [];
        public Task<IReadOnlyList<DeviceStatus>> PollAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<DeviceStatus>>([Value]);
    }

    [Theory]
    [InlineData(0, true)]
    [InlineData(1, false)]
    [InlineData(2, false)]
    public async Task ConditionalSnapshotRequiresStrictlyNewerCoordinatorRevision(long requested, bool expected)
    {
        var provider = new Provider();
        using var scheduler = new PollingCoordinator([new(provider)]);
        var publication = await scheduler.PollOnceAsync();
        Assert.Equal(1, publication.Revision);
        var snapshot = scheduler.SnapshotIfNewerThan(requested);
        Assert.Equal(expected, snapshot is not null);
        if (snapshot is not null)
        {
            Assert.Equal(publication.Revision, snapshot.Revision);
            Assert.Equal("device", Assert.Single(snapshot.Statuses).Key);
            Assert.Equal("device", Assert.Single(snapshot.FreshKeys));
            Assert.Equal("device", snapshot.Aliases["legacy"]);
        }
        else Assert.Same(publication, scheduler.SnapshotIfNewerThan(publication.Revision) ?? publication);
    }

    [Fact]
    public void InitialZeroRevisionUsesTheSameStrictComparison()
    {
        using var scheduler = new PollingCoordinator([]);
        Assert.Null(scheduler.SnapshotIfNewerThan(0));
        Assert.Null(scheduler.SnapshotIfNewerThan(long.MaxValue));
        var initial = Assert.IsType<PollSnapshot>(scheduler.SnapshotIfNewerThan(-1));
        Assert.Equal(0, initial.Revision);
        Assert.Empty(initial.Statuses);
        Assert.Empty(initial.FreshKeys);
        Assert.Empty(initial.Errors);
        Assert.Empty(initial.Aliases);
    }

    [Fact]
    public async Task ReturnedConditionalSnapshotHasIndependentCallerOwnedRecordsAndContainers()
    {
        var provider = new Provider();
        using var scheduler = new PollingCoordinator([new(provider)]);
        var publication = await scheduler.PollOnceAsync();
        var first = Assert.IsType<PollSnapshot>(scheduler.SnapshotIfNewerThan(0));
        var original = Assert.Single(first.Statuses);
        Assert.NotSame(publication.Statuses, first.Statuses);
        Assert.NotSame(publication.Statuses[0], original);
        Assert.NotSame(publication.Statuses[0].UiParams, original.UiParams);
        Assert.IsAssignableFrom<IDictionary<string, object?>>(original.UiParams)["number"] = 999;
        Assert.IsAssignableFrom<IList<DeviceStatus>>(first.Statuses)[0] = original with { Key = "outside" };
        Assert.IsAssignableFrom<ISet<string>>(first.FreshKeys).Add("outside");
        Assert.IsAssignableFrom<IDictionary<string, string>>(first.Errors)["outside"] = "Poison";
        Assert.IsAssignableFrom<IDictionary<string, string>>(first.Aliases)["legacy"] = "outside";
        var second = Assert.IsType<PollSnapshot>(scheduler.SnapshotIfNewerThan(0));
        var kept = Assert.Single(second.Statuses);
        Assert.Equal("device", kept.Key);
        Assert.Equal(1, kept.UiParams["number"]);
        Assert.Equal("device", Assert.Single(second.FreshKeys));
        Assert.Empty(second.Errors);
        Assert.Equal("device", second.Aliases["legacy"]);
        Assert.NotSame(first.Statuses, second.Statuses);
        Assert.NotSame(first.Errors, second.Errors);
        Assert.NotSame(first.FreshKeys, second.FreshKeys);
        Assert.NotSame(first.Aliases, second.Aliases);
        Assert.Equal(1, publication.Statuses[0].UiParams["number"]);
    }

    [Fact]
    public async Task ReorderedPublicationUsesNewerCurrentStateButWaitsForItsOwnFreshAliasEdge()
    {
        var provider = new Provider();
        using var scheduler = new PollingCoordinator([new(provider)]);
        var delayed = await scheduler.PollOnceAsync();
        provider.Value = new("new-device", "New reading", 40);
        provider.Aliases.Clear(); provider.Aliases["legacy"] = "new-device";
        var current = await scheduler.PollOnceAsync(force: true);
        var buffer = new PollPublicationBuffer();
        var newer = Assert.IsType<PollSnapshot>(scheduler.SnapshotIfNewerThan(delayed.Revision));
        Assert.Equal(current.Revision, newer.Revision);
        Assert.True(buffer.Add(delayed, newer));
        var first = Assert.IsType<PollSnapshot>(buffer.Take());
        Assert.Equal(current.Revision, first.Revision);
        Assert.Equal("new-device", Assert.Single(first.Statuses).Key);
        Assert.Empty(first.FreshKeys);
        Assert.Empty(first.Aliases);
        Assert.Null(scheduler.SnapshotIfNewerThan(current.Revision));
        Assert.True(buffer.Add(current, scheduler.SnapshotIfNewerThan(current.Revision) ?? current));
        var delivered = Assert.IsType<PollSnapshot>(buffer.Take());
        Assert.Equal("new-device", Assert.Single(delivered.FreshKeys));
        Assert.Equal("new-device", delivered.Aliases["legacy"]);
        Assert.True(buffer.Add(delayed, scheduler.SnapshotIfNewerThan(delayed.Revision) ?? delayed));
        var repeated = Assert.IsType<PollSnapshot>(buffer.Take());
        Assert.Equal(current.Revision, repeated.Revision);
        Assert.Empty(repeated.FreshKeys);
        Assert.Empty(repeated.Aliases);
        Assert.Equal("new-device", Assert.Single(repeated.Statuses).Key);
    }
}
