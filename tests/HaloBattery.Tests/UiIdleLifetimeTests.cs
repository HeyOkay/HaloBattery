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
    [Fact]public async Task EarlyTimerWakeKeepsWaitingWithoutAnotherUiOrIpcEvent()
    {
        TimeSpan now=TimeSpan.Zero;var lifetime=new UiIdleLifetime(elapsed:()=>now);
        var ticket=lifetime.Refresh()!.Value;int wakes=0;
        now=TimeSpan.FromTicks(1234);
        bool due=await lifetime.WaitForDeadlineAsync(ticket,CancellationToken.None,(delay,_)=>
        {
            Assert.True(delay>=TimeSpan.FromMilliseconds(1));
            Assert.Equal(Math.Ceiling(delay.TotalMilliseconds),delay.TotalMilliseconds);
            now=++wakes==1?ticket.DueAt-TimeSpan.FromTicks(1):ticket.DueAt;
            return Task.CompletedTask;
        });
        Assert.True(due);Assert.Equal(2,wakes);Assert.True(lifetime.TryBeginShutdown(ticket));
    }
    [Fact]public async Task ReopenDuringEarlyWakeInvalidatesTheWaitingTicket()
    {
        TimeSpan now=TimeSpan.Zero;var lifetime=new UiIdleLifetime(elapsed:()=>now);
        var old=lifetime.Refresh()!.Value;int wakes=0;
        Assert.False(await lifetime.WaitForDeadlineAsync(old,CancellationToken.None,(_,_)=>
        {
            wakes++;now=old.DueAt-TimeSpan.FromTicks(1);lifetime.SetVisibleSurfaces(1);
            return Task.CompletedTask;
        }));
        Assert.Equal(1,wakes);Assert.False(lifetime.TryBeginShutdown(old));
        lifetime.SetVisibleSurfaces(0);Assert.Equal(now+TimeSpan.FromSeconds(45),lifetime.Refresh()!.Value.DueAt);
    }
    [Fact]public async Task CancellationDuringEarlyWakeDoesNotAdmitShutdown()
    {
        TimeSpan now=TimeSpan.Zero;var lifetime=new UiIdleLifetime(elapsed:()=>now);
        var ticket=lifetime.Refresh()!.Value;using var cancel=new CancellationTokenSource();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>lifetime.WaitForDeadlineAsync(ticket,cancel.Token,(_,_)=>
        {
            now=ticket.DueAt-TimeSpan.FromTicks(1);cancel.Cancel();return Task.CompletedTask;
        }));
        Assert.False(lifetime.TryBeginShutdown(ticket));
    }
    [Fact]public void FailedCleanupCanAcceptWorkAndArmAFreshShutdownDeadline()
    {
        TimeSpan now=TimeSpan.Zero;var lifetime=new UiIdleLifetime(elapsed:()=>now);
        var first=lifetime.Refresh()!.Value;now=first.DueAt;Assert.True(lifetime.TryBeginShutdown(first));
        lifetime.ResumeAfterFailedShutdown();using(var save=lifetime.BeginDurableWork())Assert.Null(lifetime.Refresh());
        var retry=lifetime.Refresh()!.Value;Assert.NotEqual(first,retry);
        Assert.Equal(now+TimeSpan.FromSeconds(45),retry.DueAt);
        Assert.False(lifetime.TryBeginShutdown(first));now=retry.DueAt;Assert.True(lifetime.TryBeginShutdown(retry));
    }
}
