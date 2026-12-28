namespace HaloBattery.Host.Surfaces;

// The taskbar widget's two high-resolution clocks. Animation draws hover,
// arrival, highlight and reorder frames. Stacking follows Explorer's z-order
// for a moment after a focus change, and for as long as the taskbar stays
// the foreground window, without repainting the rings.
// #955 review: while the widget rests on a parked auto-hide bar, both clocks
// stay idle. Rest stops them, a focus change while parked only marks the
// stacking follow as owed, and Wake tells the first tick after the rest
// whether to follow Explorer again once the bar is drawn.
internal sealed class WidgetClocks : IDisposable
{
    internal const int StackFollowMs = 200;
    private readonly NativeAnimationClock stacking;
    private readonly Func<bool> stack, explorerForeground;
    private readonly Func<double> now;
    private double stackUntil;
    private bool owed;

    // stack places the child above Explorer's content and returns whether the
    // widget is still shown; explorerForeground is true while the taskbar
    // the child belongs to is the foreground window.
    internal WidgetClocks(Action<Action> post, Action frame, Func<bool> stack, Func<bool> explorerForeground,
        Func<double> now, Func<Action, NativeAnimationClock.IOneShot>? factory = null)
    {
        this.stack = stack;
        this.explorerForeground = explorerForeground;
        this.now = now;
        Animation = new(post, frame, factory);
        stacking = new(post, CheckStack, factory);
    }

    internal NativeAnimationClock Animation { get; }
    internal bool Stacking => stacking.IsActive;
    internal bool Resting { get; private set; }

    // A foreground change. The refresh rate is only read when the clock starts.
    internal void Focus(Func<double> hz)
    {
        if (Resting)
        {
            owed = true;
            return;
        }
        stackUntil = now() + StackFollowMs;
        CheckStack();
        if (stacking.IsActive) return;
        stacking.Begin(hz());
        stacking.ScheduleNext();
    }

    // Rest stops the clock and Focus doesn't start it while resting, so no
    // stacking callback runs on a parked bar.
    private void CheckStack()
    {
        if (!stack() || now() >= stackUntil && !explorerForeground())
            stacking.Stop();
    }

    internal void Rest()
    {
        Resting = true;
        Animation.Stop();
        owed |= stacking.IsActive;
        stacking.Stop();
    }

    // Ends a rest. True when the rest cut a stacking follow short or a focus
    // change arrived while parked: the caller follows again once the bar is
    // drawn. A hidden widget drops what was owed.
    internal bool Wake()
    {
        if (!Resting) return false;
        Resting = false;
        bool resume = owed;
        owed = false;
        return resume;
    }

    public void Dispose()
    {
        stacking.Dispose();
        Animation.Dispose();
    }
}
