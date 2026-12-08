using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Scheduling;
using HaloBattery.Tray.Shell;

namespace HaloBattery.Tests;

public sealed class PollPublicationBufferTests
{
    [Fact]
    public void CoalescedAliasRetainsItsMatchingFreshEdgeAndIsDeliveredOnce()
    {
        var buffer = new PollPublicationBuffer();
        var first = Snapshot(1, "a", "a") with { Aliases = new Dictionary<string, string> { ["legacy"] = "a" } };
        var second = Snapshot(2, "b", "a", "b");
        Assert.True(buffer.Add(first, first)); Assert.False(buffer.Add(second, second));
        Assert.Equal("a", buffer.Take()!.Aliases["legacy"]);
        buffer.Add(first, second);
        Assert.Empty(buffer.Take()!.Aliases);
    }

    [Fact]
    public void CompetingProviderAliasesCannotSilentlyChooseTheLastCompletion()
    {
        var buffer = new PollPublicationBuffer();
        var first = Snapshot(1, "a", "a", "b") with { Aliases = new Dictionary<string, string> { ["legacy"] = "a" } };
        var second = Snapshot(2, "b", "a", "b") with { Aliases = new Dictionary<string, string> { ["legacy"] = "b" } };
        buffer.Add(first, first); buffer.Add(second, second);
        Assert.Empty(buffer.Take()!.Aliases);
    }

    private static PollSnapshot Snapshot(long revision, string fresh, params string[] keys) =>
        new(keys.Select(k => new DeviceStatus(k, k, 50)).ToArray(), new Dictionary<string, string>(), new HashSet<string> { fresh }, revision);
    [Fact]
    public void BlockedUiCoalescesStatesWithoutLosingIndependentFreshObservations()
    {
        var buffer = new PollPublicationBuffer();
        var first = Snapshot(1, "a", "a"); var second = Snapshot(2, "b", "a", "b");
        Assert.True(buffer.Add(first, first)); Assert.False(buffer.Add(second, second));
        var value = buffer.Take()!;
        Assert.Equal(2, value.Revision); Assert.Equal(2, value.Statuses.Count);
        Assert.True(value.FreshKeys.SetEquals(new[] { "a", "b" }));
        Assert.Null(buffer.Take());
        Assert.True(buffer.Add(second, second)); Assert.Empty(buffer.Take()!.FreshKeys);
    }
    [Fact]
    public void ReorderedObserverDoesNotRollStateBackAndRemovedKeysDoNotAccumulate()
    {
        var buffer = new PollPublicationBuffer();
        var old = Snapshot(1, "a", "a"); var current = Snapshot(3, "b", "a", "b");
        Assert.True(buffer.Add(current, current)); Assert.False(buffer.Add(old, current));
        Assert.Equal(3, buffer.Take()!.Revision);
        Assert.True(buffer.Add(old, current));
        var repeat = buffer.Take()!;
        Assert.Equal(3, repeat.Revision); Assert.Empty(repeat.FreshKeys);
        var removed = Snapshot(4, "b", "b");
        buffer.Add(old, old); buffer.Add(removed, removed);
        Assert.Equal("b", Assert.Single(buffer.Take()!.FreshKeys));
    }
    [Fact]
    public void DelayedOldObservationCannotDuplicateANewerDeliveredSampleOrRollBackState()
    {
        var buffer = new PollPublicationBuffer();
        var old = Snapshot(1, "a", "a"); var newest = Snapshot(3, "a", "a");
        buffer.Add(newest, newest); Assert.Equal("a", Assert.Single(buffer.Take()!.FreshKeys));
        buffer.Add(old, newest); Assert.Empty(buffer.Take()!.FreshKeys);
        // Even a thread preempted before taking its current snapshot cannot roll the UI back.
        buffer.Add(old, old); Assert.Equal(3, buffer.Take()!.Revision);
        var next = Snapshot(4, "a", "a"); buffer.Add(next, next);
        Assert.Equal("a", Assert.Single(buffer.Take()!.FreshKeys));
    }
    [Fact]
    public void NewerPeerStateDoesNotConsumeAnUndeliveredObservationForAnotherDevice()
    {
        var buffer = new PollPublicationBuffer();
        var first = Snapshot(1, "a", "a"); var peer = Snapshot(2, "b", "a", "b");
        buffer.Add(peer, peer); Assert.Equal("b", Assert.Single(buffer.Take()!.FreshKeys));
        buffer.Add(first, peer); Assert.Equal("a", Assert.Single(buffer.Take()!.FreshKeys));
    }
}
