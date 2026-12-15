namespace HaloBattery.Core.Transport;

/// <summary>
/// One shared passive advertisement watcher for every reader that listens (#40: AirPods and
/// Fast Pair). The native watcher runs only while at least one subscription is open: the first
/// subscription starts it, disposing the last one stops it. A new watcher starts only after the
/// previous one has fully ended, so two of ours never run at once. Construction starts nothing.
/// </summary>
public sealed class BleAdvertisementHub
{
    private static readonly Lazy<BleAdvertisementHub> shared = new(() => new(new BleAdvertisementWatcherAbi()));
    /// <summary>The app's hub, around Windows' own watcher. Creating it starts nothing.</summary>
    public static BleAdvertisementHub Shared => shared.Value;

    private readonly IBleAdvertisementWatcherApi api;
    private readonly object gate = new();
    private Session? current, last;
    private int sessionsStarted;

    public BleAdvertisementHub(IBleAdvertisementWatcherApi api)
    {
        ArgumentNullException.ThrowIfNull(api);
        this.api = api;
    }

    /// <summary>Watchers started so far (diagnostics and tests).</summary>
    public int SessionsStarted { get { lock (gate) return sessionsStarted; } }
    /// <summary>True while a watcher is wanted by at least one subscription.</summary>
    public bool Listening { get { lock (gate) return current is not null; } }
    /// <summary>A task that completes when every watcher this hub started has ended.</summary>
    public Task Idle { get { lock (gate) return last?.Ended ?? Task.CompletedTask; } }

    /// <summary>Listen: <paramref name="received"/> is called from Windows' threads for every
    /// advertisement heard until the subscription is disposed, and never afterwards.</summary>
    public BleSubscription Subscribe(Action<BleAdvertisement> received)
    {
        ArgumentNullException.ThrowIfNull(received);
        lock (gate)
        {
            if (current is null)
            {
                current = new Session(this, last);
                last = current;
                sessionsStarted++;
                current.Start();
            }
            var subscription = new BleSubscription(this, current, received);
            current.Subscribers.Add(subscription);
            return subscription;
        }
    }

    internal void Unsubscribe(BleSubscription subscription)
    {
        Session? stop = null;
        lock (gate)
        {
            var session = subscription.Session;
            if (!session.Subscribers.Remove(subscription) || session.Subscribers.Count != 0) return;
            if (ReferenceEquals(current, session)) current = null;
            stop = session;
        }
        stop.Stop();
    }

    private void Deliver(Session session, BleAdvertisement advertisement)
    {
        BleSubscription[] subscribers;
        lock (gate) subscribers = session.Subscribers.ToArray();
        foreach (var subscriber in subscribers) subscriber.Deliver(advertisement);
    }

    private void Failed(Session session, Exception error)
    {
        BleSubscription[] subscribers;
        lock (gate)
        {
            // The next subscription starts a fresh watcher; the failed one's readers are told.
            if (ReferenceEquals(current, session)) current = null;
            subscribers = session.Subscribers.ToArray();
        }
        foreach (var subscriber in subscribers) subscriber.Fail(error);
    }

    internal sealed class Session(BleAdvertisementHub hub, Session? predecessor)
    {
        public readonly List<BleSubscription> Subscribers = [];
        private Session? previous = predecessor;   // cleared once it has ended: no chain of old sessions
        private readonly CancellationTokenSource stop = new();
        private readonly TaskCompletionSource started = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource ended = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public Task Started => started.Task;
        public Task Ended => ended.Task;

        public void Start()
        {
            Observe(started.Task); Observe(ended.Task);
            var thread = new Thread(Run) { IsBackground = true, Name = "HaloBattery BLE advertisements" };
            thread.SetApartmentState(ApartmentState.MTA);
            thread.Start();
        }

        public void Stop()
        {
            try { stop.Cancel(); } catch (ObjectDisposedException) { }
        }

        private void Run()
        {
            Exception? failure = null;
            try
            {
                // Never two watchers of ours at once: the stopped one ends first.
                if (previous is not null) try { previous.Ended.Wait(); } catch (AggregateException) { }
                previous = null;
                if (!stop.IsCancellationRequested)
                    hub.api.Run(() => started.TrySetResult(), advertisement => hub.Deliver(this, advertisement), stop.Token);
                if (!stop.IsCancellationRequested) failure = new IOException("The Bluetooth LE advertisement watcher stopped by itself.");
            }
            catch (Exception error) { failure = error; }
            finally
            {
                if (failure is null) started.TrySetCanceled();
                else
                {
                    started.TrySetException(failure);
                    hub.Failed(this, failure);
                }
                ended.TrySetResult();
                stop.Dispose();
            }
        }

        private static void Observe(Task task) =>
            task.ContinueWith(static t => _ = t.Exception, CancellationToken.None,
                TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
    }

    /// <summary>One reader's interest in advertisements.</summary>
    public sealed class BleSubscription : IDisposable
    {
        private readonly BleAdvertisementHub hub;
        private readonly object gate = new();
        private readonly TaskCompletionSource ended = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private Action<BleAdvertisement>? received;
        private int disposed;
        internal Session Session { get; }

        internal BleSubscription(BleAdvertisementHub hub, Session session, Action<BleAdvertisement> received)
        {
            this.hub = hub; Session = session; this.received = received;
            ended.Task.ContinueWith(static t => _ = t.Exception, CancellationToken.None,
                TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
        }

        /// <summary>Completes once the watcher scans; faults when it cannot start (Bluetooth off).</summary>
        public Task Started => Session.Started;
        /// <summary>Faults when the watcher fails while subscribed; completes when disposed.</summary>
        public Task Ended => ended.Task;

        internal void Deliver(BleAdvertisement advertisement)
        {
            lock (gate)
            {
                try { received?.Invoke(advertisement); }
                catch (Exception) { /* a reader's failure never reaches Windows or another reader */ }
            }
        }

        internal void Fail(Exception error) => ended.TrySetException(error);

        /// <summary>Stop listening. Waits for a delivery in progress; nothing is delivered after it returns.</summary>
        public void Dispose()
        {
            if (Interlocked.Exchange(ref disposed, 1) != 0) return;
            lock (gate) received = null;
            hub.Unsubscribe(this);
            ended.TrySetResult();
        }
    }
}
