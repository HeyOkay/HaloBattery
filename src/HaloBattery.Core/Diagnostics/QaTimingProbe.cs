using System.Diagnostics;

namespace HaloBattery.Core.Diagnostics;

// Fixed diagnostic stages only. No strings, tasks or callbacks are retained by a sample.
public enum QaTimingStage
{
    None, HidVendorLaneWait, HidPresenceGateWait, HidPresenceRead,
    // HidNativeGateWait is no longer recorded (native enumerations are not gated since the
    // pinned hidapi keeps its global error per thread); kept so stage indices/names stay stable.
    HidNativeGateWait, HidNativeRead, FullscreenOwnerQueue,
    UiAdmissionOwnerQueue, FullscreenNativeRead
}
public struct QaTimingCounter
{
    internal long Started, Completed, TotalTicks, MaximumTicks;
    internal int LastCompletedManagedThreadId;
}
public readonly record struct QaTimingSnapshot(string Name, long Started, long Completed,
    long TotalTicks, long MaximumTicks, int LastCompletedManagedThreadId);

/// <summary>Disabled until an explicit nonce-guarded QA request. Fixed-size scalar
/// counters only; no EventListener, timer, collection or log in measured paths.</summary>
public static class QaTimingProbe
{
    private static int enabled;
    private static readonly QaTimingCounter[] stages = new QaTimingCounter[9];
    public static bool Enabled { get => Volatile.Read(ref enabled) != 0; set => Volatile.Write(ref enabled, value ? 1 : 0); }
    public static long TimestampFrequency => Stopwatch.Frequency;
    public static long Begin(ref QaTimingCounter counter)
    {
        if (!Enabled) return 0;
        Interlocked.Increment(ref counter.Started);
        return Stopwatch.GetTimestamp();
    }
    public static long Begin(QaTimingStage stage) => stage == QaTimingStage.None ? 0 : Begin(ref stages[(int)stage]);
    public static void End(ref QaTimingCounter counter, long startedAt)
    {
        if (startedAt == 0) return;
        long elapsed = Math.Max(0, Stopwatch.GetTimestamp() - startedAt);
        Interlocked.Add(ref counter.TotalTicks, elapsed);
        long maximum = Interlocked.Read(ref counter.MaximumTicks);
        while (elapsed > maximum)
        {
            long observed = Interlocked.CompareExchange(ref counter.MaximumTicks, elapsed, maximum);
            if (observed == maximum) break;
            maximum = observed;
        }
        Volatile.Write(ref counter.LastCompletedManagedThreadId, Environment.CurrentManagedThreadId);
        Interlocked.Increment(ref counter.Completed);
    }
    public static void End(QaTimingStage stage, long startedAt)
    {
        if (startedAt != 0 && stage != QaTimingStage.None) End(ref stages[(int)stage], startedAt);
    }
    // Snapshot fields are individually atomic, not a stop-the-world transaction.
    public static QaTimingSnapshot Read(ref QaTimingCounter counter, string name) => new(name,
        Interlocked.Read(ref counter.Started), Interlocked.Read(ref counter.Completed),
        Interlocked.Read(ref counter.TotalTicks), Interlocked.Read(ref counter.MaximumTicks),
        Volatile.Read(ref counter.LastCompletedManagedThreadId));
    public static QaTimingSnapshot[] ReadStages()
    {
        var result = new QaTimingSnapshot[stages.Length - 1];
        for (int index = 1; index < stages.Length; index++)
            result[index - 1] = Read(ref stages[index], ((QaTimingStage)index).ToString());
        return result;
    }
}
