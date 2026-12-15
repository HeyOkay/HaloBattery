using HaloBattery.Core.Abstractions;
using HaloBattery.Host.Surfaces;

namespace HaloBattery.Tests;

public sealed class WidgetArrivalTests
{
    private static readonly DeviceStatus Mouse = new("mouse", "Mouse", 65);
    private static readonly DeviceStatus Keys = new("keys", "Keyboard", 12);
    private static readonly DeviceStatus Pad = new("pad", "Gamepad", 80);

    [Fact]
    public void ReconnectedGlyphUsesTheSelectedEffectInAnAlreadyVisibleSlot()
    {
        foreach (var effect in Enum.GetValues<WidgetAnimation>())
        {
            var hover = new WidgetMotion { Animation = effect };
            hover.Update(0, true, true, false, true, 2);
            var all = new WidgetMotion { Animation = effect };
            Assert.True(all.ObserveDevices(0, [Mouse, Keys with { Online = false }], [Keys, Mouse], 2, true, true));
            foreach (int ms in new[] { 0, 40, 115, 180, 230 })
            {
                hover.Update(ms, true, true, false, true, 2);
                all.Update(ms, false, false, false, true, 2, true);
                Assert.Equal(hover.Sample(1), all.Sample(0, Keys.Key));
                Assert.Equal(new WidgetReveal(1), all.Sample(1, Mouse.Key));
            }
            Assert.False(all.Moving);
            all.Update(5000, false, false, false, true, 2, true);
            Assert.Equal(2, all.VisibleSlots(2));
        }
    }

    [Fact]
    public void LowerChargeArrivalBecomesTheAnchorAndNormalPollsDoNotExtendThePreview()
    {
        var motion = new WidgetMotion();
        var next = WidgetLayout.Order([Mouse, Keys]);
        Assert.Equal(Keys.Key, next[0].Key);
        Assert.True(motion.ObserveDevices(0, [Mouse], next, 2, false, true));
        void Tick(int ms) => motion.Update(ms, false, false, false, true, 2);
        Tick(0);
        Assert.Equal([Mouse.Key, Keys.Key], motion.PreviewOrder!.Select(d => d.Key));
        Assert.Equal(1, motion.Sample(0, Mouse.Key).Opacity);
        Assert.Equal(0, motion.Sample(1, Keys.Key).Opacity);
        Tick(230);
        Assert.Equal(2, motion.VisibleSlots(2));
        Assert.False(motion.Moving);
        Assert.False(motion.ObserveDevices(1600, motion.PreviewOrder!, [Keys with { Level = 13 }, Mouse], 2, false, true));
        Assert.Equal(13, motion.PreviewOrder![1].Level);
        Tick(230 + WidgetMotion.PreviewMs - WidgetMotion.CloseDelay);
        Tick(230 + WidgetMotion.PreviewMs - 1);
        Assert.True(motion.Expanded);
        Tick(230 + WidgetMotion.PreviewMs);
        Assert.False(motion.Expanded);
        Tick(2600);
        Assert.Null(motion.PreviewOrder);
        Assert.Equal(1, motion.VisibleSlots(2));
        Assert.Equal(new WidgetReveal(1), motion.Sample(0, Keys.Key));
        Assert.False(motion.Moving);
        Assert.False(motion.ObserveDevices(2700, next, [Mouse, Keys with { Level = 70 }], 2, false, true));
        Tick(2800);
        Assert.False(motion.Expanded);
    }

    [Fact]
    public void LastRankedArrivalShowsBesideAnchorUntilHoverRevealsTheRest()
    {
        var motion = new WidgetMotion();
        var phone = new DeviceStatus("phone", "Phone", 48);
        var sorted = WidgetLayout.Order([Keys, Mouse, Pad, phone]);
        Assert.True(motion.ObserveDevices(0, [Keys, phone, Mouse], sorted, 4, false, true));
        motion.Update(0, false, false, false, true, 4);
        motion.Update(500, false, false, false, true, 4);
        Assert.Equal([Keys.Key, Pad.Key, phone.Key, Mouse.Key], motion.PreviewOrder!.Select(d => d.Key));
        Assert.Equal([Keys.Key, phone.Key, Mouse.Key, Pad.Key], sorted.Select(d => d.Key));
        Assert.Equal(2, motion.VisibleSlots(4));
        Assert.Equal(0, WidgetSurface.MaskOpacity(110, 40, 4, 20, 0, motion));
        motion.Update(700, true, true, false, true, 4);
        Assert.Equal(2, motion.VisibleSlots(4));
        Assert.True(motion.Moving);
        motion.Update(740, true, true, false, true, 4);
        Assert.InRange(motion.Sample(2).Opacity, .01f, .99f);
        Assert.Equal(0, motion.Sample(3).Opacity);
        motion.Update(1100, true, true, false, true, 4);
        Assert.Equal(4, motion.VisibleSlots(4));
        Assert.False(motion.Moving);
        Assert.Equal(Pad.Key, motion.PreviewOrder![1].Key);
        motion.Update(1150, false, false, false, true, 4);
        motion.Update(1450, false, false, false, true, 4);
        motion.Update(1800, false, false, false, true, 4);
        Assert.Null(motion.PreviewOrder);
        Assert.Equal(1, motion.VisibleSlots(4));
    }

    [Fact]
    public void DisconnectDuringPreviewDoesNotRevealAnUnrelatedDevice()
    {
        var motion = new WidgetMotion();
        motion.ObserveDevices(0, [Keys, Mouse], [Keys, Mouse, Pad], 3, false, true);
        motion.Update(0, false, false, false, true, 3);
        motion.Update(500, false, false, false, true, 3);
        Assert.False(motion.ObserveDevices(550, motion.PreviewOrder!, [Keys, Mouse], 2, false, true));
        motion.Update(600, false, false, false, true, 2);
        Assert.Null(motion.PreviewOrder);
        Assert.Equal(1, motion.VisibleSlots(2));
    }

    [Fact]
    public void BatchIsStaggeredAndTracksDeviceKeysDuringReordering()
    {
        var motion = new WidgetMotion();
        motion.ObserveDevices(0, [Mouse], [Mouse, Keys, Pad], 3, true, true);
        motion.Update(45, false, false, false, true, 3, true);
        var partial = motion.Sample(1, Keys.Key);
        Assert.InRange(partial.Opacity, .01f, .99f);
        Assert.Equal(0, motion.Sample(2, Pad.Key).Opacity);
        Assert.False(motion.ObserveDevices(45, [Mouse, Keys, Pad], [Keys, Pad, Mouse], 3, true, true));
        Assert.Equal(partial, motion.Sample(0, Keys.Key));
        motion.Update(115, false, false, false, true, 3, true);
        Assert.True(motion.Sample(1, Pad.Key).Opacity > 0);
        Assert.False(motion.ObserveDevices(120, [Keys, Pad, Mouse], [Mouse], 1, true, true));
        Assert.False(motion.Arriving);
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void AnotherConnectionExtendsThePreviewAndInteractionKeepsItOpen(bool hover, bool pinned)
    {
        var motion = new WidgetMotion();
        motion.ObserveDevices(0, [Mouse], [Keys, Mouse], 2, false, true);
        motion.Update(0, false, false, false, true, 2);
        motion.Update(500, false, false, false, true, 2);
        motion.ObserveDevices(1800, motion.PreviewOrder!, [Keys, Mouse, Pad], 3, false, true);
        Assert.Equal([Mouse.Key, Pad.Key, Keys.Key], motion.PreviewOrder!.Select(d => d.Key));
        motion.Update(1800, false, false, false, true, 3);
        Assert.Equal(0, motion.Sample(2, Pad.Key).Opacity);
        motion.Update(2700, false, false, false, true, 3);
        motion.Update(3200, false, false, false, true, 3);
        Assert.True(motion.Expanded);
        Assert.Equal(2, motion.VisibleSlots(3));
        motion.Update(5000, hover, hover, pinned, true, 3);
        motion.Update(6000, hover, hover, pinned, true, 3);
        Assert.True(motion.Expanded);
        Assert.Equal(hover ? 3 : 2, motion.VisibleSlots(3));
        motion.Update(6100, false, false, false, true, 3);
        motion.Update(6400, false, false, false, true, 3);
        Assert.False(motion.Expanded);
    }

    [Fact]
    public void ReducedMotionShowsThePreviewWithoutInterpolatingAndSingleDevicesStayVisible()
    {
        var motion = new WidgetMotion();
        motion.ObserveDevices(0, [], [Mouse], 1, false, true);
        motion.Update(0, false, false, false, true, 1);
        Assert.True(motion.Arriving);
        Assert.False(motion.Expanded);
        motion.Update(500, false, false, false, true, 1);
        Assert.False(motion.Moving);
        Assert.Equal(1, motion.Sample(0, Mouse.Key).Opacity);
        motion.ObserveDevices(1000, [Mouse], [Mouse, Pad], 2, false, false);
        motion.Update(1000, false, false, false, false, 2);
        Assert.False(motion.Moving);
        Assert.Equal(1, motion.Sample(1, Pad.Key).Opacity);
        motion.Update(1000 + WidgetMotion.PreviewMs, false, false, false, false, 2);
        Assert.Equal(0, motion.Sample(1, Pad.Key).Opacity);
        Assert.Equal(1, motion.Sample(0, Mouse.Key).Opacity);
    }
}
