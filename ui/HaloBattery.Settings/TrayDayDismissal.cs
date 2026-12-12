namespace HaloBattery.Settings;

// Per-presentation ownership only. No Window, dispatcher, timer or retained UI.
internal sealed class TrayDayDismissal
{
    internal sealed class Lease(int generation)
    {
        internal int Generation { get; } = generation;
        internal TaskCompletionSource<bool> Completion { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    private Lease? pending;
    internal int Generation { get; private set; }
    internal Task<bool> Pending => pending?.Completion.Task ?? Task.FromResult(false);
    internal bool IsCurrent(int generation) => generation == Generation;
    internal void BeginPresentation() => Invalidate();
    internal void Retire() => Invalidate();
    internal Lease BeginDismissal()
    {
        Invalidate();
        return pending = new(Generation);
    }
    internal bool Complete(Lease lease, bool dismissed)
    {
        bool current = ReferenceEquals(pending, lease) && IsCurrent(lease.Generation);
        if (current) pending = null;
        lease.Completion.TrySetResult(current && dismissed);
        return current;
    }
    private void Invalidate()
    {
        ++Generation;
        var old = pending;
        pending = null;
        old?.Completion.TrySetResult(false);
    }
}
