using System.Text.Json.Nodes;
using HaloBattery.Core.Rendering;
using HaloBattery.Tray.Diagnostics;
using HaloBattery.Tray.Shell;

namespace HaloBattery.Host.Surfaces;

// Parenting an HWND to Explorer couples the input queues of the two threads.
// Keep that relationship local to the embedded strip. The application still
// owns all popup HWNDs and processes device commands on its normal dispatcher.
internal sealed class TaskbarWidgetHost : IDisposable
{
    private readonly Thread thread;
    private readonly NativeDispatcher pump;
    private readonly TaskbarWidget strip;
    private readonly Action<Action> post;
    private volatile bool disposed;
    private WidgetPopup popup;

    private SettingsPreviewRenderer? artwork;

    // These are only accessed on the strip thread.
    private Dictionary<string, (WidgetIcon Icon, string Tooltip)> labels = [];
    private string empty = "";
    private Action? previewCommand;
    private bool previewing;

    internal TaskbarWidgetHost(TrayOptions options, Action<Action> post,
        Action<string, TrayAnchor, TrayClickAction, bool> click, Action<string[]> save)
    {
        this.post = post;
        var ready = new TaskCompletionSource<(NativeDispatcher, TaskbarWidget)>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        thread = new Thread(Run) { IsBackground = true, Name = "HaloBattery taskbar strip" };
        thread.Start();
        (pump, strip) = ready.Task.GetAwaiter().GetResult();

        void Run()
        {
            try
            {
                using var dispatcher = new NativeDispatcher();
                using var widget = new TaskbarWidget(options,
                    action => dispatcher.TryPost(() => Guard(action)),
                    device => labels.TryGetValue(device.Key, out var item) ? item.Icon : null,
                    device => device != null && labels.TryGetValue(device.Key, out var item) ? item.Tooltip : empty,
                    (key, anchor, action, user) => Forward(() => click(key, anchor, action, user)),
                    order => Forward(() => save(order)));
                ready.SetResult((dispatcher, widget));
                dispatcher.Run();
            }
            catch (Exception error)
            {
                if (!ready.TrySetException(error)) TrayTrace.Log("Taskbar strip: " + error);
            }
        }
    }

    private static void Guard(Action action)
    {
        try { action(); }
        catch (Exception error) { TrayTrace.Log("Taskbar dispatch: " + error); }
    }

    private void Forward(Action command)
    {
        if (previewing) previewCommand = command;
        else post(() => { if (!disposed) command(); });
    }

    internal void SetPopup(WidgetPopup next)
    {
        if (disposed || popup == next) return;
        popup = next;
        pump.TryPost(() => Guard(() => strip.SetPopup(next)));
    }

    internal void Update(TrayApplication runtime)
    {
        // DeviceStatus is immutable. Resolve preferences, ETA and localization
        // before posting, since the runtime and its caches belong to the host.
        var devices = runtime.WidgetDevices;
        bool caption = runtime.WidgetCaption;
        var text = devices.ToDictionary(d => d.Key, d =>
        {
            var (options, custom, animate) = runtime.WidgetIcon(d);
            // Keep the approved outline vectors. Resolve bitmap layers (including
            // verified user artwork) off Explorer's input thread and out of Frame.
            ReadOnlyMemory<byte> symbol = default;
            if (!options.RingOnly && (options.Percentage || options.Filled ||
                options.Brand != "default" || custom is not null))
            {
                try { symbol = (artwork ??= new()).Symbol(options, custom); }
                catch (Exception error) { TrayTrace.Log("Widget symbol: " + error); }
            }
            return (new WidgetIcon(options, symbol, animate, caption), runtime.TooltipFor(d));
        }, StringComparer.Ordinal);
        string fallback = runtime.TooltipFor(null);
        int size = runtime.WidgetSizeDip;
        string animation = runtime.WidgetAnimation;
        bool all = runtime.ShowAllDevices;
        var order = runtime.WidgetDeviceOrder;
        pump.TryPost(() => Guard(() =>
        {
            labels = text;
            empty = fallback;
            strip.Update(devices, size, animation, all, order);
        }));
    }

    internal bool IsAnchor(int x, int y) => !disposed && strip.IsAnchor(x, y);

    // #962: the strip thread's cached Diagnostics lines; safe from any thread.
    internal IReadOnlyList<string> Report => disposed ? [] : strip.Report;

    // Only the isolated QA pipe needs a round trip. Replay any resulting
    // command on the caller before returning its diagnostic snapshot.
    internal void Preview(int? slot, bool? theme, string? action)
    {
        Action? command = null;
        pump.Send(_ =>
        {
            previewing = true;
            try { strip.Preview(slot, theme, action); command = previewCommand; }
            finally { previewCommand = null; previewing = false; }
        }, null);
        command?.Invoke();
    }

    internal JsonObject Snapshot() =>
        pump.InvokeAsync(() => Task.FromResult(strip.Snapshot())).GetAwaiter().GetResult();

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        WidgetInputLease.Shutdown();
        pump.Stop();
        thread.Join();
        artwork?.Dispose();
    }
}
