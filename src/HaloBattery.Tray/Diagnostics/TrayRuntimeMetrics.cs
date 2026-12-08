namespace HaloBattery.Tray.Diagnostics;

/// <summary>Primitive counters only; no samples, logs or UI references retained.</summary>
public static class TrayRuntimeMetrics
{
    public static long UiTicks;
    public static long UiMessageDispatches;
    public static long IgnoredCallbacks;
    public static long IgnoredLifecycleMessages;
    public static long IgnoredMetricsMessages;
    public static int LastIgnoredLifecycleMessage;
    public static long NativeFrames;
    public static long StaticIconRenders;
    public static long AnimationStatePublications;
    public static long NativeUpdates;
    public static long FrameAllocatedBytes;
    public static long MaxFrameAllocatedBytes;
    public static long NativeThreadId;
    public static long LastFrameIndex = -1;
    public static long Registered;
}
