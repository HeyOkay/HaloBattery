namespace HaloBattery.Tray.Shell;

/// <summary>One bounded theme worker. Source theme_loop uses 250ms custom bar /1500ms ordinary checks.
/// No GC/trim calls; unchanged samples never dispatch UI. Mode changes invalidate queued old colors.</summary>
public sealed class TrayThemeMonitor : IDisposable
{
    private readonly object gate = new();
    private readonly object lifetimeGate = new();
    private readonly Func<string?, bool> detect, needsMonitoring;
    private readonly Func<bool> current;
    private readonly Action<Action> dispatch;
    private readonly Action<bool> apply;
    private readonly Action<Exception>? report;
    private readonly CancellationTokenSource stop = new();
    private readonly SemaphoreSlim wake = new(0, 1);
    private string? mode = "auto";
    private long generation;
    private (long Generation, bool Color)? pending;
    private bool queued;
    private int disposed;
    private bool Disposed => Volatile.Read(ref disposed) != 0;
    private Task? worker;

    public TrayThemeMonitor(Func<string?, bool> detect, Func<string?, bool> needsMonitoring,
        Func<bool> current, Action<Action> dispatch, Action<bool> apply, Action<Exception>? report = null)
    { this.detect=detect;this.needsMonitoring=needsMonitoring;this.current=current;this.dispatch=dispatch;this.apply=apply;this.report=report; }
    public bool ReadNow(string? selectedMode)
    {
        bool color;
        lock(gate)
        {
            ObjectDisposedException.ThrowIf(Disposed,this);
            mode=selectedMode;generation++;pending=null;
            color=detect(mode);
        }
        RequestCheck();
        return color;
    }
    public void Start()
    {
        lock(lifetimeGate) { if(Disposed||worker is not null)return;worker=Task.Run(RunAsync); }
    }
    public void RequestCheck()
    {
        if(Disposed)return;
        try { if(wake.CurrentCount==0)wake.Release(); }
        catch(Exception error) when(error is SemaphoreFullException or ObjectDisposedException) { }
    }
    // Shared by the real worker and deterministic tests of delivery/retirement races.
    public void Sample()
    {
        bool post=false;
        lock(gate)
        {
            if(Disposed)return;
            bool color=detect(mode);
            if(Disposed)return;
            if(color==current())pending=null;
            else { pending=(generation,color);if(!queued){queued=true;post=true;} }
        }
        if(post)dispatch(Deliver);
    }
    private void Deliver()
    {
        lock(gate)
        {
            queued=false;
            var latest=pending;pending=null;
            if(Disposed||latest is not { } sample||sample.Generation!=generation||sample.Color==current())return;
            apply(sample.Color);
        }
    }
    private async Task RunAsync()
    {
        var token=stop.Token;
        try
        {
            while(!token.IsCancellationRequested)
            {
                Sample();
                TimeSpan interval;
                lock(gate) { if(Disposed)return;interval=TimeSpan.FromMilliseconds(needsMonitoring(mode)?250:1500); }
                await wake.WaitAsync(interval,token).ConfigureAwait(false);
            }
        }
        catch(OperationCanceledException) when(token.IsCancellationRequested) { }
        catch(Exception error) { report?.Invoke(error); }
    }
    public void Dispose()
    {
        Task? running;
        // This lifecycle lock is never held by native sampling. Close cannot
        // wait on a stalled window/DC call or dispose its still-active handles.
        lock(lifetimeGate) { if(Interlocked.Exchange(ref disposed,1)!=0)return;running=worker; }
        stop.Cancel();
        _=RetireAsync(running);
    }
    public Task Completion { get { lock(lifetimeGate)return worker ?? Task.CompletedTask; } }
    private async Task RetireAsync(Task? running)
    {
        try { if(running is not null)await running.ConfigureAwait(false); }
        finally { wake.Dispose();stop.Dispose(); }
    }
}
