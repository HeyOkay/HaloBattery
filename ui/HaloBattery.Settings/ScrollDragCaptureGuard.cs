namespace HaloBattery.Settings;

// Capture-loss notifications can outlive the drag that produced them. Keep
// deferred end checks tied to the exact pointer, native owner and session.
internal sealed class ScrollDragCaptureGuard<TOwner> where TOwner : class
{
    private bool endQueued;

    internal uint? Pointer { get; private set; }
    internal TOwner? Owner { get; private set; }
    internal long Generation { get; private set; }

    internal readonly record struct EndTicket(long Generation, uint Pointer, TOwner? Owner);

    internal bool Begin(uint pointer, TOwner? owner)
    {
        if (Pointer == pointer && ReferenceEquals(Owner, owner)) return false;
        Pointer = pointer;
        Owner = owner;
        Generation++;
        endQueued = false;
        return true;
    }

    internal void Clear()
    {
        Generation++;
        Pointer = null;
        Owner = null;
        endQueued = false;
    }

    internal bool TryQueueEnd(uint pointer, out EndTicket ticket)
    {
        ticket = default;
        if (Pointer != pointer || endQueued) return false;
        endQueued = true;
        ticket = new(Generation, pointer, Owner);
        return true;
    }

    internal bool CanEnd(EndTicket ticket, bool ownerIsDragging)
    {
        if (!endQueued || ticket.Generation != Generation || Pointer != ticket.Pointer ||
            !ReferenceEquals(Owner, ticket.Owner)) return false;
        endQueued = false;
        return !ownerIsDragging;
    }
}
