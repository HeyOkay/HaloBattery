namespace HaloBattery.Tray.Shell;

internal readonly record struct TrayShellMetrics(uint Dpi, int Pixels, nint Window, nint Monitor, string Source);

/// <summary>Rebind admission driven by native-host maintenance. After the fast
/// startup window, retry at most once per second until Shell actually returns.</summary>
internal sealed class TrayShellRecovery(Func<TrayShellMetrics?> readMetrics,
    Func<TrayShellMetrics,bool> restore, Action<Exception>? failed = null) : IDisposable
{
    internal const int MaximumAttempts = 20;
    internal const long RetryMilliseconds = 250;
    private long due, settleAfter, stableSince;
    private TrayShellMetrics? lastMetrics;
    private bool disposed;
    internal bool Pending { get; private set; }
    internal int Attempts { get; private set; }
    internal void Request(long now)
    {
        if(disposed)return;
        Attempts=0;due=now;settleAfter=now+1000;lastMetrics=null;Pending=true;
    }
    internal bool Tick(long now)
    {
        if(disposed||!Pending||now<due)return false;
        Attempts++;
        try
        {
            var metrics=readMetrics();
            // Shell may broadcast before its own HWND has adopted the new DPI.
            // Validate for one bounded second after immediate re-registration.
            if(metrics is {Dpi:>0,Pixels:>0} valid && valid.Window!=0 && valid.Monitor!=0)
            {
                if(lastMetrics!=valid){lastMetrics=valid;stableSince=now;}
                if(restore(valid) && now>=settleAfter && now-stableSince>=500)Pending=false;
            }
            else lastMetrics=null;
        }
        catch(Exception error){failed?.Invoke(error);}
        due=now+(Attempts>=MaximumAttempts?1000:RetryMilliseconds);
        return true;
    }
    public void Dispose(){disposed=true;Pending=false;}
}
