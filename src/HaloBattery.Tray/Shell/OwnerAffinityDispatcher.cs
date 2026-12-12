namespace HaloBattery.Tray.Shell;

/// <summary>Routes worker UI enqueues through an existing owner. The supplied
/// enqueue delegate must defer callbacks; this type never pumps or owns a thread.</summary>
public sealed class OwnerAffinityDispatcher : SynchronizationContext, IDisposable
{
    private const int MaximumEarlyPosts = 64;
    private readonly State shared;
    public OwnerAffinityDispatcher(Func<Action, bool> enqueue, SynchronizationContext original)
    {
        ArgumentNullException.ThrowIfNull(enqueue);
        ArgumentNullException.ThrowIfNull(original);
        shared = new(enqueue, original);
    }
    private OwnerAffinityDispatcher(State shared) => this.shared = shared;
    public CancellationToken Stopping => shared.StopToken;
    public bool IsBound { get { lock (shared.Gate) return shared.Owner is not null; } }
    public int EarlyPendingCount { get { lock (shared.Gate) return shared.Early.Count; } }
    public long EnqueueCount => Interlocked.Read(ref shared.EnqueueCount);
    public int LastEnqueueManagedThreadId => Volatile.Read(ref shared.LastEnqueueManagedThreadId);

    public void Bind(Func<Func<bool>, bool> owner)
    {
        ArgumentNullException.ThrowIfNull(owner);
        if (Environment.CurrentManagedThreadId != shared.CreatorThread)
            throw new InvalidOperationException("Bind must run on the UI creator thread.");
        lock (shared.Gate)
        {
            ObjectDisposedException.ThrowIf(shared.Stopped != 0, this);
            if (shared.Owner is not null || shared.Binding) throw new InvalidOperationException("The UI owner is already bound.");
            shared.Binding = true;
        }
        try
        {
            while (true)
            {
                Action? early;
                lock (shared.Gate)
                {
                    ObjectDisposedException.ThrowIf(shared.Stopped != 0, this);
                    if (!shared.Early.TryDequeue(out early))
                    {
                        shared.Owner = owner;
                        shared.Binding = false;
                        return;
                    }
                }
                // No gate is held across actual enqueue. Drain precedes publishing Owner.
                if (!EnqueueActual(early)) throw new InvalidOperationException("The application UI dispatcher has closed.");
            }
        }
        catch { Stop(); throw; }
    }
    public bool TryEnqueue(Action callback)
    {
        ArgumentNullException.ThrowIfNull(callback);
        Action scheduled = () => RunWithContext(callback);
        Func<Func<bool>, bool>? owner;
        bool creator = Environment.CurrentManagedThreadId == shared.CreatorThread;
        lock (shared.Gate)
        {
            if (shared.Stopped != 0) return false;
            owner = shared.Owner;
            if (!creator && owner is null)
            {
                // Total prebind admission, including posts during drain, is bounded.
                if (shared.EarlyAccepted >= MaximumEarlyPosts) return false;
                shared.EarlyAccepted++;
                shared.Early.Enqueue(scheduled);
                return true;
            }
        }
        if (creator) return EnqueueActual(scheduled);
        // Native callbacks may themselves post UI work: never wait under Gate.
        return owner!(() => EnqueueActual(scheduled));
    }
    private bool EnqueueActual(Action callback)
    {
        if (Volatile.Read(ref shared.Stopped) != 0) return false;
        Volatile.Write(ref shared.LastEnqueueManagedThreadId, Environment.CurrentManagedThreadId);
        Interlocked.Increment(ref shared.EnqueueCount);
        return shared.Enqueue(callback);
    }
    private void RunWithContext(Action callback)
    {
        if (Volatile.Read(ref shared.Stopped) != 0) return;
        var previous = Current;
        SetSynchronizationContext(this);
        try { callback(); }
        finally { SetSynchronizationContext(previous); }
    }
    public override void Post(SendOrPostCallback d, object? state)
    {
        ArgumentNullException.ThrowIfNull(d);
        // Original Post has no acceptance result. Task-bearing operations use InvokeAsync.
        _ = TryEnqueue(() => d(state));
    }
    public override void Send(SendOrPostCallback d, object? state) => shared.Original.Send(d, state);
    public override SynchronizationContext CreateCopy() => new OwnerAffinityDispatcher(shared);
    public Task InvokeAsync(Action operation, CancellationToken cancel = default)
    {
        ArgumentNullException.ThrowIfNull(operation);
        return InvokeAsync<object?>(() => { operation(); return Task.FromResult<object?>(null); }, cancel);
    }
    public async Task<T> InvokeAsync<T>(Func<Task<T>> operation, CancellationToken cancel = default)
    {
        ArgumentNullException.ThrowIfNull(operation);
        var completed = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var requestCancellation = cancel.Register(() => completed.TrySetCanceled(cancel));
        using var finalCancellation = shared.StopToken.Register(() => completed.TrySetCanceled(shared.StopToken));
        if (!completed.Task.IsCompleted && !TryEnqueue(async () =>
        {
            if (completed.Task.IsCompleted) return;
            try
            {
                cancel.ThrowIfCancellationRequested();
                shared.StopToken.ThrowIfCancellationRequested();
                T result = await operation();
                completed.TrySetResult(result);
            }
            catch (OperationCanceledException) { completed.TrySetCanceled(cancel.IsCancellationRequested ? cancel : shared.StopToken); }
            catch (Exception error) { completed.TrySetException(error); }
        })) completed.TrySetException(new InvalidOperationException("The application UI dispatcher has closed."));
        return await completed.Task.ConfigureAwait(false);
    }
    public void Stop()
    {
        lock (shared.Gate)
        {
            if (shared.Stopped != 0) return;
            Volatile.Write(ref shared.Stopped, 1);
            shared.Owner = null;
            shared.Early.Clear();
        }
        // Request completion callbacks run outside Gate.
        shared.StopSource.Cancel();
    }
    public void Dispose() => Stop();
    private sealed class State
    {
        internal readonly object Gate = new();
        internal readonly Queue<Action> Early = new();
        internal readonly Func<Action, bool> Enqueue;
        internal readonly SynchronizationContext Original;
        internal readonly int CreatorThread = Environment.CurrentManagedThreadId;
        // One process-lifetime source, no WaitHandle/timer. Keep raced token
        // registrations usable after Stop; copies never create another source.
        internal readonly CancellationTokenSource StopSource = new();
        internal readonly CancellationToken StopToken;
        internal Func<Func<bool>, bool>? Owner;
        internal bool Binding;
        internal int Stopped, EarlyAccepted, LastEnqueueManagedThreadId;
        internal long EnqueueCount;
        internal State(Func<Action, bool> enqueue, SynchronizationContext original)
        { Enqueue = enqueue; Original = original; StopToken = StopSource.Token; }
    }
}
