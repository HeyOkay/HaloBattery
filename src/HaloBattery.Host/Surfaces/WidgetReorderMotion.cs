using HaloBattery.Core.Abstractions;

namespace HaloBattery.Host.Surfaces;

// Positions are measured in slots from the tray. Track device identities so
// the final ordering can be committed before the last frames have settled.
internal sealed class WidgetReorderMotion
{
    internal const int FollowMs = 54, ShiftMs = 165, SettleMs = 130;
    private readonly Dictionary<string, Slide> slides = new(StringComparer.Ordinal);
    private string? lifted;
    internal bool Moving { get; private set; }
    internal int TopSlot { get; private set; } = -1;

    private sealed class Slide(float slot)
    {
        private float start = slot, target = slot;
        private double since;
        private int duration;
        internal float Position { get; private set; } = slot;

        internal bool Move(double now, float next, int milliseconds)
        {
            if (Position != target)
            {
                float remaining = 1 - Math.Clamp((float)(now - since) / duration, 0, 1);
                Position = remaining <= 0 ? target : target + (start - target) * remaining * remaining * remaining;
            }
            // Retarget from the current frame, including a reversal halfway
            // through a shift. Do not restart a settled neighbor on mouse move.
            if (next != target || milliseconds != duration)
            {
                start = Position;
                since = now;
                duration = milliseconds;
                target = next;
            }
            return Position != target;
        }
    }

    internal void Update(double now, DeviceStatus[] devices, int count, int pitch, WidgetDrag? drag)
    {
        if (drag is { Active: true }) lifted = devices[drag.Source].Key;
        else drag = null;

        TopSlot = -1;
        Moving = false;
        for (int slot = 0; slot < count && slot < devices.Length; slot++)
        {
            int source = drag?.SourceAt(slot) ?? slot;
            string key = devices[source].Key;
            if (!slides.TryGetValue(key, out var slide)) slides.Add(key, slide = new(source));
            float target = slot;
            int duration = ShiftMs;
            if (key == lifted)
            {
                TopSlot = slot;
                duration = SettleMs;
                if (drag is not null)
                {
                    target = Math.Clamp(drag.Source + (float)drag.Offset / pitch, 0, count - 1);
                    duration = FollowMs;
                }
            }
            Moving |= slide.Move(now, target, duration);
        }
    }

    internal float Position(string key) => slides[key].Position;
}
