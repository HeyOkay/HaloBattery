using HaloBattery.Settings;

namespace HaloBattery.Tests;

public sealed class TrayDayDismissalTests
{
    [Fact]
    public async Task CompletedHideReleasesAllWaitersWithTrue()
    {
        var gate = new TrayDayDismissal();
        var lease = gate.BeginDismissal();
        var waiting = gate.Pending;
        Assert.Same(waiting, gate.Pending);
        Assert.False(waiting.IsCompleted);
        Assert.True(gate.Complete(lease, true));
        Assert.True(await waiting);
        Assert.True(await lease.Completion.Task);
    }

    [Fact]
    public async Task ForcedRetirementReleasesPendingSuccessorWithFalse()
    {
        var gate = new TrayDayDismissal();
        var lease = gate.BeginDismissal();
        gate.Retire();
        Assert.False(await lease.Completion.Task);
        Assert.False(gate.Complete(lease, true));
        Assert.False(await gate.Pending);
    }

    [Fact]
    public async Task NewPresentationCancelsOldDismissalAndInvalidatesItsRevealWork()
    {
        var gate = new TrayDayDismissal();
        gate.BeginPresentation();
        int firstPresentation = gate.Generation;
        var lease = gate.BeginDismissal();
        gate.BeginPresentation();
        Assert.False(gate.IsCurrent(firstPresentation));
        Assert.False(gate.IsCurrent(lease.Generation));
        Assert.True(gate.IsCurrent(gate.Generation));
        Assert.False(await lease.Completion.Task);
    }

    [Fact]
    public async Task LateOldCompletionCannotCompleteNewDismissal()
    {
        var gate = new TrayDayDismissal();
        var old = gate.BeginDismissal();
        var current = gate.BeginDismissal();
        Assert.False(gate.Complete(old, true));
        Assert.False(await old.Completion.Task);
        Assert.False(current.Completion.Task.IsCompleted);
        Assert.Same(current.Completion.Task, gate.Pending);
        Assert.True(gate.Complete(current, true));
        Assert.True(await current.Completion.Task);
    }

    [Fact]
    public async Task CancelledAnimationDoesNotReportSuccessfulHide()
    {
        var gate = new TrayDayDismissal();
        var lease = gate.BeginDismissal();
        Assert.True(gate.Complete(lease, false));
        Assert.False(await lease.Completion.Task);
        Assert.False(gate.Complete(lease, true));
        Assert.False(await lease.Completion.Task);
    }

    [Fact]
    public async Task RepeatedRetirementDoesNotChangeCompletedOutcome()
    {
        var gate = new TrayDayDismissal();
        var lease = gate.BeginDismissal();
        gate.Complete(lease, true);
        gate.Retire();
        gate.Retire();
        Assert.True(await lease.Completion.Task);
        Assert.False(gate.IsCurrent(lease.Generation));
    }
}
