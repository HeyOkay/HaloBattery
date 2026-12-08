namespace HaloBattery.Core.Providers.Vendors;

/// <summary>One lazy process Raw Input owner, independent generation-bound clients.
/// The underlying accepted listener still owns its HWND/pump/header-only callbacks.
/// No native Start/Close/Dispose, cancellation registration wait, or client callback
/// executes under the hub/client state lock. Last-client cleanup runs off callbacks.</summary>
public sealed class SharedKeyboardActivityHub : IDisposable
{
    public static SharedKeyboardActivityHub Default { get; } = new();
    private readonly object state = new();
    private readonly Func<IKeyboardActivityListener> factory;
    private Epoch? current;
    private bool disposed;
    [ThreadStatic] private static SharedKeyboardActivityHub? dispatching;
    public SharedKeyboardActivityHub(Func<IKeyboardActivityListener>? listenerFactory = null) => factory = listenerFactory ?? (() => new Win32KeyboardActivityListener());
    public IKeyboardActivityListener CreateListener() { lock (state) ObjectDisposedException.ThrowIf(disposed, this); return new Client(this); }
    public int ActiveLeaseCount { get { lock (state) return current?.Leases.Count ?? 0; } }
    public bool IsRunning { get { lock (state) return current is { Retiring: false, Running: true } e && Live(e); } }
    private static bool Live(Epoch e) => e.Listener is not Win32KeyboardActivityListener native || native.IsRunning;
    private sealed class Epoch
    {
        public readonly HashSet<Lease> Leases = [];
        public readonly CancellationTokenSource Stop = new();
        public readonly TaskCompletionSource<bool> Ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public readonly TaskCompletionSource Started = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public readonly TaskCompletionSource Retired = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public IKeyboardActivityListener? Listener;
        public bool Running, Retiring;
    }
    private sealed class Lease(SharedKeyboardActivityHub owner, Epoch epoch, Action<int, string> observe)
    {
        public readonly SharedKeyboardActivityHub Owner = owner;
        public readonly Epoch Epoch = epoch;
        public Action<int, string> Observe = observe;
        public bool Active = true;
        public bool IsRunning { get { lock (Owner.state) return Active && !Epoch.Retiring && Epoch.Running && Live(Epoch); } }
        public void Update(Action<int, string> callback) { lock (Owner.state) if (Active) Observe = callback; }
        public void Close() => Owner.Release(this);
    }
    private Lease? Acquire(Action<int, string> observe, CancellationToken token)
    {
        while (true)
        {
            token.ThrowIfCancellationRequested(); Task? retiring = null; Epoch? starting = null; Lease? lease = null;
            lock (state)
            {
                ObjectDisposedException.ThrowIf(disposed, this);
                // A synchronous startup callback must not wait for its own Start
                // to publish Ready. It may retry after the current callback unwinds.
                if (ReferenceEquals(dispatching, this) && current is { } preparing && !preparing.Ready.Task.IsCompleted) return null;
                if (current is { Running: true, Retiring: false } dead && !Live(dead)) RetireLocked(dead);
                if (current is { Retiring: true } old) retiring = old.Retired.Task;
                else
                {
                    if (current is null) current = starting = new Epoch();
                    lease = new(this, current, observe); current.Leases.Add(lease);
                }
            }
            if (retiring is not null)
            {
                // A native callback cannot wait for the worker that joins it.
                if (ReferenceEquals(dispatching, this)) return null;
                retiring.WaitAsync(token).GetAwaiter().GetResult(); continue;
            }
            if (starting is not null) { var epoch = starting; _ = Task.Run(() => StartEpoch(epoch)); }
            try
            {
                bool ok = lease!.Epoch.Ready.Task.WaitAsync(token).GetAwaiter().GetResult();
                token.ThrowIfCancellationRequested(); if (ok && lease.IsRunning) return lease;
                lease.Close(); return null;
            }
            catch { lease!.Close(); throw; }
        }
    }
    private void StartEpoch(Epoch epoch)
    {
        bool ok = false;
        try
        {
            var listener = factory();
            lock (state) epoch.Listener = listener;
            ok = listener.Start((kind, path) => Dispatch(epoch, kind, path), epoch.Stop.Token);
        }
        catch { ok = false; }
        finally
        {
            lock (state)
            {
                epoch.Running = ok && !epoch.Retiring;
                epoch.Ready.TrySetResult(epoch.Running);
                if (!epoch.Running || epoch.Leases.Count == 0) RetireLocked(epoch);
            }
            epoch.Started.TrySetResult();
        }
    }
    private void Dispatch(Epoch epoch, int kind, string path)
    {
        Lease[] listeners;
        lock (state) { if (!ReferenceEquals(current, epoch) || epoch.Retiring) return; listeners = epoch.Leases.ToArray(); }
        var previous = dispatching; dispatching = this;
        try
        {
            foreach (var lease in listeners)
            {
                Action<int, string>? callback;
                lock (state) callback = lease.Active && !epoch.Retiring ? lease.Observe : null;
                try { callback?.Invoke(kind, path); } catch { /* One client cannot suppress another keyboard's header. */ }
            }
        }
        finally { dispatching = previous; }
    }
    private void RetireLocked(Epoch epoch)
    {
        if (epoch.Retiring) return;
        epoch.Retiring = true; epoch.Running = false;
        foreach (var lease in epoch.Leases) lease.Active = false;
        epoch.Leases.Clear();
        _ = Task.Run(() => Retire(epoch));
    }
    private void Retire(Epoch epoch)
    {
        try
        {
            try { epoch.Stop.Cancel(); } catch { }
            epoch.Started.Task.GetAwaiter().GetResult();
            try { epoch.Listener?.Close(); } catch { }
            try { epoch.Listener?.Dispose(); } catch { }
        }
        finally
        {
            epoch.Stop.Dispose();
            lock (state) { if (ReferenceEquals(current, epoch)) current = null; }
            epoch.Retired.TrySetResult();
        }
    }
    private void Release(Lease lease)
    {
        Task? retirement = null;
        lock (state)
        {
            if (lease.Active)
            {
                lease.Active = false; lease.Epoch.Leases.Remove(lease);
                if (lease.Epoch.Leases.Count == 0) RetireLocked(lease.Epoch);
            }
            if (lease.Epoch.Retiring) retirement = lease.Epoch.Retired.Task;
        }
        if (retirement is not null && !ReferenceEquals(dispatching, this)) retirement.GetAwaiter().GetResult();
    }
    public void Dispose()
    {
        Task? retirement = null;
        lock (state) { if (disposed) return; disposed = true; if (current is { } epoch) { RetireLocked(epoch); retirement = epoch.Retired.Task; } }
        if (retirement is not null && !ReferenceEquals(dispatching, this)) retirement.GetAwaiter().GetResult();
    }
    private sealed class Client(SharedKeyboardActivityHub owner) : IKeyboardActivityListener
    {
        private readonly object state = new();
        private Lease? lease;
        private CancellationTokenRegistration cancellation;
        private CancellationTokenSource? starting;
        private long generation;
        private bool disposed;
        public bool Start(Action<int, string> observe, CancellationToken token = default)
        {
            ArgumentNullException.ThrowIfNull(observe); token.ThrowIfCancellationRequested();
            using var pending = CancellationTokenSource.CreateLinkedTokenSource(token);
            CancellationTokenSource? previousStart;
            long request; Lease? candidate, retired; CancellationTokenRegistration oldRegistration;
            lock (state)
            {
                ObjectDisposedException.ThrowIf(disposed, this); request = ++generation;
                previousStart = starting; starting = pending;
                oldRegistration = cancellation; cancellation = default;
                candidate = lease is { IsRunning: true } active ? active : null;
                retired = candidate is null ? lease : null; lease = candidate;
            }
            try { previousStart?.Cancel(); } catch (ObjectDisposedException) { }
            oldRegistration.Unregister(); retired?.Close();
            void Deliver(int kind, string path)
            {
                lock (state) if (disposed || generation != request) return;
                // Observe may Close/Start this client: never invoke under its lock.
                observe(kind, path);
            }
            bool acquiredNew = candidate is null;
            if (candidate is not null)
            {
                lock (state)
                {
                    if (disposed || generation != request) return false;
                    candidate.Update(Deliver);
                }
            }
            try
            {
                candidate ??= owner.Acquire(Deliver, pending.Token);
                if (candidate is null) return false;
                bool accepted;
                lock (state) { accepted = !disposed && generation == request; if (accepted) lease = candidate; }
                if (!accepted) { if (acquiredNew) candidate.Close(); return false; }
                var registration = token.UnsafeRegister(static value => { var c = (CancellationRequest)value!; c.Client.CloseGeneration(c.Generation); }, new CancellationRequest(this, request));
                lock (state) { if (!disposed && generation == request) cancellation = registration; else registration.Unregister(); }
                token.ThrowIfCancellationRequested(); return candidate.IsRunning;
            }
            catch (OperationCanceledException) when (!token.IsCancellationRequested) { CloseGeneration(request); return false; }
            catch { CloseGeneration(request); throw; }
            finally { lock (state) if (ReferenceEquals(starting, pending)) starting = null; }
        }
        private sealed record CancellationRequest(Client Client, long Generation);
        private void CloseGeneration(long? expected)
        {
            Lease? old; CancellationTokenRegistration registration; CancellationTokenSource? pending;
            lock (state)
            {
                if (expected is long value && value != generation) return;
                generation++; old = lease; lease = null; registration = cancellation; cancellation = default;
                pending = starting; starting = null;
            }
            try { pending?.Cancel(); } catch (ObjectDisposedException) { }
            registration.Unregister(); old?.Close();
        }
        public void Close() => CloseGeneration(null);
        public void Dispose() { lock (state) { if (disposed) return; disposed = true; } Close(); }
    }
}
