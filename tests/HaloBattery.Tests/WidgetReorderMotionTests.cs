using HaloBattery.Core.Abstractions;
using HaloBattery.Host.Surfaces;

namespace HaloBattery.Tests;

public sealed class WidgetReorderMotionTests
{
    private static readonly DeviceStatus A = new("a", "Mouse", 12);
    private static readonly DeviceStatus B = new("b", "Keyboard", 32);
    private static readonly DeviceStatus C = new("c", "Headset", 68);

    [Fact]
    public void LiftedRingFollowsPointerAndNeighborsEaseIntoTheGap()
    {
        var motion = new WidgetReorderMotion();
        var drag = new WidgetDrag(0, 20);
        drag.Move(87, 2, 4);
        motion.Update(0, [A, B, C], 3, 40, drag);
        Assert.True(motion.Moving);
        Assert.Equal(0, motion.Position("a"));
        Assert.Equal(2, motion.TopSlot);
        motion.Update(20, [A, B, C], 3, 40, drag);
        Assert.InRange(motion.Position("a"), .1f, 1.67f);
        Assert.InRange(motion.Position("b"), .01f, .99f);
        Assert.InRange(motion.Position("c"), 1.01f, 1.99f);
        motion.Update(70, [A, B, C], 3, 40, drag);
        Assert.Equal(67f / 40, motion.Position("a"));
        float previous = motion.Position("b");

        // A release between centers commits the new order immediately.
        motion.Update(70, [B, C, A], 3, 40, null);
        Assert.Equal(67f / 40, motion.Position("a"));
        Assert.Equal(previous, motion.Position("b"));
        motion.Update(100, [B, C, A], 3, 40, null);
        Assert.InRange(motion.Position("a"), 1.68f, 1.99f);
        motion.Update(210, [B, C, A], 3, 40, null);
        Assert.False(motion.Moving);
        Assert.Equal(2, motion.Position("a"));
        Assert.Equal(0, motion.Position("b"));
        Assert.Equal(1, motion.Position("c"));
    }

    [Fact]
    public void ReverseAndCancelContinueFromTheLastFrameWithoutOvershoot()
    {
        var motion = new WidgetReorderMotion();
        var drag = new WidgetDrag(1, 60);
        drag.Move(20, 0, 4);
        motion.Update(0, [A, B, C], 3, 40, drag);
        motion.Update(30, [A, B, C], 3, 40, drag);
        float previous = motion.Position("b");
        drag.Move(100, 2, 4);
        motion.Update(30, [A, B, C], 3, 40, drag);
        Assert.Equal(previous, motion.Position("b"));
        motion.Update(60, [A, B, C], 3, 40, drag);
        float released = motion.Position("b");
        Assert.InRange(released, 1.01f, 2);
        motion.Update(60, [A, B, C], 3, 40, null);
        Assert.Equal(released, motion.Position("b"));
        motion.Update(110, [A, B, C], 3, 40, null);
        Assert.InRange(motion.Position("b"), 1.01f, released);
        motion.Update(250, [A, B, C], 3, 40, null);
        Assert.False(motion.Moving);
        Assert.Equal(1, motion.Position("b"));
    }
}
