using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json.Nodes;
using HaloBattery.Tray.Diagnostics;

namespace HaloBattery.Host;

internal static partial class NativeMemoryDiagnostics
{
    internal static JsonObject Sample(UiChildManager child, bool collect)
    {
        long heap = GC.GetTotalMemory(collect);
        using var process = Process.GetCurrentProcess(); process.Refresh();
        var modules = new JsonArray();
        foreach (ProcessModule module in process.Modules) modules.Add((JsonNode?)JsonValue.Create(module.ModuleName));
        return new JsonObject
        {
            ["Utc"] = DateTimeOffset.UtcNow.ToString("O"), ["Pid"] = process.Id, ["TrayPid"] = process.Id,
            ["UiPid"] = child.ProcessId, ["UiRunning"] = child.ProcessId.HasValue, ["UiLaunchCount"] = child.LaunchCount,
            ["UiLastExitCode"] = child.LastExitCode,
            ["WorkingSet"] = process.WorkingSet64, ["PrivateBytes"] = process.PrivateMemorySize64,
            ["GcHeap"] = heap, ["Handles"] = process.HandleCount,
            ["Gdi"] = GetGuiResources(process.Handle, 0), ["User"] = GetGuiResources(process.Handle, 1),
            ["CpuTicks"] = process.TotalProcessorTime.Ticks, ["ForcedCollection"] = collect,
            ["UiTicks"] = Interlocked.Read(ref TrayRuntimeMetrics.UiTicks),
            ["UiMessageDispatches"] = Interlocked.Read(ref TrayRuntimeMetrics.UiMessageDispatches),
            ["IgnoredCallbacks"] = Interlocked.Read(ref TrayRuntimeMetrics.IgnoredCallbacks),
            ["IgnoredLifecycleMessages"] = Interlocked.Read(ref TrayRuntimeMetrics.IgnoredLifecycleMessages),
            ["IgnoredMetricsMessages"] = Interlocked.Read(ref TrayRuntimeMetrics.IgnoredMetricsMessages),
            ["LastIgnoredLifecycleMessage"] = Volatile.Read(ref TrayRuntimeMetrics.LastIgnoredLifecycleMessage),
            ["NativeFrames"] = Interlocked.Read(ref TrayRuntimeMetrics.NativeFrames),
            ["NativeUpdates"] = Interlocked.Read(ref TrayRuntimeMetrics.NativeUpdates),
            ["StaticIconRenders"] = Interlocked.Read(ref TrayRuntimeMetrics.StaticIconRenders),
            ["AnimationStatePublications"] = Interlocked.Read(ref TrayRuntimeMetrics.AnimationStatePublications),
            ["FrameAllocatedBytes"] = Interlocked.Read(ref TrayRuntimeMetrics.FrameAllocatedBytes),
            ["MaxFrameAllocatedBytes"] = Interlocked.Read(ref TrayRuntimeMetrics.MaxFrameAllocatedBytes),
            ["NativeThreadId"] = Interlocked.Read(ref TrayRuntimeMetrics.NativeThreadId),
            ["LastFrameIndex"] = Interlocked.Read(ref TrayRuntimeMetrics.LastFrameIndex),
            ["RegisteredIcons"] = Interlocked.Read(ref TrayRuntimeMetrics.Registered), ["Modules"] = modules
        };
    }
    [LibraryImport("user32.dll")] private static partial uint GetGuiResources(nint process, uint flags);
}
