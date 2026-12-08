namespace HaloBattery.Core.Providers.Vendors;

// providers/dji.py _Receiver thread. The adapter exposes READ only. A timeout
// is not a disconnect; failed open/read retries after interruptible5s. No commands.
public sealed class DjiReceiver : IDisposable
{
    private readonly IDjiUsbSessionFactory factory;
    private readonly DjiReceiverCache cache;
    private readonly ManualResetEventSlim stop = new(false);
    private readonly object gate = new();
    private Task? worker;
    private int ownerThread, disposed;
    public DjiReceiver(IDjiUsbSessionFactory factory, DjiReceiverCache cache) { this.factory = factory; this.cache = cache; }
    public Task Completion { get { lock (gate) return worker ?? Task.CompletedTask; } }
    public bool IsOwnerThread => Environment.CurrentManagedThreadId == Volatile.Read(ref ownerThread) && !Completion.IsCompleted;
    public bool Started { get { lock (gate) return worker is not null; } }
    public void Start()
    { lock (gate) { ObjectDisposedException.ThrowIf(Volatile.Read(ref disposed) != 0, this); if (worker is not null) throw new InvalidOperationException("DJI receiver already started."); worker = Task.Factory.StartNew(Run, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default); } }
    public async Task WaitSettledAsync(TimeSpan timeout, CancellationToken cancellationToken = default)
    { try { await cache.SettledTask.WaitAsync(timeout, cancellationToken).ConfigureAwait(false); } catch (TimeoutException) { } cancellationToken.ThrowIfCancellationRequested(); }
    public void Stop() { if (Volatile.Read(ref disposed) == 0) try { stop.Set(); } catch (ObjectDisposedException) { } }
    private void ReleaseStop() { if (Interlocked.Exchange(ref disposed, 1) == 0) stop.Dispose(); }
    private void Run()
    {
        Volatile.Write(ref ownerThread, Environment.CurrentManagedThreadId);
        try
        {
            while (!stop.IsSet)
            {
                try { Session(); }
                catch (Exception error) { if (stop.IsSet) break; cache.SetSessionState(false, error.GetType().Name + ": " + error.Message); if (stop.Wait(TimeSpan.FromSeconds(5))) break; }
            }
        }
        finally { ReleaseStop(); }
    }
    private void Session()
    {
        if (!factory.Available) throw new IOException("DJI USB reader is unavailable."); IDjiUsbSession? session = null;
        try
        {
            if (stop.IsSet) return; session = factory.Open(); if (stop.IsSet) return; cache.SetSessionState(true, ""); byte[] buffer = [];
            while (!stop.IsSet)
            {
                var chunk = session.Read(0x86, 4096, 1000); if (stop.IsSet) break;
                var parsed = DjiProtocol.SplitFrames(buffer.Concat(chunk).ToArray()); buffer = parsed.Rest;
                foreach (var frame in parsed.Frames) { if (stop.IsSet) break; cache.Absorb(frame); }
            }
        }
        finally { if (session is not null) try { session.Dispose(); } catch { } cache.SetSessionState(false); }
    }
    public void Dispose() { Stop(); if (!IsOwnerThread) { Completion.GetAwaiter().GetResult(); ReleaseStop(); } }
}
