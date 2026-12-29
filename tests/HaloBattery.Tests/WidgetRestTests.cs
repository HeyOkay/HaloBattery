using HaloBattery.Core.Abstractions;
using HaloBattery.Host.Surfaces;

namespace HaloBattery.Tests;

// #955 review: what the taskbar widget does while its auto-hide bar is parked
// off screen (the widget rests) and on the reveal after it.
public sealed class WidgetRestTests
{
    private static readonly DeviceStatus Mouse = new("mouse", "Mouse", 65);
    private static readonly DeviceStatus Keys = new("keys", "Keyboard", 12);
    private static readonly DeviceStatus Pad = new("pad", "Gamepad", 80);
    private static readonly DeviceStatus Phone = new("phone", "Phone", 40);

    // A One Ring arrival preview, the bar parks, a poll adds a device (applied
    // to `ordered` but never observed, as in TaskbarWidget.Refresh), and the
    // bar is revealed before the preview would have closed.
    [Fact]
    public void ADeviceAddedWhileParkedDuringAnArrivalPreviewIsDrawnFromTheNewListOnReveal()
    {
        DeviceStatus[] arrived = [Keys, Mouse], parked = [Keys, Pad, Mouse];
        var motion = new WidgetMotion();
        var unrested = new WidgetMotion();
        foreach (var m in new[] { motion, unrested })
        {
            Assert.True(m.ObserveDevices(0, [Mouse], arrived, 2, false, true));
            m.Update(300, false, false, false, true, 2);
        }
        Assert.Equal([Mouse.Key, Keys.Key], motion.PreviewOrder!.Select(d => d.Key));
        Assert.True(motion.Expanded);

        motion.Rest(400, 2, false);
        Assert.Null(motion.PreviewOrder);
        Assert.False(motion.Arriving);
        Assert.False(motion.Expanded);
        Assert.Equal(0, motion.Progress);

        motion.Update(900, false, false, false, true, 3);
        unrested.Update(900, false, false, false, true, 3);
        // Control: without the rest, the old two-device preview would still
        // be drawn over the three slots counted from the new list.
        Assert.Equal([Mouse.Key, Keys.Key], unrested.PreviewOrder!.Select(d => d.Key));
        Assert.Null(motion.PreviewOrder);
        var displayed = motion.PreviewOrder ?? parked; // TaskbarWidget.Frame
        Assert.Equal([Keys.Key, Pad.Key, Mouse.Key], displayed.Select(d => d.Key));
        Assert.Equal(1, motion.VisibleSlots(3));
        Assert.Equal(0, motion.Sample(1, Pad.Key).Opacity);
        Assert.False(motion.Moving);

        // The intended path still works after the reveal: the next arrival
        // gets its own preview next to the anchor.
        Assert.True(motion.ObserveDevices(1000, parked, [Keys, Pad, Phone, Mouse], 4, false, true));
        Assert.Equal([Keys.Key, Phone.Key, Pad.Key, Mouse.Key], motion.PreviewOrder!.Select(d => d.Key));
        motion.Update(1100, false, false, false, true, 4);
        Assert.True(motion.Expanded);
    }

    [Fact]
    public void ADeviceRemovedWhileParkedDuringAnArrivalPreviewLeavesNoStaleSlot()
    {
        var motion = new WidgetMotion();
        var unrested = new WidgetMotion();
        foreach (var m in new[] { motion, unrested })
        {
            m.ObserveDevices(0, [Mouse], [Keys, Mouse], 2, false, true);
            m.Update(300, false, false, false, true, 2);
        }
        motion.Rest(400, 2, false);

        // The keyboard is gone while the bar is parked: one device left.
        motion.Update(900, false, false, false, true, 1);
        unrested.Update(900, false, false, false, true, 1);
        Assert.Equal(2, unrested.PreviewOrder!.Length);
        Assert.Null(motion.PreviewOrder);
        Assert.Equal(0, motion.Progress);
        Assert.False(motion.Moving);
    }

    // All keeps its full strip through a rest. A fade that began just before
    // the bar parked doesn't resume mid-way on the reveal.
    [Fact]
    public void AnAllStripStaysFullyDrawnThroughARestWithoutAnOldArrivalFade()
    {
        var motion = new WidgetMotion();
        Assert.True(motion.ObserveDevices(0, [Mouse], [Mouse, Keys], 2, true, true));
        motion.Update(50, false, false, false, true, 2, true);
        Assert.True(motion.Arriving);

        motion.Rest(100, 2, true);
        Assert.False(motion.Arriving);
        Assert.True(motion.Expanded);
        Assert.Equal(1, motion.Progress);

        motion.Update(150, false, false, false, true, 2, true);
        Assert.Equal(new WidgetReveal(1), motion.Sample(1, Keys.Key));
        Assert.Equal(2, motion.VisibleSlots(2));
    }

    // #955 review (QA snapshot): two devices laid out, the bar parks, one is
    // removed. The parked branch applies the one-device list at once, but
    // `count` stays 2 until the reveal lays the strip out again. The
    // snapshot's per-slot opacities must report the two laid-out slots, the
    // second one empty, instead of indexing past the shorter list.
    [Fact]
    public void ASnapshotWhileParkedAfterATwoToOneRemovalReportsTheLaidOutSlots()
    {
        DeviceStatus[] both = [Keys, Mouse], left = [Mouse];
        var motion = new WidgetMotion();
        motion.Update(0, true, true, false, false, 2); // hovered open
        Assert.Equal([1f, 1f], WidgetSlots.Opacities(motion, both, 2));

        motion.Rest(100, 2, false); // TaskbarWidget.Refresh, parked: count is still 2
        Assert.Equal([1f, 0f], WidgetSlots.Opacities(motion, left, 2));
        Assert.Same(Mouse, WidgetSlots.At(left, 0));
        Assert.Null(WidgetSlots.At(left, 1));

        // The reveal lays out one slot for the one device left.
        motion.Update(200, false, false, false, true, 1);
        Assert.Equal([1f], WidgetSlots.Opacities(motion, left, 1));
    }

    // All keeps its full strip through the rest, so the stale second slot is
    // still reported drawn (the parked frame on screen); the list is not read
    // past its end. An empty list keeps its one idle slot.
    [Fact]
    public void ASnapshotOfAParkedAllStripAfterARemovalOrOfAnEmptyListReadsNoMissingDevice()
    {
        var motion = new WidgetMotion();
        motion.Update(0, false, false, false, true, 2, true);
        motion.Rest(100, 2, true);
        Assert.Equal([1f, 1f], WidgetSlots.Opacities(motion, [Keys], 2));
        Assert.Equal([1f], WidgetSlots.Opacities(motion, [], 1));
        Assert.Null(WidgetSlots.At([], 0));
    }

    // The intended path: each slot is sampled with the key of the device drawn
    // there, so an arrival fade still shows, also at the slot a drag moved it to.
    [Fact]
    public void TheSnapshotStillReportsAnArrivalFadeAtTheSlotTheDeviceIsDrawnIn()
    {
        var motion = new WidgetMotion();
        Assert.True(motion.ObserveDevices(0, [Mouse], [Mouse, Keys], 2, true, true));
        motion.Update(30, false, false, false, true, 2, true);
        var fading = WidgetSlots.Opacities(motion, [Mouse, Keys], 2);
        Assert.Equal(1f, fading[0]);
        Assert.InRange(fading[1], .01f, .99f);

        var drag = new WidgetDrag(1, 0);
        Assert.True(drag.Move(-40, 0, 4));
        var dragged = WidgetSlots.Opacities(motion, [Mouse, Keys], 2, drag);
        Assert.InRange(dragged[0], .01f, .99f);
        Assert.Equal(1f, dragged[1]);
    }

    // The snapshot's VisualSlots read the same way: a reorder that saw two
    // keys, then a one-device list with the old count. A drag maps a slot to
    // its source the same way, and a source past the list reads as empty.
    [Fact]
    public void VisualSlotsAndDragSourcesPastAShorterListFallBackToTheSlot()
    {
        var reorder = new WidgetReorderMotion();
        reorder.Update(0, [Keys, Mouse], 2, 40, null);
        Assert.Equal(1f, WidgetSlots.Visual(1, [Keys, Mouse], 2, 40, reorder, null));
        Assert.Equal(0f, WidgetSlots.Visual(0, [Keys], 2, 40, reorder, null));
        Assert.Equal(1f, WidgetSlots.Visual(1, [Keys], 2, 40, reorder, null));

        var drag = new WidgetDrag(0, 0);
        Assert.True(drag.Move(20, 1, 4));
        Assert.Same(Keys, WidgetSlots.At([Keys, Mouse], 1, drag));
        Assert.Same(Mouse, WidgetSlots.At([Keys, Mouse], 0, drag));
        Assert.Null(WidgetSlots.At([Keys], 0, drag));
        Assert.Equal(.5f, WidgetSlots.Visual(1, [Keys, Mouse], 2, 40, null, drag));
    }

    private sealed class OneShot(Action callback) : NativeAnimationClock.IOneShot
    {
        internal bool Disposed;
        public void Arm(TimeSpan delay) { }
        internal void Signal() => callback();
        public void Dispose() => Disposed = true;
    }

    private sealed class Rig : IDisposable
    {
        internal readonly Queue<Action> Posted = [];
        internal readonly List<OneShot> Timers = [];
        internal double Now;
        internal bool Shown = true, ExplorerForeground;
        internal int Stacked, Frames;
        internal readonly WidgetClocks Clocks;

        internal Rig() => Clocks = new(Posted.Enqueue, () => Frames++,
            () => { Stacked++; return Shown; }, () => ExplorerForeground, () => Now,
            callback => { var timer = new OneShot(callback); Timers.Add(timer); return timer; });

        // Every armed wait fires once; the UI thread runs what they posted.
        internal void Tick()
        {
            foreach (var timer in Timers.Where(t => !t.Disposed).ToList()) timer.Signal();
            while (Posted.TryDequeue(out var action)) action();
        }

        public void Dispose() => Clocks.Dispose();
    }

    private static double Hz() => 60;

    // The follow itself is unchanged: 200 ms after a focus change, longer
    // while the taskbar stays foreground, and never for a hidden widget.
    [Fact]
    public void TheStackingFollowLastsTwoHundredMillisecondsUnlessTheTaskbarStaysForeground()
    {
        using var rig = new Rig();
        rig.Clocks.Focus(Hz);
        Assert.True(rig.Clocks.Stacking);
        Assert.Equal(1, rig.Stacked);
        rig.Now = 199;
        rig.Tick();
        Assert.True(rig.Clocks.Stacking);
        Assert.Equal(2, rig.Stacked);
        rig.Now = 200;
        rig.Tick();
        Assert.False(rig.Clocks.Stacking);

        rig.ExplorerForeground = true;
        rig.Clocks.Focus(Hz);
        rig.Now = 5000;
        rig.Tick();
        Assert.True(rig.Clocks.Stacking);
        rig.ExplorerForeground = false;
        rig.Tick();
        Assert.False(rig.Clocks.Stacking);

        rig.Clocks.Focus(Hz);
        rig.Shown = false;
        rig.Tick();
        Assert.False(rig.Clocks.Stacking);
    }

    // The reviewer's case: Explorer stays foreground, so the follow would
    // rearm on every refresh. Resting stops both clocks, and a focus change
    // while parked starts neither (it doesn't even read the refresh rate).
    [Fact]
    public void RestingStopsBothClocksAndAFocusChangeWhileParkedStartsNone()
    {
        using var rig = new Rig { ExplorerForeground = true };
        rig.Clocks.Focus(Hz);
        rig.Clocks.Animation.Begin(60);
        rig.Clocks.Animation.ScheduleNext();
        rig.Now = 1000;
        rig.Tick();
        Assert.True(rig.Clocks.Stacking);
        Assert.Equal(1, rig.Frames);

        rig.Clocks.Rest();
        Assert.True(rig.Clocks.Resting);
        Assert.False(rig.Clocks.Stacking);
        Assert.False(rig.Clocks.Animation.IsActive);
        int stacked = rig.Stacked;

        rig.Clocks.Focus(() => throw new InvalidOperationException("No refresh-rate query while parked."));
        rig.Now = 2000;
        rig.Tick();
        Assert.False(rig.Clocks.Stacking);
        Assert.False(rig.Clocks.Animation.IsActive);
        Assert.Equal(stacked, rig.Stacked);
        Assert.Equal(1, rig.Frames);
    }

    [Fact]
    public void ARevealResumesTheStackingFollowARestCutShort()
    {
        using var rig = new Rig();
        rig.Clocks.Focus(Hz);
        rig.Clocks.Rest();
        Assert.False(rig.Clocks.Stacking);

        Assert.True(rig.Clocks.Wake());
        Assert.False(rig.Clocks.Resting);
        rig.Clocks.Focus(Hz); // TaskbarWidget.Refresh, once the bar is drawn
        Assert.True(rig.Clocks.Stacking);
        Assert.False(rig.Clocks.Wake());
    }

    [Fact]
    public void AFocusChangeWhileParkedIsFollowedOnReveal()
    {
        using var rig = new Rig();
        rig.Clocks.Rest();
        rig.Clocks.Focus(Hz);
        Assert.False(rig.Clocks.Stacking);
        Assert.True(rig.Clocks.Wake());
    }

    [Fact]
    public void ARevealWithNothingOwedFollowsNothing()
    {
        using var rig = new Rig();
        Assert.False(rig.Clocks.Wake());
        rig.Clocks.Rest();
        Assert.False(rig.Clocks.Wake());
        // Owed once, then consumed: a later rest owes nothing.
        rig.Clocks.Rest();
        rig.Clocks.Focus(Hz);
        Assert.True(rig.Clocks.Wake());
        rig.Clocks.Rest();
        Assert.False(rig.Clocks.Wake());
    }

    // TaskbarWidget needs Explorer's taskbar, so guard its wiring to the
    // helpers tested above (the NativeSurfaceCursorTests precedent).
    [Fact]
    public void TheWidgetWiresTheRestAndRevealThroughTheTestedHelpers()
    {
        string source = File.ReadAllText(Path.Combine(FindRoot(), "src", "HaloBattery.Host", "Surfaces", "TaskbarWidget.cs"))
            .Replace("\r\n", "\n");
        string Block(string start, string end = "return;")
        {
            int at = source.IndexOf(start, StringComparison.Ordinal);
            Assert.True(at >= 0, start);
            int stop = source.IndexOf(end, at, StringComparison.Ordinal);
            Assert.True(stop > at, end);
            return source[at..stop];
        }
        string rest = Block("if (plan == WidgetPlan.Rest)");
        Assert.Contains("clocks.Rest();", rest);
        Assert.Contains("motion.Rest(now, count, showAll);", rest);
        Assert.Contains("devices = ordered;", rest);
        Assert.Contains("motion.Rest(now, count, showAll);", Block("if (bar.Right < layout.Pitch)"));
        int wake = source.IndexOf("bool restack = clocks.Wake();", StringComparison.Ordinal);
        Assert.True(wake > source.IndexOf("if (plan == WidgetPlan.Rest)", StringComparison.Ordinal));
        Assert.Contains("if (restack)\n            clocks.Focus(", source);
        Assert.Contains("clocks.Focus(() => NativeAnimationClock.RefreshRateAt",
            Block("private void OnFocusChange()", "private bool StackChild()"));
        Assert.Contains("if (window == 0 || clocks.Resting ||", source);
        Assert.Contains("[\"Resting\"] = clocks.Resting", source);
        Assert.Contains("[\"AnimationClock\"] = clocks.Animation.IsActive", source);
        Assert.Contains("[\"StackingClock\"] = clocks.Stacking", source);
    }

    // The slot reads that can run between a parked (or hidden) refresh and the
    // next layout use the bounds-safe helpers tested above.
    [Fact]
    public void TheWidgetReadsSlotsThroughTheBoundsSafeHelpers()
    {
        string source = File.ReadAllText(Path.Combine(FindRoot(), "src", "HaloBattery.Host", "Surfaces", "TaskbarWidget.cs"))
            .Replace("\r\n", "\n");
        Assert.Contains("[\"Opacities\"] = new JsonArray(WidgetSlots.Opacities(motion, devices, count, drag)", source);
        Assert.Contains("private DeviceStatus? DeviceAt(int slot) => WidgetSlots.At(devices, slot, drag);", source);
        Assert.Contains("private float VisualSlot(int slot) => WidgetSlots.Visual(slot, devices, count, grid.Pitch, reorder, drag);", source);
        Assert.Contains("DeviceAt(hover)?.Key != key", source);
        Assert.DoesNotContain("devices[hover].Key", source);
        Assert.DoesNotContain("devices[drag", source);
        int narrow = source.IndexOf("if (bar.Right < layout.Pitch)", StringComparison.Ordinal);
        Assert.True(narrow >= 0);
        Assert.Contains("reorder = null;", source[narrow..source.IndexOf("return;", narrow, StringComparison.Ordinal)]);
    }

    private static string FindRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
            if (File.Exists(Path.Combine(dir.FullName, "HaloBattery.sln"))) return dir.FullName;
        return ProviderContractTests.FindRepository();
    }
}
