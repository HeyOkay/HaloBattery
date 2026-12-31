using System.Text.Json.Nodes;
using HaloBattery.Core.Interprocess;
using HaloBattery.Core.Localization;
using HaloBattery.Core.Memory;
using HaloBattery.Core.Presentation;
using HaloBattery.Tray.Diagnostics;
using HaloBattery.Tray.Interprocess;
using HaloBattery.Tray.Notifications;
using HaloBattery.Tray.Shell;
using HaloBattery.Host.Surfaces;

namespace HaloBattery.Host;

/// <summary>Native state owner and process boundary. It cannot reference WinUI or an SDK projection.</summary>
internal sealed partial class NativeApplication : ITrayPresentation, IDisposable
{
    private readonly NativeDispatcher dispatcher;
    private readonly TrayOptions options;
    private readonly TrayApplication runtime;
    private readonly UiChildManager child;
    private TaskbarWidgetHost? widget;
    private NativeSkiaDay? nativeDay;
    private NativeSkiaMenu? nativeMenu;
    private string? nativeDayKey;
    private TrayAnchor? nativeDayAnchor;
    private bool? qaLight;
    private long nativeUserInteractionCount;
    private readonly JsonObject nativeTextStartup;
    private readonly List<ShellQaServer> qa = [];
    private readonly Localizer localizer = new();
    private readonly MemoryTrimmer memory = new();
    private bool exiting, disposed;
    private readonly UiPresentationPolicy presentation = new();
    private bool quitAfterReply;
    private bool qaExitPending;
    private string? lastLowSoundIntent;
    private int lowSoundIntentCount;
    private Task? exitingTask;
    internal NativeApplication(NativeDispatcher dispatcher, TrayOptions options)
    {
        this.dispatcher = dispatcher; this.options = options;
        // All callback dispatches are deferred until the runtime/child fields exist.
        runtime = new TrayApplication(options, this, allowUpdateInstall: !QaGuard.Enabled(options),
            lowSoundOverride: QaGuard.Enabled(options) ? kind => { lastLowSoundIntent = kind; lowSoundIntentCount++; } : null);
        try
        {
        child = new(runtime.Paths.DataDirectory, options, HandleChildRequestAsync);
        child.ProcessExited += _ => Dispatch(() =>
        {
            if (!child.ProcessId.HasValue) memory.SurfaceClosed("ui");
        });
        child.ResponseWritten += operation =>
        { if (operation == "quit") Dispatch(() => { if (quitAfterReply) { quitAfterReply = false; Exit(); } }); };
        runtime.SnapshotChanged += PublishSnapshot;
        runtime.SettingsPreviewInvalidated += PublishSnapshot;
        runtime.UpdateReleaseRequested += OpenRelease;
        // Initialize CPU font engines once during startup without any HWND/UI.
        // The helper releases all temporary fonts and buffers; first-show
        // latency still measures the complete real request, not this work.
        nativeTextStartup = NativeSurfaceStartupWarmup.Run();
        TrayTrace.Log("Native CPU text startup: " + nativeTextStartup.ToJsonString());
        SyncWidget();
        StartQa();
        if (options.UiSmoke) Dispatch(() => Show("ui-smoke"));
        if (!options.Demo && !options.TaskbarWidget) Dispatch(InitializeWhatsNew);
        memory.ColdStartCompleted();
        TrayTrace.Log($"Native host initialized pid={Environment.ProcessId}; UI remains lazy");
        }
        catch { widget?.Dispose(); nativeMenu?.Dispose(); nativeDay?.Dispose(); runtime.Dispose(); memory.Dispose(); throw; }
    }
    public void BindDispatchOwner(Func<Func<bool>, bool> owner) { /* Native runtime state is owned by the independent main-thread pump. */ }
    // Python SettingsHost.busy_for_update (#631). Settings lives in the WinUI child, which retires only
    // after 45 s without visible UI or durable work, so a live child process counts as busy (conservative).
    // An admitted open whose child is still starting is busy too: otherwise an automatic update could begin
    // its handoff in the gap between Show() and the child process appearing.
    public bool BusyForUpdate => disposed || exiting || child.ProcessId.HasValue || Volatile.Read(ref pendingOpens) > 0
        || nativeDay is { IsVisible: true } || nativeMenu is { IsVisible: true };
    private int pendingOpens;
    public IReadOnlyList<string> WidgetReport => widget?.Report ?? [];
    public void Dispatch(Action action) => dispatcher.TryPost(() =>
    {
        if (disposed) return;
        try { action(); } catch (Exception error) { TrayTrace.Log("Native dispatch: " + error); }
    });
    // These presentation methods are called by the native Shell callback path.
    // Programmatic QA and startup intents use separate routes with no permission grant.
    public void ShowFlyout(TrayDeviceView device, TrayAnchor anchor)
    {
        Interlocked.Increment(ref nativeUserInteractionCount);
        ShowNativeDay(device.Key, anchor, nativeInputIntent: true);
    }
    public void ShowSettings(TrayDeviceView device)
    {
        Interlocked.Increment(ref nativeUserInteractionCount);
        OpenDeviceSettings(device.Key, runtime.AnchorFor(device.Key), true);
    }
    private void OpenDeviceSettings(string key, TrayAnchor? anchor, bool user)
    {
        HideNativeSurfaces(false);
        Show("settings", key, anchor, nativeInputIntent: user);
    }
    public void ShowContextMenu(TrayDeviceView device, TrayAnchor anchor)
    {
        Interlocked.Increment(ref nativeUserInteractionCount);
        ShowNativeMenu(device.Key, anchor, nativeInputIntent: true);
    }
    private void Show(string kind, string? key = null, TrayAnchor? anchor = null, JsonObject? extra = null,
        bool nativeInputIntent = false)
    {
        if (disposed || exiting) return;
        // Python App.open_settings (#631): Settings never opens once the update handoff began.
        if (kind == "settings" && runtime.UpdateHandoffActive) return;
        memory.SurfaceOpened("ui");
        bool surfaceRequest = kind is not ("notification" or "open-release");
        long generation = surfaceRequest ? presentation.Begin() : 0;
        var payload = OpenPayload(kind, key, anchor);
        if (surfaceRequest) payload["requestGeneration"] = generation;
        if (extra is not null) foreach (var pair in extra) payload[pair.Key] = pair.Value?.DeepClone();
        if (surfaceRequest) Interlocked.Increment(ref pendingOpens);
        if (kind == "notification")
            systemNotifications = DeliverSystemNotificationAsync(systemNotifications, payload);
        else
            _ = DeliverOpenAsync(payload, generation, anchor, nativeInputIntent, surfaceRequest);
    }
    private JsonObject OpenPayload(string kind, string? key, TrayAnchor? anchor) => new()
    {
        ["kind"] = kind, ["key"] = key,
        ["anchor"] = anchor is null ? null : new JsonObject { ["left"] = anchor.Left, ["top"] = anchor.Top, ["right"] = anchor.Right, ["bottom"] = anchor.Bottom },
        ["snapshot"] = RuntimeSnapshotBuilder.CaptureJson(runtime)
    };
    private async Task DeliverOpenAsync(JsonObject payload, long generation, TrayAnchor? anchor, bool nativeInputIntent, bool pending)
    {
        try
        {
            await child.CallAsync("open", payload, dispatcher.Stopping, nativeInputIntent);
            // An old child's exit can arrive while this open waits for its
            // replacement. Restore the live surface after that handoff.
            if (!disposed && !exiting && child.ProcessId.HasValue) memory.SurfaceOpened("ui");
            if (!disposed && !exiting && generation != 0) presentation.Complete(generation, successful: true);
        }
        catch (Exception error)
        {
            TrayTrace.Log("UI open failed: " + error);
            if (disposed || exiting || generation == 0 || !presentation.Complete(generation, successful: false)) return;
            if (!child.ProcessId.HasValue) memory.SurfaceClosed("ui");
            if (anchor is not null && !QaGuard.Enabled(options)) ShowPreferences(anchor);
        }
        finally { if (pending) Interlocked.Decrement(ref pendingOpens); }
    }
    private void ShowPreferences(TrayAnchor anchor)
    {
        if (disposed || exiting) return;
        var config = runtime.Config; string language = config["language"]?.GetValue<string>() ?? "en";
        string T(string key) => TrayMenuModel.CleanLabel(localizer.Translate(key, language));
        var disabled = HaloBattery.Core.Config.ProviderPolicy.Disabled(config);
        var preferences = TrayPreferencesFallback.Build(localizer, language, config,
            localizer.Languages.Values.Select(value => new SettingsCatalogChoice(value.Code, value.Name)).ToArray(),
            SettingsParityCatalog.Families(localizer, language, disabled), runtime.AutostartEnabled,
            new(runtime.SetSetting, runtime.SetProviderEnabled, runtime.SetAutostart,
                () => Observe(runtime.CheckUpdateAsync())));
        var entries = new List<TrayMenuEntry>
        {
            new("settings", T("settings.open_app")) { Invoke = () => Show("settings", anchor: anchor, nativeInputIntent: true) },
            new("preferences", T("menu.preferences")) { Children = preferences },
            new("refresh", T("menu.refresh")) { Invoke = runtime.RequestRefresh },
            new("diagnostics", T("menu.diagnostics")) { Invoke = () => runtime.WriteDiagnostics() },
            new("exit", TrayMenuModel.CleanLabel(localizer.Translate("menu.exit", language,
                parameters: new Dictionary<string, object?> { ["version"] = HaloBattery.Core.Metadata.ApplicationVersion.Current }))) { Invoke = Exit }
        };
        Menu.NextShowIsNonActivatingResourceProbe = QaGuard.Enabled(options);
        memory.SurfaceOpened("native-menu");
        Menu.Show(anchor, entries, SurfaceLight);
    }
    private void InitializeWhatsNew()
    {
        var plan = runtime.PrepareWhatsNewStartup();
        if (plan.FailedUpdateTarget is { } target) runtime.ReportUpdateNotCompleted(target);
        if (plan.ShouldShow) Show("whatsnew", extra: new()
        {
            ["fromVersion"] = plan.FromVersion, ["offerWidget"] = plan.OfferWidget
        });
    }
    private void OpenRelease(Uri uri) => Show("open-release", extra: new() { ["uri"] = uri.AbsoluteUri });
    private void SyncWidget()
    {
        if (!runtime.WidgetEnabled)
        {
            widget?.Dispose();
            widget = null;
            return;
        }
        widget ??= new(options, Dispatch,
            (key, anchor, action, user) =>
            {
                if (user) Interlocked.Increment(ref nativeUserInteractionCount);
                switch (action)
                {
                    case TrayClickAction.ContextMenu: ShowNativeMenu(key, anchor, user); break;
                    case TrayClickAction.Settings: OpenDeviceSettings(key, anchor, user); break;
                    case TrayClickAction.Flyout: ShowNativeDay(key, anchor, nativeInputIntent: user); break;
                }
            }, runtime.SaveWidgetOrder);
        SyncWidgetPin();
        widget.Update(runtime);
    }
    private void SyncWidgetPin()
    {
        widget?.SetPopup(new WidgetPopup(
            nativeDay is { IsVisible: true } ? nativeDayKey : null,
            nativeMenu is { IsVisible: true }));
    }
    private void PublishSnapshot()
    {
        if (!disposed && !exiting) { SyncWidget(); capsules?.Refresh(); }
        if (!disposed && !exiting && nativeDay is { IsVisible: true } && nativeDayKey is { } key && runtime.DayCard(key, SurfaceLight) is { } data)
            nativeDay.ApplyModel(data);
        if (disposed || exiting || !child.IsConnected) return;
        Observe(child.CallExistingAsync("snapshot", new() { ["snapshot"] = RuntimeSnapshotBuilder.CaptureJson(runtime) }, dispatcher.Stopping));
    }
    private static async void Observe(Task task)
    {
        try { await task; } catch (Exception error) { TrayTrace.Log("Native asynchronous operation: " + error); }
    }
    private Task<JsonObject?> HandleChildRequestAsync(string operation, JsonObject? payload, CancellationToken cancel)
        => dispatcher.InvokeAsync<JsonObject?>(async () =>
        {
            switch (operation)
            {
                case "ready": return new JsonObject { ["accepted"] = true, ["trayPid"] = Environment.ProcessId };
                case "snapshot": return new JsonObject { ["snapshot"] = RuntimeSnapshotBuilder.CaptureJson(runtime) };
                case "runtime-command":
                    return await RuntimeCommandRouter.ExecuteAsync(runtime,
                        payload?["name"]?.GetValue<string>() ?? throw new ArgumentException("A runtime command is required."),
                        payload?["args"] as JsonObject ?? new(), cancel);
                case "quit":
                    // ResponseWritten supplies the exact successful flush barrier.
                    quitAfterReply = true;
                    return new JsonObject { ["accepted"] = true };
                default: throw new ArgumentException("Unknown UI request: " + operation);
            }
        }, cancel);
    public void Exit()
    {
        if (disposed || exiting) return;
        exiting = true; presentation.Stop(); exitingTask = ExitAsync();
    }
    private async Task ExitAsync()
    {
        try
        {
            await systemNotifications;
            await child.ShutdownAsync();
            foreach (var server in qa) server.Dispose();
            capsules?.Dispose(); widget?.Dispose(); nativeDay?.Dispose(); nativeMenu?.Dispose(); runtime.Dispose(); memory.Dispose(); disposed = true;
            TrayTrace.Log("Native host and UI completed coordinated exit");
            dispatcher.Stop();
        }
        catch (Exception error)
        {
            // Do not report a coordinated exit while a companion is still alive.
            TrayTrace.Log("Coordinated shutdown failed: " + error); Environment.ExitCode = 1;
            exiting = false; presentation.ResumeAfterFailedQuit();
        }
    }
    public void Dispose()
    {
        if (disposed) return;
        foreach (var server in qa) server.Dispose();
        runtime.SnapshotChanged -= PublishSnapshot; runtime.SettingsPreviewInvalidated -= PublishSnapshot; runtime.UpdateReleaseRequested -= OpenRelease;
        capsules?.Dispose(); widget?.Dispose(); nativeDay?.Dispose(); nativeMenu?.Dispose(); runtime.Dispose(); memory.Dispose(); disposed = true;
        // Ordinary exit uses ExitAsync. This final path also disconnects an owned child on startup/pump failure.
        _ = child.DisposeAsync();
    }
    private void StartQa()
    {
        string? token = options.Demo ? Environment.GetEnvironmentVariable("HALOBATTERY_SHELL_QA_TOKEN") :
            QaGuard.ProfileEnabled(options) ? Environment.GetEnvironmentVariable("HALOBATTERY_FEATURE_QA_TOKEN") : null;
        if (string.IsNullOrEmpty(token)) return;
        var server = new ShellQaServer(token, HandleQaAsync);
        server.ResponseWritten += () => { if (qaExitPending) { qaExitPending = false; Dispatch(Exit); } };
        qa.Add(server); TrayTrace.Log("Native shell diagnostics pipe=" + server.PipeName);
    }
    private async Task<JsonObject?> HandleQaAsync(JsonObject request, CancellationToken cancel)
    {
        string command = request["command"]?.GetValue<string>() ?? "snapshot";
        if (command == "process-memory") return NativeMemoryDiagnostics.Sample(child, request["collect"]?.GetValue<bool>() != false);
        if (command == "native-unsigned-update-check") return await CheckUnsignedUpdaterForQaAsync(cancel).ConfigureAwait(false);
        return await dispatcher.InvokeAsync<JsonObject?>(async () =>
        {
            if (!options.Demo && !command.StartsWith("feature-", StringComparison.Ordinal) && command is not ("snapshot" or "quit"))
                throw new ArgumentException("Only feature verification commands are available.");
            if (command is "quit" or "exit" or "feature-exit") { qaExitPending = true; return new JsonObject { ["Accepted"] = true }; }
            if(options.Demo && command=="toast-sample")
            {
                var item=BatteryToastEvent.FromJson(request);
                if(item!=null)
                {
                    capsules??=new(this);
                    capsules.Send(new(item.DeviceKey,item.EventKind,item.Status,item.DisplayName,item),"show",false);
                }
                return new(){["rendererPid"]=capsules?.RendererPid,["settingsPid"]=child.ProcessId};
            }
            if (options.Demo && command == "toast-history")
            {
                // Only synthetic device keys and silent messages are accepted by this QA route.
                string key = "toast-qa:" + Guid.Parse(request["sample"]!.GetValue<string>()).ToString("N");
                switch (request["action"]?.GetValue<string>())
                {
                    case "low" or "critical":
                        string kind = request["action"]!.GetValue<string>();
                        Notify(new(key, kind, "HaloBattery QA", kind, SuppressPopup: true));
                        break;
                    case "clear": ClearBatteryWarning(key); break;
                }
                await systemNotifications;
            }
            if (IsNativeQaCommand(command)) return HandleNativeQa(request);
            if (command == "snapshot" && !child.IsConnected)
                return new JsonObject { ["Pid"] = Environment.ProcessId, ["TrayPid"] = Environment.ProcessId,
                    ["UiPid"] = child.ProcessId, ["UiRunning"] = child.ProcessId.HasValue, ["UiLaunchCount"] = child.LaunchCount,
                    ["UiLastExitCode"] = child.LastExitCode, ["SettingsOpen"] = false, ["OwnedDays"] = 0,
                    ["RetiringDays"] = 0, ["Windows"] = new JsonArray(), ["Snapshot"] = RuntimeSnapshotBuilder.CaptureJson(runtime) };
            if (!child.IsConnected) await child.CallAsync("open", OpenPayload("none", null, null), cancel);
            var result = await child.CallAsync("qa", (JsonObject)request.DeepClone(), cancel) ?? new JsonObject();
            if (result.ContainsKey("LowSoundIntent"))
            { result["LowSoundIntent"] = lastLowSoundIntent; result["LowSoundIntentCount"] = lowSoundIntentCount; }
            result["TrayPid"] = Environment.ProcessId; result["UiPid"] = child.ProcessId;
            result["NativeUserInteractionCount"] = Interlocked.Read(ref nativeUserInteractionCount);
            result["UiLaunchCount"] = child.LaunchCount;
            if (command == "feature-memory")
            {
                result["TrayMemory"] = NativeMemoryDiagnostics.Sample(child, collect: false);
                result["MetricScope"] = "UI process; permanent tray counters and memory are in TrayMemory.";
            }
            return result;
        }, cancel);
    }
}

internal static class QaGuard
{
    internal static bool Enabled(TrayOptions options) => options.Demo && !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("HALOBATTERY_SHELL_QA_TOKEN")) || ProfileEnabled(options);
    internal static bool ProfileEnabled(TrayOptions options)
    {
        string? expected = Environment.GetEnvironmentVariable("HALOBATTERY_FEATURE_QA_PROFILE");
        string? output = Environment.GetEnvironmentVariable("HALOBATTERY_SHELL_QA_OUTPUT");
        if (options.ProfileDirectory is not { } profile || string.IsNullOrEmpty(expected) || string.IsNullOrEmpty(output) ||
            string.IsNullOrEmpty(Environment.GetEnvironmentVariable("HALOBATTERY_FEATURE_QA_TOKEN"))) return false;
        return string.Equals(Path.GetFullPath(profile), Path.GetFullPath(expected), StringComparison.OrdinalIgnoreCase) &&
            Path.GetFileName(profile).StartsWith("feature-profile-", StringComparison.Ordinal) &&
            Path.GetFullPath(profile).StartsWith(Path.TrimEndingDirectorySeparator(Path.GetFullPath(output)) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
    }
}
