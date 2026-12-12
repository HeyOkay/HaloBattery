using HaloBattery.Settings;

namespace HaloBattery.Tests;

public sealed class ScrollDragCaptureGuardTests
{
    private sealed record Owner(string Name);

    [Fact]
    public void ForeignPointerCannotQueueAnEndForTheCapturedThumb()
    {
        var guard = new ScrollDragCaptureGuard<Owner>();
        var thumb = new Owner("thumb");
        guard.Begin(7, thumb);

        Assert.False(guard.TryQueueEnd(8, out _));
        Assert.Equal((uint?)7, guard.Pointer);
        Assert.Same(thumb, guard.Owner);
        Assert.True(guard.TryQueueEnd(7, out var end));
        Assert.True(guard.CanEnd(end, ownerIsDragging: false));
    }

    [Fact]
    public void ForeignCaptureOwnerCannotConsumeTheCurrentPendingEnd()
    {
        var guard = new ScrollDragCaptureGuard<Owner>();
        var thumb = new Owner("thumb");
        guard.Begin(7, thumb);
        Assert.True(guard.TryQueueEnd(7, out var end));
        var foreign = end with { Owner = new Owner("thumb") };

        Assert.False(guard.CanEnd(foreign, ownerIsDragging: false));
        Assert.False(guard.TryQueueEnd(7, out _));
        Assert.True(guard.CanEnd(end, ownerIsDragging: false));
    }

    [Fact]
    public void CaptureLossWhileNativeOwnerStillDragsKeepsTheSessionAndAllowsARealEndLater()
    {
        var guard = new ScrollDragCaptureGuard<Owner>();
        var thumb = new Owner("thumb");
        guard.Begin(7, thumb);
        var generation = guard.Generation;
        Assert.True(guard.TryQueueEnd(7, out var captureLoss));

        Assert.False(guard.CanEnd(captureLoss, ownerIsDragging: true));
        Assert.Equal(generation, guard.Generation);
        Assert.Equal((uint?)7, guard.Pointer);
        Assert.Same(thumb, guard.Owner);
        Assert.True(guard.TryQueueEnd(7, out var completed));
        Assert.True(guard.CanEnd(completed, ownerIsDragging: false));
    }

    [Fact]
    public void LateEndCannotStopRestartedDragEvenWithTheSamePointerAndOwner()
    {
        var guard = new ScrollDragCaptureGuard<Owner>();
        var thumb = new Owner("thumb");
        guard.Begin(7, thumb);
        Assert.True(guard.TryQueueEnd(7, out var oldEnd));
        guard.Clear();
        guard.Begin(7, thumb);
        Assert.True(guard.TryQueueEnd(7, out var currentEnd));

        Assert.False(guard.CanEnd(oldEnd, ownerIsDragging: false));
        Assert.False(guard.TryQueueEnd(7, out _));
        Assert.True(guard.CanEnd(currentEnd, ownerIsDragging: false));
    }

    [Fact]
    public void PromotingTrackInputToItsActualThumbInvalidatesTheTrackEnd()
    {
        var guard = new ScrollDragCaptureGuard<Owner>();
        guard.Begin(7, null);
        Assert.True(guard.TryQueueEnd(7, out var trackEnd));
        var thumb = new Owner("thumb");

        Assert.True(guard.Begin(7, thumb));
        Assert.Same(thumb, guard.Owner);
        Assert.True(guard.Generation > trackEnd.Generation);
        Assert.True(guard.TryQueueEnd(7, out var thumbEnd));
        Assert.False(guard.CanEnd(trackEnd, ownerIsDragging: false));
        Assert.True(guard.CanEnd(thumbEnd, ownerIsDragging: false));
    }

    [Fact]
    public void DuplicateEndNotificationsAreCoalescedAndCannotReplayAConsumedTicket()
    {
        var guard = new ScrollDragCaptureGuard<Owner>();
        guard.Begin(7, new Owner("thumb"));
        Assert.True(guard.TryQueueEnd(7, out var end));
        Assert.False(guard.TryQueueEnd(7, out _));
        Assert.True(guard.CanEnd(end, ownerIsDragging: false));
        Assert.False(guard.CanEnd(end, ownerIsDragging: false));
    }

    [Fact]
    public void RepeatedBeginPreservesTheSessionAndItsPendingEnd()
    {
        var guard = new ScrollDragCaptureGuard<Owner>();
        var thumb = new Owner("thumb");
        Assert.True(guard.Begin(7, thumb));
        Assert.True(guard.TryQueueEnd(7, out var end));

        Assert.False(guard.Begin(7, thumb));
        Assert.Equal(end.Generation, guard.Generation);
        Assert.False(guard.TryQueueEnd(7, out _));
        Assert.True(guard.CanEnd(end, ownerIsDragging: false));
    }

    [Fact]
    public void EqualButDistinctNativeOwnersStartDifferentSessions()
    {
        var guard = new ScrollDragCaptureGuard<Owner>();
        var first = new Owner("thumb");
        var second = new Owner("thumb");
        Assert.Equal(first, second);
        guard.Begin(7, first);
        Assert.True(guard.TryQueueEnd(7, out var oldEnd));

        Assert.True(guard.Begin(7, second));
        Assert.Same(second, guard.Owner);
        Assert.True(guard.TryQueueEnd(7, out var currentEnd));
        Assert.False(guard.CanEnd(oldEnd, ownerIsDragging: false));
        Assert.True(guard.CanEnd(currentEnd, ownerIsDragging: false));
    }

    [Fact]
    public void SwitchingPointersInvalidatesThePreviousPendingEnd()
    {
        var guard = new ScrollDragCaptureGuard<Owner>();
        var thumb = new Owner("thumb");
        guard.Begin(7, thumb);
        Assert.True(guard.TryQueueEnd(7, out var oldEnd));
        Assert.True(guard.Begin(8, thumb));
        Assert.True(guard.TryQueueEnd(8, out var currentEnd));

        Assert.False(guard.CanEnd(oldEnd, ownerIsDragging: false));
        Assert.True(guard.CanEnd(currentEnd, ownerIsDragging: false));
    }

    [Fact]
    public void ClearInvalidatesQueuedEndsAndLeavesNoActivePointerOrOwner()
    {
        var guard = new ScrollDragCaptureGuard<Owner>();
        guard.Begin(7, new Owner("thumb"));
        Assert.True(guard.TryQueueEnd(7, out var end));
        guard.Clear();

        Assert.True(guard.Generation > end.Generation);
        Assert.Null(guard.Pointer);
        Assert.Null(guard.Owner);
        Assert.False(guard.TryQueueEnd(7, out _));
        Assert.False(guard.CanEnd(end, ownerIsDragging: false));
        var clearedGeneration = guard.Generation;
        guard.Clear();
        Assert.True(guard.Generation > clearedGeneration);
    }
}
