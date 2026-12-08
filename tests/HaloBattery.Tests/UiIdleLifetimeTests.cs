using HaloBattery.Core.Interprocess;

namespace HaloBattery.Tests;

public sealed class UiIdleLifetimeTests
{
    [Fact]public void DefaultDeadlineWaitsFull45SecondsThenAdmitsOnlyOnce()
    {
        TimeSpan now=TimeSpan.Zero;var lifetime=new UiIdleLifetime(elapsed:()=>now);
        var ticket=lifetime.Refresh()!.Value;
        now=TimeSpan.FromMilliseconds(44999);Assert.False(lifetime.TryBeginShutdown(ticket));
        now=TimeSpan.FromSeconds(45);Assert.True(lifetime.TryBeginShutdown(ticket));
        Assert.False(lifetime.TryBeginShutdown(ticket));Assert.Null(lifetime.Refresh());
    }
    [Fact]public void ReopenCancelsOldDeadlineAndGivesFullNewIntervalAfterClose()
    {
        TimeSpan now=TimeSpan.Zero;var lifetime=new UiIdleLifetime(elapsed:()=>now);
        var old=lifetime.Refresh()!.Value;now=TimeSpan.FromSeconds(44);
        lifetime.CancelDeadline();lifetime.SetVisibleSurfaces(1);
        now=TimeSpan.FromSeconds(60);Assert.False(lifetime.TryBeginShutdown(old));Assert.Null(lifetime.Refresh());
        lifetime.SetVisibleSurfaces(0);var next=lifetime.Refresh()!.Value;
        Assert.Equal(TimeSpan.FromSeconds(105),next.DueAt);
        now=TimeSpan.FromSeconds(104);Assert.False(lifetime.TryBeginShutdown(next));
        now=TimeSpan.FromSeconds(105);Assert.True(lifetime.TryBeginShutdown(next));
    }
    [Fact]public void PendingApplyKeepsUiAliveAndIdleStartsOnlyAfterAcknowledgement()
    {
        TimeSpan now=TimeSpan.Zero;var lifetime=new UiIdleLifetime(elapsed:()=>now);
        var old=lifetime.Refresh()!.Value;using(var apply=lifetime.BeginDurableWork())
        {
            now=TimeSpan.FromMinutes(2);Assert.Null(lifetime.Refresh());Assert.False(lifetime.TryBeginShutdown(old));
        }
        var next=lifetime.Refresh()!.Value;Assert.Equal(TimeSpan.FromSeconds(165),next.DueAt);
        now=next.DueAt;Assert.True(lifetime.TryBeginShutdown(next));
    }
    [Fact]public void NestedDurableWritesMustAllDrainAndLeaseDisposeIsIdempotent()
    {
        var lifetime=new UiIdleLifetime();var first=lifetime.BeginDurableWork();var second=lifetime.BeginDurableWork();
        first.Dispose();first.Dispose();Assert.Null(lifetime.Refresh());
        second.Dispose();Assert.NotNull(lifetime.Refresh());
    }
    [Fact]public void SnapshotsDoNotContinuouslyExtendAnAlreadyArmedDeadline()
    {
        TimeSpan now=TimeSpan.Zero;var lifetime=new UiIdleLifetime(elapsed:()=>now);
        var original=lifetime.Refresh();
        for(int second=1;second<45;second++){now=TimeSpan.FromSeconds(second);lifetime.SetVisibleSurfaces(0);Assert.Equal(original,lifetime.Refresh());}
        now=TimeSpan.FromSeconds(45);Assert.True(lifetime.TryBeginShutdown(original!.Value));
    }
    [Fact]public void AnotherVisibleSurfacePreventsExitWhenSettingsCloses()
    {
        TimeSpan now=TimeSpan.Zero;var lifetime=new UiIdleLifetime(elapsed:()=>now);
        lifetime.SetVisibleSurfaces(2);Assert.Null(lifetime.Refresh());
        lifetime.SetVisibleSurfaces(1);now=TimeSpan.FromMinutes(1);Assert.Null(lifetime.Refresh());
        lifetime.SetVisibleSurfaces(0);Assert.Equal(TimeSpan.FromSeconds(105),lifetime.Refresh()!.Value.DueAt);
    }
    [Fact]public void CancelledCallbackCannotCloseAReusedHiddenUi()
    {
        TimeSpan now=TimeSpan.Zero;var lifetime=new UiIdleLifetime(elapsed:()=>now);
        var stale=lifetime.Refresh()!.Value;now=TimeSpan.FromSeconds(44);lifetime.CancelDeadline();
        var current=lifetime.Refresh()!.Value;now=TimeSpan.FromSeconds(50);
        Assert.False(lifetime.TryBeginShutdown(stale));Assert.False(lifetime.TryBeginShutdown(current));
    }
    [Fact]public void InvalidVisibilityAndTimeoutAreRejected()
    {
        Assert.Throws<ArgumentOutOfRangeException>(()=>new UiIdleLifetime(TimeSpan.Zero));
        Assert.Throws<ArgumentOutOfRangeException>(()=>new UiIdleLifetime().SetVisibleSurfaces(-1));
    }
}
