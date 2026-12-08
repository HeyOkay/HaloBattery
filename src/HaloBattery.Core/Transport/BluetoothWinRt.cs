namespace HaloBattery.Core.Transport;

/// <summary>One lazy MTA thread owns all native reads until its bounded retirement is requested.</summary>
public sealed class BluetoothWinRtSource : IBluetoothConnectionSource, IAsyncDisposable
{
    private readonly IBluetoothWinRtApi api;
    private readonly int pendingCapacity;
    private readonly TimeSpan shutdownTimeout;
    private readonly object gate = new();
    private Worker? worker;

    public BluetoothWinRtSource(IBluetoothWinRtApi? api = null)
        : this(api ?? new BluetoothWinRtAbi(), 1, TimeSpan.FromSeconds(1)) { }

    internal BluetoothWinRtSource(IBluetoothWinRtApi api, int pendingCapacity, TimeSpan shutdownTimeout)
    {
        ArgumentNullException.ThrowIfNull(api);
        ArgumentOutOfRangeException.ThrowIfLessThan(pendingCapacity, 1);
        if (shutdownTimeout <= TimeSpan.Zero || shutdownTimeout > TimeSpan.FromSeconds(30))
            throw new ArgumentOutOfRangeException(nameof(shutdownTimeout));
        this.api = api;
        this.pendingCapacity = pendingCapacity;
        this.shutdownTimeout = shutdownTimeout;
    }

    public Task<BluetoothConnection> ReadAsync(string address, bool lowEnergy, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ulong nativeAddress;
        try { nativeAddress = Convert.ToUInt64(address, 16); }
        catch (Exception error) when (error is ArgumentException or FormatException or OverflowException)
        { return Task.FromException<BluetoothConnection>(error); }
        lock (gate)
        {
            cancellationToken.ThrowIfCancellationRequested();
            // Never replace a retiring or failed thread while it is still alive, even
            // if bounded disposal or its last request has already finished waiting.
            if (worker is null || !worker.IsAlive)
                worker = new Worker(api, pendingCapacity, shutdownTimeout);
            return worker.Enqueue(address, nativeAddress, lowEnergy, cancellationToken);
        }
    }

    public ValueTask DisposeAsync()
    {
        lock (gate)
            return worker is null ? ValueTask.CompletedTask : new ValueTask(worker.Retire());
    }

    private sealed class Request(string address, ulong nativeAddress, bool lowEnergy, CancellationToken token)
    {
        public readonly string Address = address;
        public readonly ulong NativeAddress = nativeAddress;
        public readonly bool LowEnergy = lowEnergy;
        public readonly CancellationToken Token = token;
        public readonly TaskCompletionSource<BluetoothConnection> Completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public LinkedListNode<Request>? Node;
        public CancellationTokenRegistration Cancellation;
    }

    private sealed class Worker
    {
        private readonly IBluetoothWinRtApi api;
        private readonly int capacity;
        private readonly TimeSpan shutdownTimeout;
        private readonly object gate = new();
        private readonly LinkedList<Request> pending = new();
        // This token and synchronization state outlive a timed-out DisposeAsync.
        private readonly CancellationTokenSource stop = new();
        private readonly CancellationToken stopToken;
        private readonly TaskCompletionSource stopped = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly Thread thread;
        private bool retiring;
        private bool stopDisposed;
        private Task? retirement;

        public Worker(IBluetoothWinRtApi api, int capacity, TimeSpan shutdownTimeout)
        {
            this.api = api;
            this.capacity = capacity;
            this.shutdownTimeout = shutdownTimeout;
            stopToken = stop.Token;
            thread = new Thread(Run) { IsBackground = true, Name = "HaloBattery Bluetooth MTA" };
            thread.SetApartmentState(ApartmentState.MTA);
            _ = ObserveShutdownAsync(stopped.Task);
            thread.Start();
        }

        public bool IsAlive => thread.IsAlive;

        public Task<BluetoothConnection> Enqueue(string address, ulong nativeAddress, bool lowEnergy, CancellationToken token)
        {
            lock (gate)
            {
                token.ThrowIfCancellationRequested();
                if (retiring) throw new IOException("An earlier Bluetooth native worker is still retiring.");
                if (pending.Count >= capacity) throw new IOException("The Bluetooth native request queue is full.");
                var request = new Request(address, nativeAddress, lowEnergy, token);
                request.Node = pending.AddLast(request);
                request.Cancellation = token.UnsafeRegister(_ => CancelQueued(request), null);
                // Cancellation can run inline during registration, before assignment.
                if (request.Node is null) request.Cancellation.Unregister();
                Monitor.Pulse(gate);
                return request.Completion.Task;
            }
        }

        private void CancelQueued(Request request)
        {
            lock (gate)
            {
                // Once dequeued, only terminal native completion may complete the task.
                if (request.Node is null) return;
                pending.Remove(request.Node);
                request.Node = null;
            }
            request.Cancellation.Unregister();
            request.Completion.TrySetCanceled(request.Token);
        }

        public Task Retire()
        {
            Request[] abandoned;
            Task shutdown;
            lock (gate)
            {
                if (retirement is not null) return retirement;
                retiring = true;
                abandoned = DrainPending();
                Monitor.PulseAll(gate);
                // Serialize cancellation with terminal disposal; a completed worker can
                // be retired repeatedly without touching a disposed source.
                if (!stopDisposed) stop.Cancel();
                shutdown = retirement = WaitForShutdownAsync();
            }
            // The token is private: cancellation only reaches the linked active read,
            // whose synchronous ownership loop requests Cancel and drains completion.
            foreach (var request in abandoned)
            {
                request.Cancellation.Unregister();
                request.Completion.TrySetCanceled(request.Token.IsCancellationRequested ? request.Token : stopToken);
            }
            return shutdown;
        }

        private Request[] DrainPending()
        {
            var requests = pending.ToArray();
            pending.Clear();
            foreach (var request in requests) request.Node = null;
            return requests;
        }

        private void Run()
        {
            bool initialized = false;
            Exception? failure = null;
            Request? active = null;
            try
            {
                while (true)
                {
                    lock (gate)
                    {
                        while (!retiring && pending.Count == 0) Monitor.Wait(gate);
                        if (retiring) break;
                        active = pending.First!.Value;
                        pending.RemoveFirst();
                        active.Node = null;
                    }
                    active.Cancellation.Unregister();
                    try
                    {
                        using var linked = CancellationTokenSource.CreateLinkedTokenSource(active.Token, stop.Token);
                        linked.Token.ThrowIfCancellationRequested();
                        if (!initialized)
                        {
                            try { api.Initialize(); }
                            catch (Exception error) { BluetoothNativeFailure.At(error, "RoInitialize(MTA)"); failure = error; throw; }
                            initialized = true;
                        }
                        linked.Token.ThrowIfCancellationRequested();
                        var result = BluetoothWinRtOwnership.ReadInitialized(api, active.Address, active.NativeAddress, active.LowEnergy, linked.Token);
                        active.Completion.TrySetResult(result);
                    }
                    catch (OperationCanceledException error)
                    {
                        // Failed IAsyncInfo.Cancel is diagnostic evidence, not an ordinary
                        // cancellation token. Keep its original exception/HRESULT chain.
                        if (error.InnerException is not null) active.Completion.TrySetException(error);
                        else active.Completion.TrySetCanceled(active.Token.IsCancellationRequested ? active.Token : error.CancellationToken);
                    }
                    catch (Exception error) { active.Completion.TrySetException(error); }
                    active = null;
                    if (failure is not null) break;
                }
            }
            catch (Exception error)
            {
                failure = error;
                active?.Completion.TrySetException(error);
            }
            finally
            {
                Request[] abandoned;
                lock (gate)
                {
                    retiring = true;
                    abandoned = DrainPending();
                }
                foreach (var request in abandoned)
                {
                    request.Cancellation.Unregister();
                    request.Completion.TrySetException(failure ?? new IOException("The Bluetooth native worker has stopped."));
                }
                // No other thread closes or releases native references, including on
                // shutdown timeout. Uninitialize follows the last owned read's cleanup.
                Exception? shutdownError = null;
                if (initialized)
                    try { api.Uninitialize(); }
                    catch (Exception error) { BluetoothNativeFailure.At(error, "RoUninitialize"); shutdownError = error; }
                lock (gate)
                {
                    stopDisposed = true;
                    stop.Dispose();
                }
                if (shutdownError is null) stopped.TrySetResult();
                else stopped.TrySetException(shutdownError);
            }
        }

        private async Task WaitForShutdownAsync()
        {
            try { await stopped.Task.WaitAsync(shutdownTimeout).ConfigureAwait(false); }
            catch (TimeoutException) { }
        }

        private static async Task ObserveShutdownAsync(Task shutdown)
        {
            try { await shutdown.ConfigureAwait(false); } catch (Exception) { }
        }
    }
}
