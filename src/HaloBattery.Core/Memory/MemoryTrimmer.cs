using System.Diagnostics;
using System.ComponentModel;
using System.Runtime.InteropServices;
using Windows.Win32;

namespace HaloBattery.Core.Memory;

public sealed record MemorySample(long WorkingSetBytes, long PrivateBytes);
public sealed record MemoryTrimResult(MemorySample Before, MemorySample After, bool Success, string? Error = null);
public interface IMemoryTrimOperations
{
    MemorySample Measure();
    void Collect();
    void WaitForFinalizers();
    void EmptyWorkingSet();
}
public sealed class NativeMemoryTrimOperations : IMemoryTrimOperations
{
    public MemorySample Measure()
    {
        using var process = Process.GetCurrentProcess(); process.Refresh();
        return new(process.WorkingSet64, process.PrivateMemorySize64);
    }
    public void Collect() => GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, blocking: true, compacting: true);
    public void WaitForFinalizers() => GC.WaitForPendingFinalizers();
    public void EmptyWorkingSet()
    {
        if (!PInvoke.K32EmptyWorkingSet(PInvoke.GetCurrentProcess())) throw new Win32Exception(Marshal.GetLastPInvokeError());
    }
}

/// <summary>One-shot event debounce, never a periodic trim. Opening UI cancels pending work.
/// GC runs outside the policy lock so finalizers cannot deadlock UI reopen. Reopening
/// during collection cancels the later native trim; an already-running GC cannot be undone.</summary>
public sealed class MemoryTrimmer : IDisposable
{
    private readonly object gate = new();
    private readonly IMemoryTrimOperations operations;
    private readonly TimeProvider time;
    private readonly TimeSpan delay;
    private readonly HashSet<string> visible = new(StringComparer.Ordinal);
    private ITimer? timer;
    private long generation;
    private bool disposed, started;
    public event Action<MemoryTrimResult>? Completed;
    public bool HasPendingTrim { get { lock (gate) return timer is not null; } }
    public MemoryTrimmer(IMemoryTrimOperations? operations = null, TimeProvider? timeProvider = null, TimeSpan? delay = null)
    {
        this.operations = operations ?? new NativeMemoryTrimOperations();
        time = timeProvider ?? TimeProvider.System;
        this.delay = delay ?? TimeSpan.FromSeconds(12);
        if (this.delay < TimeSpan.FromSeconds(10) || this.delay > TimeSpan.FromSeconds(15))
            throw new ArgumentOutOfRangeException(nameof(delay), "Trim debounce must be 10-15 seconds.");
    }
    public void ColdStartCompleted()
    {
        lock (gate) { if (disposed || started) return; started = true; Arm(); }
    }
    public void SurfaceOpened(string surface)
    {
        ArgumentException.ThrowIfNullOrEmpty(surface);
        lock (gate) { if (disposed) return; visible.Add(surface); Cancel(); }
    }
    public void SurfaceClosed(string surface)
    {
        ArgumentException.ThrowIfNullOrEmpty(surface);
        lock (gate) { if (disposed) return; if (visible.Remove(surface)) Arm(); }
    }
    private void Cancel() { generation++; timer?.Dispose(); timer = null; }
    private void Arm()
    {
        Cancel();
        if (!started || visible.Count != 0) return;
        long version = generation;
        timer = time.CreateTimer(_ => Trim(version), null, delay, Timeout.InfiniteTimeSpan);
    }
    private void Trim(long version)
    {
        lock (gate)
        {
            if (disposed || version != generation || visible.Count != 0 || timer is null) return;
            timer.Dispose(); timer = null;
        }
        var before = new MemorySample(0, 0);
        MemoryTrimResult result;
        try
        {
            before = operations.Measure();
            operations.Collect(); operations.WaitForFinalizers();
            // Finalizers can release a graph only after the first collection.
            // Reclaim that graph before trimming, unless UI has reopened.
            bool collectFinalized;
            lock (gate) collectFinalized = !disposed && version == generation && visible.Count == 0;
            if (collectFinalized) operations.Collect();
            bool success;
            lock (gate)
            {
                success = !disposed && version == generation && visible.Count == 0;
                if (success) operations.EmptyWorkingSet();
            }
            result = new(before, operations.Measure(), success, success ? null : "UI reopened or trim was cancelled during collection.");
        }
        catch (Exception error) { result = new(before, before, false, error.Message); }
        if (Completed is { } subscribers)
            foreach (Action<MemoryTrimResult> subscriber in subscribers.GetInvocationList())
                try { subscriber(result); } catch (Exception) { /* telemetry must not escape the timer callback */ }
    }
    public void Dispose() { lock (gate) { if (disposed) return; disposed = true; Cancel(); visible.Clear(); } }
}
