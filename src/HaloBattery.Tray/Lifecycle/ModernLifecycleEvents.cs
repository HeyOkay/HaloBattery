using Microsoft.Win32;

namespace HaloBattery.Tray.Lifecycle;

public enum LifecycleSignal { DevicesChanged, ThemeChanged, Suspend, Resume }

/// <summary>OS subscriptions own no visible window. Callbacks must be marshalled to the host UI thread.</summary>
public sealed class ModernLifecycleEvents : IDisposable
{
    private readonly object gate = new();
    private readonly Action<LifecycleSignal> sink;
    private readonly TimeProvider time;
    private readonly Func<Action<LifecycleSignal>, IDisposable>? subscribe;
    private IDisposable? subscriptions;
    private ITimer? debounce;
    private long deviceGeneration;
    private static readonly TimeSpan InterfaceDelay = TimeSpan.FromMilliseconds(250);
    private readonly Dictionary<(ushort Vendor, ushort Product), DeviceInterfaceChange> pendingInterfaces = [];
    private ITimer? interfaceTimer;
    private long interfaceGeneration;
    private long? lastInterfaceBatch;
    private bool requireFullScan;
    internal event Action<IReadOnlyList<DeviceInterfaceChange>>? InterfacesChanged;
    private string pendingReason = "";
    private bool disposed, started;
    public event Action<Exception>? Error;
    /// <summary>The reason ("device" or "resume") and time of the last coalesced device event (#569).</summary>
    public string LastDeviceEventReason { get { lock (gate) return lastReason; } }
    public DateTimeOffset? LastDeviceEventAt { get { lock (gate) return lastAt; } }
    private string lastReason = "";
    private DateTimeOffset? lastAt;
    public ModernLifecycleEvents(Action<LifecycleSignal> sink, TimeProvider? timeProvider = null)
        : this(sink, timeProvider, null) { }
    internal ModernLifecycleEvents(Action<LifecycleSignal> sink, TimeProvider? timeProvider,
        Func<Action<LifecycleSignal>, IDisposable>? subscribe)
    {
        this.sink = sink;
        time = timeProvider ?? TimeProvider.System;
        this.subscribe = subscribe;
    }
    public void Start()
    {
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            if (started) return;
            started = true;
        }
        IDisposable owned;
        try { owned = subscribe?.Invoke(PlatformSignal) ?? new NativeLifecycleSubscriptions(PlatformSignal, InterfaceChanged); }
        catch { lock (gate) started = false; throw; }
        lock (gate)
        {
            if (!disposed) { subscriptions = owned; return; }
        }
        // CM_Unregister_Notification waits for callbacks. Never wait under gate.
        owned.Dispose();
    }
    private void PlatformSignal(LifecycleSignal signal)
    {
        if (signal == LifecycleSignal.DevicesChanged) DeviceChanged();
        else
        {
            Publish(signal);
            if (signal == LifecycleSignal.Resume) Resumed();
        }
    }
    internal void InterfaceChanged(DeviceInterfaceChange? change) => Signal(DeviceEvents.Device, fromInterface: true, change);
    /// <summary>Window broadcasts have no reliable identity. Use them as a fallback.</summary>
    public void DeviceChanged() => Signal(DeviceEvents.Device);
    /// <summary>The PC resumed: one refresh 3 s later, when the devices answer again.</summary>
    public void Resumed() => Signal(DeviceEvents.Resume);
    // Port of halo/device_events.py DeviceEventWatcher._signal/_fire (#569). A dock's burst of
    // interfaces is coalesced into one DevicesChanged; a resume wins over the device messages it
    // produces, and a pending device message is replaced rather than queued: one poll sees both.
    private void Signal(string reason, bool fromInterface = false, DeviceInterfaceChange? change = null)
    {
        lock (gate)
        {
            if (disposed) return;
            if (reason == DeviceEvents.Resume || pendingReason == DeviceEvents.Resume)
            {
                CancelInterfaces();
                lastInterfaceBatch = null;
                pendingReason = DeviceEvents.Resume;
            }
            else if (change is { } known && InterfacesChanged is not null)
            {
                // A matching WM_DEVICECHANGE can precede the CM callback. Keep a real
                // Bluetooth or unknown-interface scan even during a mixed dock burst.
                if (!requireFullScan)
                {
                    deviceGeneration++;
                    debounce?.Dispose(); debounce = null; pendingReason = "";
                }
                var key = (known.VendorId, known.ProductId);
                // The USB parent can be announced after its HID collection.
                // Keep the last direction but retain evidence of either HID edge.
                if (pendingInterfaces.TryGetValue(key, out var previous) && previous.IsHid)
                    known = known with { IsHid = true };
                pendingInterfaces[key] = known;
                interfaceTimer?.Dispose();
                long generation = ++interfaceGeneration;
                interfaceTimer = time.CreateTimer(_ => PublishInterfaces(generation), null, InterfaceDelay, Timeout.InfiniteTimeSpan);
                return;
            }
            else
            {
                // WM_DEVICECHANGE can also trail the more specific notification.
                if (!fromInterface && (pendingInterfaces.Count != 0 ||
                    lastInterfaceBatch is long stamp && time.GetElapsedTime(stamp) < DeviceEvents.DeviceDelay)) return;
                requireFullScan |= fromInterface;
                pendingReason = DeviceEvents.Device;
            }
            TimeSpan delay = pendingReason == DeviceEvents.Resume ? DeviceEvents.ResumeDelay : DeviceEvents.DeviceDelay;
            debounce?.Dispose(); long version = ++deviceGeneration;
            debounce = time.CreateTimer(_ =>
            {
                lock (gate)
                {
                    if (disposed || version != deviceGeneration) return;
                    debounce?.Dispose(); debounce = null;
                    requireFullScan = false;
                    lastReason = pendingReason; lastAt = time.GetUtcNow(); pendingReason = "";
                }
                Publish(LifecycleSignal.DevicesChanged);
            }, null, delay, Timeout.InfiniteTimeSpan);
        }
    }
    private void CancelInterfaces()
    {
        interfaceGeneration++;
        interfaceTimer?.Dispose(); interfaceTimer = null;
        pendingInterfaces.Clear();
    }
    private void PublishInterfaces(long generation)
    {
        DeviceInterfaceChange[] batch;
        lock (gate)
        {
            if (disposed || generation != interfaceGeneration) return;
            batch = pendingInterfaces.Values.ToArray();
            CancelInterfaces();
            lastInterfaceBatch = time.GetTimestamp();
            lastReason = DeviceEvents.Device; lastAt = time.GetUtcNow();
        }
        try { InterfacesChanged?.Invoke(batch); }
        catch (Exception error) { try { Error?.Invoke(error); } catch (Exception) { } }
    }
    private void Publish(LifecycleSignal signal)
    {
        lock (gate) { if (disposed) return; }
        try { sink(signal); }
        catch (Exception error) { try { Error?.Invoke(error); } catch (Exception) { } }
    }
    public static bool LightTaskbar()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return key?.GetValue("SystemUsesLightTheme") is int value && value != 0;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or System.Security.SecurityException) { return false; }
    }
    public void Dispose()
    {
        IDisposable? owned;
        lock (gate)
        {
            if (disposed) return;
            disposed = true; deviceGeneration++; debounce?.Dispose(); debounce = null;
            CancelInterfaces();
            owned = subscriptions; subscriptions = null;
        }
        owned?.Dispose();
    }
}
