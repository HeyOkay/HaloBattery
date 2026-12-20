namespace HaloBattery.Core.Transport;

// Learn even absent vendor filters from the normal poll. The shared cache must remain
// the actual transport (some native sessions check its type). No device handles or
// serial numbers are retained. The execution context also follows async providers.
internal sealed class HidPollInterest
{
    private static readonly AsyncLocal<HidPollInterest?> active = new();
    private readonly HashSet<(ushort Vid, ushort Pid)> filters = [];

    public Scope Enter()
    {
        var scope = new Scope(active.Value);
        active.Value = this;
        return scope;
    }

    internal readonly struct Scope(HidPollInterest? previous) : IDisposable
    {
        public void Dispose() => active.Value = previous;
    }

    public static void Record(ushort vid, ushort pid)
    {
        // Never schedule an all-HID scan from an interface event.
        if (vid == 0 || active.Value is not { } target) return;
        lock (target.filters) target.filters.Add((vid, pid));
    }

    public bool Matches(ushort vid, ushort pid, bool isHid)
    {
        lock (filters) return isHid && filters.Contains((vid, 0)) || pid != 0 && filters.Contains((vid, pid));
    }
}
