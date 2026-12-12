using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json.Nodes;
using HaloBattery.Core.Memory;
using HaloBattery.Tray.Diagnostics;

namespace HaloBattery.Settings;

// Only queried by the explicitly enabled demo diagnostics pipe. No timer/UI work.
internal static class DemoMemoryDiagnostics
{
    private static long trimCount, trimUtcTicks, trimmedWorkingSet;
    internal static void RecordTrim(MemoryTrimResult result)
    {
        Interlocked.Exchange(ref trimUtcTicks, DateTimeOffset.UtcNow.UtcTicks);
        Interlocked.Exchange(ref trimmedWorkingSet, result.After.WorkingSetBytes);
        Interlocked.Increment(ref trimCount);
        UiEventLog.Write($"Memory trim success={result.Success} beforeWS={result.Before.WorkingSetBytes} afterWS={result.After.WorkingSetBytes} private={result.After.PrivateBytes} error={result.Error}");
    }
    internal static JsonObject Sample(bool collect = true)
    {
        long heap = GC.GetTotalMemory(forceFullCollection: collect);
        using var process = Process.GetCurrentProcess(); process.Refresh();
        return new JsonObject
        {
            ["Utc"] = DateTimeOffset.UtcNow.ToString("O"), ["Pid"] = process.Id,
            ["WorkingSet"] = process.WorkingSet64, ["PrivateBytes"] = process.PrivateMemorySize64,
            ["GcHeap"] = heap, ["Handles"] = process.HandleCount,
            ["Gdi"] = GetGuiResources(process.Handle, 0), ["User"] = GetGuiResources(process.Handle, 1),
            ["CpuTicks"] = process.TotalProcessorTime.Ticks,
            ["TrimCount"] = Interlocked.Read(ref trimCount), ["TrimUtcTicks"] = Interlocked.Read(ref trimUtcTicks),
            ["TrimmedWorkingSet"] = Interlocked.Read(ref trimmedWorkingSet),
            ["UiTicks"] = Interlocked.Read(ref TrayRuntimeMetrics.UiTicks),
            ["UiMessageDispatches"] = Interlocked.Read(ref TrayRuntimeMetrics.UiMessageDispatches),
            ["IgnoredCallbacks"] = Interlocked.Read(ref TrayRuntimeMetrics.IgnoredCallbacks),
            ["IgnoredLifecycleMessages"] = Interlocked.Read(ref TrayRuntimeMetrics.IgnoredLifecycleMessages),
            ["IgnoredMetricsMessages"] = Interlocked.Read(ref TrayRuntimeMetrics.IgnoredMetricsMessages),
            ["LastIgnoredLifecycleMessage"] = Volatile.Read(ref TrayRuntimeMetrics.LastIgnoredLifecycleMessage),
            ["ForcedCollection"] = collect,
            ["NativeFrames"] = Interlocked.Read(ref TrayRuntimeMetrics.NativeFrames),
            ["StaticIconRenders"] = Interlocked.Read(ref TrayRuntimeMetrics.StaticIconRenders),
            ["AnimationStatePublications"] = Interlocked.Read(ref TrayRuntimeMetrics.AnimationStatePublications),
            ["NativeUpdates"] = Interlocked.Read(ref TrayRuntimeMetrics.NativeUpdates),
            ["FrameAllocatedBytes"] = Interlocked.Read(ref TrayRuntimeMetrics.FrameAllocatedBytes),
            ["MaxFrameAllocatedBytes"] = Interlocked.Read(ref TrayRuntimeMetrics.MaxFrameAllocatedBytes),
            ["NativeThreadId"] = Interlocked.Read(ref TrayRuntimeMetrics.NativeThreadId),
            ["LastFrameIndex"] = Interlocked.Read(ref TrayRuntimeMetrics.LastFrameIndex),
            ["RegisteredIcons"] = Interlocked.Read(ref TrayRuntimeMetrics.Registered),
        };
    }
    [DllImport("user32.dll")] private static extern uint GetGuiResources(nint process, uint flags);
}
