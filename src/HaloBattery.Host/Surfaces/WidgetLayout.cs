using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Presentation;

namespace HaloBattery.Host.Surfaces;

internal readonly record struct WidgetLayout(int Glyph, int Pitch, int Inset, int Radius, int Fade, int Height)
{
    internal int CaptionSize { get; private init; }
    internal int PillWidth => Math.Min(Pitch, Height - 2 * Inset);

    internal static WidgetLayout Measure(int dip, uint dpi, int height)
    {
        int Pixels(int value) => (int)Math.Round(value * dpi / 96d, MidpointRounding.AwayFromZero);
        int inset = Math.Min(Pixels(4), height / 12);
        int padding = Math.Min(Pixels(4), height / 10);
        int glyph = Math.Clamp(Pixels(dip), 1, height - 2 * (inset + padding));
        // Keep Standard aligned with the tray. Each 4 DIP step adds just
        // half a DIP on either side. Round the complete slot once per DPI.
        int slotDip = dip + 16 + (dip - 16) / 4;
        int pitch = Math.Max(Pixels(32), Pixels(slotDip) - (Pixels(dip) - glyph));
        // A square highlight is the upper bound. Keep any space left
        // between adjacent highlights within the shell's 4 DIP gutter.
        pitch = Math.Min(pitch, height - 2 * inset + Pixels(4));
        int caption = Math.Min(128, Math.Min(Pixels(30), Math.Min(pitch, height - 2 * inset) - Pixels(2)));
        return new(glyph, pitch, inset,
            Math.Min(Pixels(4), (height - 2 * inset) / 2), Pixels(20), height)
        {
            CaptionSize = caption >= 22 ? caption : 0
        };
    }

    // Slot zero sits beside the tray. Only One Ring follows charge changes.
    // In All mode the tray has already filtered out unwanted offline devices.
    // One Ring picks among rows drawn as live, including a paused row with a held level (#952 review).
    internal static DeviceStatus[] Order(IEnumerable<DeviceStatus> devices, IReadOnlyList<string>? order = null)
    {
        var valid = devices.Where(d => d.Level is null or >= 0 and <= 100);
        if (order is null)
            return valid.Where(DeviceLiveRow.ShownAsLive).OrderBy(d => d.Level ?? 101)
                .ThenBy(d => d.Key, StringComparer.Ordinal).ToArray();

        var positions = new Dictionary<string, int>(StringComparer.Ordinal);
        for (int i = 0; i < order.Count; i++) positions.TryAdd(order[i], i);
        return valid.OrderBy(d => positions.GetValueOrDefault(d.Key, int.MaxValue))
            .ThenBy(d => d.Key, StringComparer.Ordinal).ToArray();
    }

    internal int Hit(int fromRight, int y, int width) =>
        y >= 0 && y < Height && fromRight >= 0 && fromRight < width ? fromRight / Pitch : -1;

    internal bool Safe(int fromRight, int y, int width) =>
        fromRight >= -Radius && fromRight < width + Radius && y >= -Radius && y < Height + Radius;
}

// A drag projects a new layout without changing the saved order until release.
// The same permutation drives both the live preview and the committed keys.
internal sealed class WidgetDrag(int source, int startX)
{
    internal int Source { get; } = source;
    internal int Target { get; private set; } = source;
    internal int Offset { get; private set; }
    internal bool Active { get; private set; }

    internal bool Move(int x, int slot, int threshold)
    {
        int delta = x - startX;
        if (!Active && Math.Abs(delta) < threshold) return false;
        if (Active && Offset == delta && Target == slot) return false;
        Active = true;
        Target = slot;
        Offset = delta;
        return true;
    }

    internal int SourceAt(int slot)
    {
        if (slot == Target) return Source;
        if (slot >= Source && slot < Target) return slot + 1;
        if (slot <= Source && slot > Target) return slot - 1;
        return slot;
    }

    internal string[]? Drop(DeviceStatus[] devices, int count)
    {
        if (!Active || Source == Target) return null;
        var keys = new string[count];
        for (int i = 0; i < count; i++) keys[i] = devices[SourceAt(i)].Key;
        return keys;
    }
}

// #955 review: `count` is the slot count of the last laid-out frame. While
// the bar is parked or the widget is hidden, a poll still replaces the device
// list, and `count` only follows on the next layout (the reveal). Slot reads
// that can run in between (the QA snapshot, a click released into such a
// refresh) go through here: a slot past a shorter list reads as empty, like
// the idle slot of an empty list, instead of indexing past it.
internal static class WidgetSlots
{
    internal static DeviceStatus? At(DeviceStatus[] devices, int slot, WidgetDrag? drag = null)
    {
        int source = drag?.SourceAt(slot) ?? slot;
        return source >= 0 && source < devices.Length ? devices[source] : null;
    }

    // Per-slot opacity as Render samples it, for every laid-out slot.
    internal static float[] Opacities(WidgetMotion motion, DeviceStatus[] devices, int count, WidgetDrag? drag = null)
    {
        var opacities = new float[count];
        for (int slot = 0; slot < count; slot++)
            opacities[slot] = motion.Sample(slot, At(devices, slot, drag)?.Key).Opacity;
        return opacities;
    }

    // Where a slot's glyph is drawn while neighbours slide or a drag holds it.
    internal static float Visual(int slot, DeviceStatus[] devices, int count, int pitch,
        WidgetReorderMotion? reorder, WidgetDrag? drag)
    {
        if (reorder is not null && At(devices, slot, drag) is { } device)
            return reorder.Position(device.Key);
        if (drag is { Active: true } && slot == drag.Target)
            return Math.Clamp(drag.Source + (float)drag.Offset / pitch, 0, count - 1);
        return slot;
    }
}

// A device may move when a poll changes charge order. The open card
// follows its key, independently of the pointer's transient highlight.
internal readonly record struct WidgetPopup(string? DayKey, bool MenuOpen)
{
    internal bool Pinned => MenuOpen || DayKey is not null;
    internal bool Highlights(string? key) => !MenuOpen && DayKey is not null && DayKey == key;
}

// The tray transitions just the background brush. An interrupted transition
// starts from its current value, even if several buttons are still fading.
internal struct WidgetHighlight
{
    internal const int Duration = 83;
    private double start;
    private float from, target;
    internal float Fill { get; private set; }
    internal readonly bool Moving => Fill != target;

    internal bool Update(double now, bool over, bool pressed, bool light, bool animate)
    {
        float before = Fill;
        if (Moving)
        {
            float t = Math.Clamp((float)((now - start) / Duration), 0, 1);
            Fill = t == 1 ? target : from + (target - from) * t;
        }
        float next = !over ? 0 : light ? (pressed ? 76 : 128) : (pressed ? 10 : 15);
        if (target != next)
        {
            start = now;
            from = Fill;
            target = next;
        }
        if (!animate) Fill = target;
        return before != Fill;
    }
}

internal enum WidgetAnimation { Rise, Slide, Trace, Focus }

// Geometry is normalized to the 60 px taskbar in the motion preview.
internal readonly record struct WidgetReveal(float Opacity, float X = 0, float Y = 0,
    float Sweep = 1, float Symbol = 1, float Blur = 0);

internal sealed class WidgetMotion
{
    internal static WidgetAnimation ParseAnimation(string animation) => animation switch
    {
        "rise" => WidgetAnimation.Rise,
        "slide" => WidgetAnimation.Slide,
        "focus" => WidgetAnimation.Focus,
        _ => WidgetAnimation.Trace
    };

    internal const int CloseDelay = 300;
    private double? leave;
    internal const int FadeMs = 230, StaggerMs = 55;
    private double start, origin;
    private int duration;
    internal bool Expanded { get; private set; }
    internal double Progress { get; private set; }
    internal bool Moving => Progress != (Expanded ? 1 : 0) || Arriving || RevealingMore;
    internal bool Arriving => arrivals.Count != 0;
    internal const int PreviewMs = 2000;
    private readonly Dictionary<string, double> arrivals = new(StringComparer.Ordinal);
    private double frameTime, previewUntil;
    private double? moreSince;
    private double moreUntil;
    internal DeviceStatus[]? PreviewOrder { get; private set; }
    internal bool PairOnly => PreviewOrder is not null && moreSince is null;
    internal bool RevealingMore => frameTime < moreUntil;

    private void EndPreview()
    {
        PreviewOrder = null;
        moreSince = null;
        moreUntil = previewUntil = 0;
    }

    internal void ResetArrivals()
    {
        arrivals.Clear();
        EndPreview();
    }

    // #955 review: the widget stops drawing while its auto-hide bar is parked,
    // so it can't follow a device list that changes meanwhile. End the One
    // Ring preview and collapse the strip at once (All keeps its full strip);
    // the non-animated update also drops every arrival fade. The first frame
    // after a reveal then draws the applied list.
    internal void Rest(double now, int count, bool showAll)
    {
        EndPreview();
        Update(now, false, false, false, false, count, showAll);
    }

    // A paused row with a held level is already shown (DeviceLiveRow), so a keyboard waking from it
    // to a fresh reading is not a new arrival (#952 review).
    private static bool Live(DeviceStatus[] devices, string key)
    {
        foreach (var device in devices)
            if (DeviceLiveRow.ShownAsLive(device) && device.Key == key) return true;
        return false;
    }

    // Compare the applied snapshots, never the slot numbers. Charge changes,
    // a saved order and a poll during a drag can all move the same device.
    internal bool ObserveDevices(double now, DeviceStatus[] previous, DeviceStatus[] next,
        int count, bool showAll, bool animate)
    {
        if (showAll || count <= 1) EndPreview();
        if (Arriving)
        {
            foreach (string key in arrivals.Keys)
                if (!Live(next, key)) arrivals.Remove(key);
        }
        DeviceStatus? newcomer = null;
        int added = 0;
        for (int i = 0; i < count && i < next.Length; i++)
        {
            var device = next[i];
            if (!DeviceLiveRow.ShownAsLive(device) || Live(previous, device.Key)) continue;
            newcomer ??= device;
            if (animate) arrivals[device.Key] = now + added * StaggerMs;
            added++;
        }
        if (!showAll && count > 1 && (PreviewOrder is not null || newcomer is not null && !Expanded))
        {
            // Keep the existing anchor and the arriving device in the same slots
            // for drawing, tooltips and clicks, even if a poll reorders the list.
            var anchor = previous.Length == 0 ? next[0] : next.FirstOrDefault(d => d.Key == previous[0].Key);
            var candidate = previous.Length == 0 ? next[1]
                : moreSince.HasValue ? PreviewOrder?[1] : newcomer ?? PreviewOrder?[1];
            var other = next.FirstOrDefault(d => d.Key == candidate?.Key && DeviceLiveRow.ShownAsLive(d));
            if (anchor is null || other is null || anchor.Key == other.Key)
            {
                if (PairOnly)
                {
                    Expanded = false;
                    Progress = origin = 0;
                }
                EndPreview();
            }
            else
            {
                PreviewOrder = [anchor, other, .. next.Where(d => d.Key != anchor.Key && d.Key != other.Key)];
                if (newcomer is not null && PairOnly)
                {
                    int reveal = animate ? FadeMs + (previous.Length == 0 ? StaggerMs : 0) : 0;
                    previewUntil = now + reveal + PreviewMs - (animate ? CloseDelay : 0);
                }
            }
        }
        return added > 0;
    }

    internal void Update(double now, bool inside, bool safe, bool pinned, bool animate, int count, bool showAll = false)
    {
        frameTime = now;
        if (Arriving)
        {
            foreach (var (key, startTime) in arrivals)
                if (!animate || now >= startTime + FadeMs) arrivals.Remove(key);
        }
        if (PairOnly && inside)
        {
            // Start the remaining slots only on an explicit hover. The preview
            // pair stays put, so the button under the pointer does not change.
            moreSince = animate ? now : double.NegativeInfinity;
            if (animate && count > 2) moreUntil = now + FadeMs + (count - 3) * StaggerMs;
            previewUntil = 0;
        }
        bool open = showAll || inside || now < previewUntil || Expanded && (safe || pinned);
        if (open) leave = null;
        else if (Expanded && animate && now - (leave ??= now) < CloseDelay) open = true;

        int nextDuration = PairOnly ? FadeMs : FadeMs + Math.Max(0, count - 2) * StaggerMs;
        if (Expanded != open || duration != nextDuration)
        {
            // Reverse the same timeline from the last presented frame.
            start = now;
            origin = Progress;
            Expanded = open;
            duration = nextDuration;
        }
        if (showAll || !animate || count <= 1)
        {
            origin = Progress = open ? 1 : 0;
            start = now;
            if (moreSince.HasValue) moreSince = double.NegativeInfinity;
            moreUntil = 0;
        }
        else
        {
            double elapsed = (now - start) / duration;
            Progress = Math.Clamp(origin + (open ? elapsed : -elapsed * 1.5), 0, 1);
        }
        if (!open && Progress == 0) EndPreview();
    }

    internal WidgetAnimation Animation { get; set; } = WidgetAnimation.Trace;

    private static float Smooth(float t) => t * t * (3 - 2 * t);

    // One reversible timeline for the glyph, its hit area and the background.
    internal WidgetReveal Sample(double slot, string? key = null)
    {
        float t = slot <= 0 ? 1 : (float)((Progress * duration - (slot - 1) * StaggerMs) / FadeMs);
        if (slot >= 2 && PreviewOrder is not null)
        {
            if (moreSince is not double sinceHover) return new(0);
            t = Math.Min(t, (float)((frameTime - sinceHover - (slot - 2) * StaggerMs) / FadeMs));
        }
        // Use the slower timeline once, so a new glyph never fades twice
        // when a device connects during a normal hover expansion.
        if (key is not null && arrivals.TryGetValue(key, out double since))
            t = Math.Min(t, (float)((frameTime - since) / FadeMs));
        if (t <= 0) return new(0);
        if (t >= 1) return new(1);
        float fade = Smooth(t);
        float rest = (1 - t) * (1 - t) * (1 - t);
        return Animation switch
        {
            WidgetAnimation.Rise => new(fade, Y: 13 * rest),
            WidgetAnimation.Slide => new(fade, X: 24 * rest),
            WidgetAnimation.Trace => new(Smooth(Math.Min(1, t * 2.7f)), Sweep: fade,
                Symbol: Smooth(Math.Max(0, (t - .18f) / .82f))),
            WidgetAnimation.Focus => new(MathF.Sqrt(fade), Blur: 4 * (1 - fade)),
            _ => throw new InvalidOperationException("Unknown widget animation.")
        };
    }

    internal float Reveal(double slot) => Sample(slot).Opacity;

    internal int VisibleSlots(int count)
    {
        int visible = 1;
        while (visible < count && Reveal(visible) >= 1f / 255) visible++;
        return visible;
    }
}
