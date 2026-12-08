using Microsoft.Win32;

namespace HaloBattery.Tray.Lifecycle;

public enum LifecycleSignal { DevicesChanged, ThemeChanged, Suspend, Resume }

/// <summary>OS subscriptions own no visible window. Callbacks must be marshalled to the host UI thread.</summary>
public sealed class ModernLifecycleEvents : IDisposable
{
    private readonly object gate = new();
    private readonly Action<LifecycleSignal> sink;
    private readonly TimeProvider time;
    private readonly Func<Action<LifecycleSignal>, IDisposable> subscribe;
    private IDisposable? subscriptions;
    private ITimer? debounce;
    private long deviceGeneration;
    private bool disposed, started;
    public event Action<Exception>? Error;
    public ModernLifecycleEvents(Action<LifecycleSignal> sink, TimeProvider? timeProvider = null)
        : this(sink, timeProvider, callback => new NativeLifecycleSubscriptions(callback)) { }
    internal ModernLifecycleEvents(Action<LifecycleSignal> sink, TimeProvider? timeProvider,
        Func<Action<LifecycleSignal>, IDisposable> subscribe)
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
        try { owned = subscribe(PlatformSignal); }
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
        else Publish(signal);
    }
    public void DeviceChanged()
    {
        lock (gate)
        {
            if (disposed) return;
            debounce?.Dispose(); long version = ++deviceGeneration;
            debounce = time.CreateTimer(_ =>
            {
                lock (gate)
                {
                    if (disposed || version != deviceGeneration) return;
                    debounce?.Dispose(); debounce = null;
                }
                Publish(LifecycleSignal.DevicesChanged);
            }, null, TimeSpan.FromMilliseconds(350), Timeout.InfiniteTimeSpan);
        }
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
            owned = subscriptions; subscriptions = null;
        }
        owned?.Dispose();
    }
}
