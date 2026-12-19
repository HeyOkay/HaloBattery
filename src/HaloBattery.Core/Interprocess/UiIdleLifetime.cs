using System.Diagnostics;

namespace HaloBattery.Core.Interprocess;

public readonly record struct UiIdleTicket(long Generation,TimeSpan DueAt);

// Pure lifetime admission policy. The UI owns its single cancellable delay and
// calls TryBeginShutdown on its dispatcher; stale timer callbacks cannot win.
public sealed class UiIdleLifetime
{
    private readonly object gate=new();
    private readonly Func<TimeSpan> elapsed;
    private readonly TimeSpan timeout;
    private long generation;
    private int visible,leases;
    private bool shutdown;
    private UiIdleTicket? ticket;
    public UiIdleLifetime(TimeSpan? timeout=null,Func<TimeSpan>? elapsed=null)
    {
        this.timeout=timeout??TimeSpan.FromSeconds(45);
        if(this.timeout<=TimeSpan.Zero)throw new ArgumentOutOfRangeException(nameof(timeout));
        long start=Stopwatch.GetTimestamp();
        this.elapsed=elapsed??(()=>Stopwatch.GetElapsedTime(start));
    }
    public void SetVisibleSurfaces(int count)
    {
        if(count<0)throw new ArgumentOutOfRangeException(nameof(count));
        lock(gate){visible=count;if(count!=0)CancelLocked();}
    }
    public void CancelDeadline(){lock(gate)CancelLocked();}
    private void CancelLocked(){++generation;ticket=null;}
    public IDisposable BeginDurableWork()
    {
        lock(gate)
        {
            if(shutdown)throw new InvalidOperationException("UI shutdown already admitted.");
            ++leases;CancelLocked();return new Lease(this);
        }
    }
    public UiIdleTicket? Refresh()
    {
        lock(gate)
        {
            if(shutdown||visible!=0||leases!=0)return null;
            return ticket??=new(++generation,elapsed()+timeout);
        }
    }
    public bool TryBeginShutdown(UiIdleTicket expected)
    {
        lock(gate)
        {
            if(shutdown||visible!=0||leases!=0||ticket!=expected||elapsed()<expected.DueAt)return false;
            shutdown=true;ticket=null;return true;
        }
    }
    public TimeSpan Remaining(UiIdleTicket expected)
    {
        lock(gate){var remaining=expected.DueAt-elapsed();return remaining>TimeSpan.Zero?remaining:TimeSpan.Zero;}
    }
    public async Task<bool> WaitForDeadlineAsync(UiIdleTicket expected,CancellationToken cancel,
        Func<TimeSpan,CancellationToken,Task>? delay=null)
    {
        delay??=Task.Delay;
        while(true)
        {
            cancel.ThrowIfCancellationRequested();
            TimeSpan remaining;
            lock(gate)
            {
                if(shutdown||visible!=0||leases!=0||ticket!=expected)return false;
                remaining=expected.DueAt-elapsed();
                if(remaining<=TimeSpan.Zero)return true;
            }
            // Timer milliseconds and the monotonic deadline have different
            // granularity. An early callback must keep waiting, not lose retirement.
            await delay(TimeSpan.FromMilliseconds(Math.Max(1,Math.Ceiling(remaining.TotalMilliseconds))),cancel);
        }
    }
    public void ResumeAfterFailedShutdown()
    {
        lock(gate){if(!shutdown)return;shutdown=false;CancelLocked();}
    }
    private sealed class Lease(UiIdleLifetime owner):IDisposable
    {
        private int released;
        public void Dispose(){if(Interlocked.Exchange(ref released,1)==0)lock(owner.gate)--owner.leases;}
    }
}

/// <summary>What happens between "the last surface closed" and arming the idle deadline. Pure, so
/// the outcome of a failed window-geometry write is a behaviour test and not a source contract.</summary>
public static class UiIdlePreparation
{
    public const string UnsavedWindowState="Settings window state could not be saved; retiring without it";
    /// <summary>True when the deadline may be armed. A false geometry result is reported and never
    /// decides that: accepted settings have drained by then, and geometry is view state the window
    /// already tried to save when it hid. Only <paramref name="stillIdle"/> can refuse.</summary>
    public static async Task<bool> DrainAsync(Func<Task<bool>>? drainWindowWrites,Func<Task> drainRetirements,
        Func<bool> stillIdle,Action<string> report)
    {
        if(drainWindowWrites is not null&&!await drainWindowWrites().ConfigureAwait(true))report(UnsavedWindowState);
        await drainRetirements().ConfigureAwait(true);
        return stillIdle();
    }
}

/// <summary>One automatic retry per run of failed preparations. A preparation that throws ends
/// without a deadline and nothing else is certain to ask again; a repeating error must not spin.</summary>
public sealed class UiIdleRetryGate
{
    private bool taken;
    public bool TryTake(){if(taken)return false;taken=true;return true;}
    public void Reset()=>taken=false;
}
