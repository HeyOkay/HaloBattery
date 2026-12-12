using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.Json;
using System.Text.Json.Serialization;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Config;
using HaloBattery.Core.Diagnostics;
using HaloBattery.Core.History;
using HaloBattery.Core.Localization;
using HaloBattery.Core.Presentation;
using HaloBattery.Core.Providers;
using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Core.Rendering;
using HaloBattery.Core.Scheduling;
using HaloBattery.Tray.Notifications;
using HaloBattery.Tray.Lifecycle;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.UI.WindowsAndMessaging;

namespace HaloBattery.Tray.Shell;

public sealed record TrayOptions(bool Demo, string? ProfileDirectory = null, int? RunForSeconds = null, bool NoAnimation = false, string? ReportPath = null, bool Verbose = false, bool UiSmoke = false)
{
    public static TrayOptions Parse(string[] args)
    {
        bool demo = false, noAnimation = false, verbose = false, uiSmoke = false; string? profile = null, report = null; int? duration = null;
        var seen = new HashSet<string>(StringComparer.Ordinal);
        for (int i = 0; i < args.Length; i++)
        {
            string key = args[i];
            if (!seen.Add(key)) throw new ArgumentException("Duplicate argument: " + key);
            string Value()
            {
                if (++i >= args.Length || args[i].StartsWith("--", StringComparison.Ordinal)) throw new ArgumentException(key + " requires a value.");
                return args[i];
            }
            switch (key)
            {
                case "--demo-tray": demo = true; break;
                case "--verbose": verbose=true;break;
                case "--demo-ui-smoke": uiSmoke=true;break;
                case "--no-animation": noAnimation = true; break;
                case "--report": report = Path.GetFullPath(Value()); break;
                case "--profile-dir": profile = Path.GetFullPath(Value()); break;
                case "--run-for":
                    duration = int.Parse(Value(), CultureInfo.InvariantCulture);
                    if (duration is < 1 or > 86400) throw new ArgumentException("--run-for must be 1..86400 seconds.");
                    break;
                default: throw new ArgumentException("Unknown tray argument: " + key);
            }
        }
        if (report is not null && (!demo || duration is null)) throw new ArgumentException("--report requires --demo-tray and --run-for.");
        if(uiSmoke && (!demo || report is null))throw new ArgumentException("UI smoke requires --demo-tray --report.");
        return new(demo, profile, duration, noAnimation, report, verbose, uiSmoke);
    }
}

internal sealed class DemoProvider : IDeviceProvider
{
    public string Name => "demo";
    public IReadOnlyList<string> Diagnostics => ["Synthetic: no native devices opened."];
    public Task<IReadOnlyList<DeviceStatus>> PollAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult<IReadOnlyList<DeviceStatus>>([
            new("demo:mouse", "Demo mouse", 72, Kind: "mouse"),
            new("demo:headset", "Demo headset", 8, Kind: "headset"),
            new("demo:keyboard", "Demo keyboard", 46, Charging: true, Kind: "keyboard"),
        ]);
    }
}

/// <summary>Native in-process tray runtime. All visible surfaces are supplied by the unified WinUI host.</summary>
public sealed partial class TrayApplication : IDisposable
{
    private const string PlaceholderKey = "halobattery:idle";
    private readonly TrayOptions options;
    private readonly AppPaths paths;
    private readonly ConfigStore configStore;
    private readonly JsonObject config;
    private readonly TrayPreferences preferences;
    private readonly PollingSettingsSnapshot pollingSettings=new();
    private readonly BatteryHistory history;
    private readonly DayHistory dayHistory;
    private readonly Localizer localizer = new();
    private readonly IconRenderer renderer = new();
    private readonly NativeTrayHost icons;
    private NativeTrayHost window => icons;
    private readonly ModernLifecycleEvents lifecycle;
    private readonly TrayLifecycle lifecyclePolicy;
    private readonly ITrayPresentation presentation;
    private readonly IconAnimationCache animation;
    private bool suspended;
    private bool? requestedNativeSuspended,requestedNativeMaintenance;
    private readonly TrayTooltipCache tooltipCache=new();
    private readonly TrayThemeDetector themeDetector=new();
    private readonly TrayThemeMonitor themeMonitor;
    private readonly PollingCoordinator polling;
    private readonly Diagnostics.LiveDiagnosticsWriter diagnosticsWriter;
    private bool diagnosticsLifecycleRunning;
    private int diagnosticsLifecycleEvents;
    private readonly PlayStationProvider? playStationProvider;
    private readonly NativeNotificationState userState = new();
    private readonly BatteryNotificationManager notifications;
    private readonly NotificationOptions notificationOptions;
    private readonly WindowsAutostart autostart;
    private readonly CancellationTokenSource stop = new();
    private readonly Dictionary<string, DeviceStatus> statuses = new(StringComparer.Ordinal);
    private readonly Dictionary<string, (IconRenderOptions Icon, string Tooltip)> rendered = new(StringComparer.Ordinal);
    private readonly Dictionary<string, IconRenderOptions> animatedStates = new(StringComparer.Ordinal);
    private readonly HashSet<string> reportedErrors = new(StringComparer.Ordinal);
    private readonly List<string> smokeErrors = [];
    private readonly Stopwatch uptime = Stopwatch.StartNew();
    private int refreshRequested;
    private int maintenanceQueued;
    private bool lightTaskbar, disposed;
    private int pixels;
    private readonly TrayShellRecovery shellRecovery;
    private readonly PollPublicationBuffer publications = new();
    private readonly TrayClickPolicy clicks=new();
    public event Action? SnapshotChanged;
    public event Action? SettingsPreviewInvalidated;
    public event Action<TimeSpan>? TickIntervalChanged;
    public TimeSpan TickInterval { get; private set; }
    public AppPaths Paths => paths;
    public JsonObject Config => (JsonObject)config.DeepClone();
    public IReadOnlyList<DeviceStatus> Devices => polling.Snapshot.Statuses;
    public bool LightTaskbar => lightTaskbar;
    public bool Demo => options.Demo;
    public int RetainedTrayHIcons => icons.FrameStats.RetainedHIcons;
    public QaTimingSnapshot[] ProviderPollHeadTimings => polling.ProviderPollHeadTimings;
    public long FullscreenQueryCount => icons.FullscreenQueryCount;
    public uint FullscreenQueryThreadId => icons.FullscreenQueryThreadId;
    public long UiEnqueueOwnerCount => icons.UiEnqueueOwnerCount;
    public uint UiEnqueueOwnerThreadId => icons.UiEnqueueOwnerThreadId;
    public bool AutostartEnabled => autostart.Enabled;
    public DeviceStatus? FindTrayDevice(string key) => statuses.GetValueOrDefault(key);
    public string DeviceName(DeviceStatus status) => DisplayName(status);
    public BatteryDayData? DayCard(string key, bool light)
    {
        if (FindTrayDevice(key) is not { } status) return null;
        double now=DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()/1000d;
        return DayModelBuilder.Build(status with { Kind = DevicePresentationKind.Automatic(status) },DisplayName(status),dayHistory.TimelineSnapshot(key,now),
            options.Demo ? 22*3600 : history.SecondsLeft(key,status.Level),Language,light);
    }
    public void RenameDevice(string key,string name)
    {
        if(FindTrayDevice(key) is not { } device || !HaloBattery.Core.Presentation.TrayMenuModel.TryNormalizeName(name,out string normalized))return;
        SetDeviceSetting("names",key,normalized==device.Name?null:JsonValue.Create(normalized));
    }
    public string EstimatedTime(DeviceStatus status) => history.SecondsLeft(status.Key,status.Level) is double seconds ? localizer.FormatLeft(seconds,Language) : "";
    public IconRenderOptions PreviewOptions(string? key, int size = 16)
    {
        var device = Devices.FirstOrDefault(d => d.Key == key) ?? Devices.FirstOrDefault()
            ?? new DeviceStatus(PlaceholderKey, Tr("menu.no_devices"), Online:false);
        return preferences.RenderOptions(device.WithPowerState(),size,lightTaskbar,0);
    }


    /// <summary>Settings-only source-compatible 80px state; never changes tray/HICON rendering.</summary>
    public IconRenderOptions SettingsPreviewOptions(string? key, out string? customAssetId)
    {
        var available = SettingsDevices;
        var device = key is null ? available.FirstOrDefault() : available.FirstOrDefault(d => d.Key == key);
        if (device is null)
        {
            customAssetId = null;
            return new(null, Online: false, Size: 80, Kind: "", LightTaskbar: lightTaskbar,
                RingOnly: true, ClassicRing: preferences.Text("ring_style", "thin") == "classic");
        }
        double phase = Math.Floor(uptime.Elapsed.TotalSeconds * IconRenderer.ChargingFrames / IconRenderer.ChargingPeriodSeconds)
            % IconRenderer.ChargingFrames / IconRenderer.ChargingFrames;
        var result = preferences.RenderOptions(device, 80, lightTaskbar, phase);
        // Python phone_link_last_reported keeps the last reported arc visible.
        bool retainedPhone = device.Source == "phone_link" && device.UiMessage == "state.phone_link_last_reported"
            && device.Level is >= 0 and <= 100;
        if (retainedPhone) result = result with { Online = true };
        customAssetId = preferences.Flag("badges", true) && !result.Percentage && config["custom_icons"] is JsonObject custom
            && custom[device.Key] is JsonValue value && value.TryGetValue<string>(out string? asset) ? asset : null;
        if (customAssetId is not null) result = result with { RingOnly = false };
        return result;
    }

    public static IDisposable AcquireInstance(TrayOptions options) => ProbeInstanceGuard.Acquire(options.Demo ? _ =>
    {
        string profile=options.ProfileDirectory??Path.Combine(Path.GetTempPath(),"HaloBattery-Demo",Environment.ProcessId.ToString(CultureInfo.InvariantCulture));
        string identity=HaloBattery.Core.Interprocess.UserPipeEndpoint.ProfileKey(profile,HaloBattery.Core.Interprocess.UserPipeEndpoint.CurrentUserSid);
        var mutex = new Mutex(false, @"Local\HaloBattery_Demo_"+identity, out bool created);
        return (mutex, created);
    } : null);
    public TrayApplication(TrayOptions options, ITrayPresentation presentation, bool allowUpdateInstall = true, Action<string>? lowSoundOverride = null)
    {
        this.presentation = presentation;
        animation = new(renderer);
        this.options = options;
        paths = ProfileResolver.Resolve(new ProfileOptions
        {
            ExecutableDirectory = AppContext.BaseDirectory,
            HomeDirectory = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            AppDataDirectory = Environment.GetEnvironmentVariable("APPDATA"),
            Arguments = options.ProfileDirectory is null ? [] : ["--profile-dir", options.ProfileDirectory],
            WritableProbe = options.Demo ? _ => false : null,
        });
        if (options.Demo)
            paths = paths with { DataDirectory = options.ProfileDirectory ?? Path.Combine(Path.GetTempPath(), "HaloBattery-Demo", Environment.ProcessId.ToString(CultureInfo.InvariantCulture)) };
        diagnosticsWriter = new(paths.DiagnosticsPath, paths.LogPath);
        profileConfigExisted = File.Exists(paths.ConfigPath);
        if (!options.Demo) Directory.CreateDirectory(paths.DataDirectory);
        configStore = new(paths.ConfigPath, () => !options.Demo && !disposed);
        config = options.Demo ? ConfigStore.CreateDefaults() : configStore.Load(initializeLanguage: true);
        if (options.NoAnimation) config["animation"] = false;
        preferences = new(config);
        pollingSettings.Configure(config);
        selectedIcons = new(renderer,paths.DataDirectory,Path.Combine(AppContext.BaseDirectory,"Assets","IconifyRegistry"));
        history = new(options.Demo ? null : paths.HistoryPath, canWrite: () => !options.Demo && !disposed);
        if (!options.Demo) history.Load();
        dayHistory=new(options.Demo?null:paths.DayHistoryPath,canWrite:()=>!options.Demo&&!disposed);
        if(!options.Demo)dayHistory.Load(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()/1000d);
        else {
            double now=DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()/1000d;
            foreach(var device in new DemoProvider().PollAsync().GetAwaiter().GetResult())
                for(int i=36;i>=0;i--)dayHistory.Record(device.Key,Math.Clamp(device.Level!.Value+(device.Charging?-1:1)*i/4,0,100),device.Charging,true,now-i*300);
        }
        autostart = new(new RegistryAutostartStore(), Environment.ProcessPath!, profileDirectory: options.ProfileDirectory);
        pixels = SupportedPixels(NativeTrayShell.TrayPixels());
        themeMonitor = new(mode => themeDetector.Detect(mode, NativeTrayShell.LightTaskbar()),
            mode => themeDetector.NeedsMonitoring(mode), () => Volatile.Read(ref lightTaskbar),
            presentation.Dispatch, ApplyMonitoredTheme, error => presentation.Dispatch(() => { if (!disposed) Log(error); }));
        lightTaskbar = DetectTheme();
        icons = new(options.Verbose);
        try { presentation.BindDispatchOwner(icons.TryInvokeUiEnqueue); }
        catch { icons.Dispose(); throw; }
        lifecyclePolicy = new(window.TaskbarCreated);
        shellRecovery = new(ReadTaskbarMetrics, RestoreShell, Log);
        lifecycle = new(signal => presentation.Dispatch(() => OnLifecycle(signal)));
        lifecycle.Error += error => presentation.Dispatch(() => Log(error));
        notifications = new(userState, n => presentation.Notify(n), localizer);
        notificationOptions = new(Low: Integer("low", 20), FullAlert: Flag("full_alert", true),
            Notify: !options.Demo && Flag("notify", true), QuietFullscreen: Flag("quiet_fullscreen", true),
            Language: Language, LowFor: LowFor, DisplayName: DisplayName);
        List<PollRegistration> registrations = [];
        statusFile = new(paths.StatusPath, () => !options.Demo && !disposed);
        lowSounds = new(kind =>
        {
            try { if (lowSoundOverride is not null) lowSoundOverride(kind); else if (!options.Demo) NativeLowBatterySound.Play(kind); }
            catch (Exception error) { Log(error); }
        });
        var interval = TimeSpan.FromSeconds(Integer("interval", ConfigStore.DefaultPollIntervalSeconds));
        if (options.Demo) registrations.Add(new(new DemoProvider(), TimeSpan.FromSeconds(60)));
        else
        {
            foreach (var provider in ProviderRegistry.Create(new()
            {
                BluetoothEnabled = true,
                PlayStationFullMode = Flag("playstation_full_mode")
            }))
            {
                if (provider is PlayStationProvider playStation) playStationProvider = playStation;
                registrations.Add(new(provider, interval));
            }
        }
        // Merge notes are informational, not errors: they go to the log file only, never
        // to the smoke-test error list. The coordinator calls this under its lock, so only
        // enqueue here.
        polling = new(registrations, log: line => presentation.Dispatch(() => { if (!disposed) LogInfo(line); }));
        ApplyInitialProviderPreferences();
        InitializeUpdateService(allowUpdateInstall);
        polling.Updated += QueueSnapshot;
        window.Error += error => presentation.Dispatch(() => Log(error));
        window.Message += (message, wParam, lParam) =>
        {
            Interlocked.Increment(ref Diagnostics.TrayRuntimeMetrics.UiMessageDispatches);
            // Preserve the Shell event's time, not the later XAML-dispatch time:
            // paired releases/SELECT and double-click classification depend on it.
            int nativeMessageTime = GetMessageTime();
            presentation.Dispatch(() => OnMessage(message, wParam, lParam, nativeMessageTime));
        };
        window.Maintenance += () =>
        {
            if (Interlocked.CompareExchange(ref maintenanceQueued, 1, 0) != 0) return;
            presentation.Dispatch(() => { try { Tick(); } finally { Volatile.Write(ref maintenanceQueued, 0); } });
        };
        if (options.Demo)
            foreach (var status in new DemoProvider().PollAsync().GetAwaiter().GetResult()) statuses[status.Key] = status;
        Draw();
        if(options.Demo)
        {
            var metrics=NativeTrayShell.TaskbarMetrics();
            using var diagnosticIcon=renderer.RenderHIcon(preferences.RenderOptions(statuses.Values.First(),pixels,lightTaskbar,0));
            var inspection=diagnosticIcon.Inspect();
            Diagnostics.TrayTrace.Log($"startup taskbarDpi={metrics.Dpi} HICON={inspection.Width}x{inspection.Height}px method={SafeHIcon.CreationMethod} partialAlpha={inspection.SemitransparentPixels} zeroMask={inspection.ZeroMask}");
        }
        UpdateTimer();
        RefreshVisuals(); // If Explorer is not ready yet, the existing Tick retries.
        try { lifecycle.Start(); diagnosticsLifecycleRunning = true; } catch (Exception error) { Log(error); }
        themeMonitor.Start();
        if (options.Demo) _ = PumpOnceAsync(); // Populate Settings once; synthetic values do not change in idle.
        else { updateService?.StartScheduler(); _ = PollLoopAsync(); }
    }
    private static int SupportedPixels(int size) => size <= 16 ? 16 : size <= 20 ? 20 : size <= 24 ? 24 : 32;
    private bool Flag(string key, bool fallback = false) => preferences.Flag(key, fallback);
    private int Integer(string key, int fallback) => preferences.Integer(key, fallback);
    private string Language => preferences.Text("language", "en");
    private string Tr(string key) => localizer.Translate(key, Language);
    private string DisplayName(DeviceStatus status) => preferences.Name(status);
    private int LowFor(DeviceStatus status) => preferences.Low(status);
    private bool DetectTheme() => themeMonitor.ReadNow(preferences.Text("icon_theme", "auto"));
    private void UpdateTimer()
    {
        // Frames belong exclusively to the native window's WM_TIMER. Wake XAML
        // only for actual pending notification/rebind work, never empty ticks.
        bool nextSuspended=suspended || !Flag("animation", true);
        bool nextMaintenance=options.RunForSeconds.HasValue || notifications.HeldCount > 0 || heldUpdates.Count > 0 || shellRecovery.Pending;
        if(requestedNativeSuspended!=nextSuspended){icons.SetSuspended(nextSuspended);requestedNativeSuspended=nextSuspended;}
        if(requestedNativeMaintenance!=nextMaintenance){icons.SetMaintenanceNeeded(nextMaintenance);requestedNativeMaintenance=nextMaintenance;}
        var interval=TimeSpan.FromSeconds(1);
        if(TickInterval!=interval){TickInterval=interval;TickIntervalChanged?.Invoke(interval);}
    }
    private async Task PollLoopAsync()
    {
        double lastQuietPoll = double.NegativeInfinity;
        try
        {
            while (!stop.IsCancellationRequested)
            {
                bool quiet = pollingSettings.QuietFullscreen && icons.QueryFullscreenState();
                bool refresh = Interlocked.Exchange(ref refreshRequested, 0) != 0;
                // #604: a game going full screen stops the receiver refresh polls at once,
                // not at the next scheduled poll (halo_battery.pyw configure(refresh=...)).
                polling.SetRefreshEnabled(!quiet);
                if (!quiet || refresh || uptime.Elapsed.TotalSeconds - lastQuietPoll >= 300)
                {
                    _ = PumpOnceAsync(); // Per-slot leases bound concurrency; one slow provider never delays admission for peers.
                    lastQuietPoll = uptime.Elapsed.TotalSeconds;
                }
                await Task.Delay(TimeSpan.FromSeconds(1), stop.Token).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
        catch (Exception error) { presentation.Dispatch(() => Log(error)); }
    }
    private async Task PumpOnceAsync()
    {
        try { await polling.PollOnceAsync(cancellationToken: stop.Token).ConfigureAwait(false); }
        catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
        catch (ObjectDisposedException) when (stop.IsCancellationRequested) { }
        catch (Exception error) { presentation.Dispatch(() => Log(error)); }
    }
    private void QueueSnapshot(PollSnapshot snapshot)
    {
        if (!publications.Add(snapshot, polling.SnapshotIfNewerThan(snapshot.Revision) ?? snapshot)) return;
        presentation.Dispatch(() =>
        {
            var latest = publications.Take();
            if (latest is not null && !disposed) Apply(latest);
        });
    }
    private void Apply(PollSnapshot snapshot)
    {
        foreach (var pair in snapshot.ProviderNamesByDeviceKey) deviceOwners[pair.Key] = pair.Value;
        if (snapshot.Aliases.Count > 0)
        {
            if (DeviceKeyMigration.Apply(config, snapshot.Aliases) && !options.Demo) configStore.Save(config);
            if (history.MigrateDeviceKeys(snapshot.Aliases)) history.Save(force: true);
            if (dayHistory.MigrateDeviceKeys(snapshot.Aliases)) dayHistory.Save(true, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() / 1000d);
        }
        foreach (var error in snapshot.Errors.Values)
            if (reportedErrors.Add(error)) { if (reportedErrors.Count > 128) reportedErrors.Clear(); Log(error); }
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var freshStatuses = new List<DeviceStatus>();
        foreach (var reported in snapshot.Statuses)
        {
            // with_power_state (#569): full at a live charging 100 %, never charging while asleep.
            var status = reported.WithPowerState();
            if (!StatusEnabled(status, snapshot)) continue;
            if(snapshot.FreshKeys.Contains(status.Key))dayHistory.Observe(status,DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()/1000d);
            if (preferences.Hidden(status.Key)) continue;
            seen.Add(status.Key); statuses[status.Key] = status;
            notifications.Observe(status);
            if (snapshot.FreshKeys.Contains(status.Key) && !status.PollingStale && !status.PollingPaused)
            {
                history.Record(status.Key, status.Level, status.Charging, status.Online, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() / 1000d, status.IsCoarseReading);
                freshStatuses.Add(status);
            }
            else if (status.PollingStale || status.PollingPaused || !status.Online) notifications.BreakChargeContinuity(status.Key);
        }
        foreach (string key in statuses.Keys.Where(k => !seen.Contains(k)).ToArray())
        {
            notifications.Forget(key); lowSounds.Forget(key);
            if (preferences.RetainMissing(key) && StatusEnabled(statuses[key], snapshot)) statuses[key] = statuses[key] with { Online = false, Charging = false, PollingStale = false };
            else statuses.Remove(key);
        }
        Draw();
        animation.RetainStates(animatedStates.Values);
        foreach (var status in freshStatuses)
        {
            try { notifications.Process(status, CurrentNotificationOptions()); } catch (Exception error) { Log(error); }
            lowSounds.Process(status, LowFor(status), Flag("low_sound"), uptime.Elapsed.TotalSeconds);
        }
        foreach (string key in deviceOwners.Keys.Where(key => !statuses.ContainsKey(key) && !snapshot.Statuses.Any(status => status.Key == key) && !preferences.Hidden(key)).ToArray()) deviceOwners.Remove(key);
        TryWriteStatus();
        UpdateTimer();
        TrySaveHistory();
        SnapshotChanged?.Invoke();
    }
    private void Draw(bool force = false)
    {
        var wanted = statuses.Count == 0 ? new[] { new DeviceStatus(PlaceholderKey, Tr("menu.no_devices"), Online: false) } : statuses.Values.ToArray();
        foreach (var entry in icons.Entries.Where(e => !wanted.Any(s => s.Key == e.Key)).ToArray())
        { icons.Remove(entry.Key); tooltipCache.Remove(entry.Key); rendered.Remove(entry.Key); renderedSelections.Remove(entry.Key); animatedStates.Remove(entry.Key); }
        var activeCustom = new List<(string Id,IconRenderOptions Options)>();
        foreach (var status in wanted)
        {
            try
            {
                var renderOptions = preferences.RenderOptions(status, pixels, lightTaskbar, 0);
                string? selectedAsset = SelectedAsset(status.Key,renderOptions);
                if(selectedAsset is not null)renderOptions=renderOptions with {RingOnly=false};
                string left = Flag("time_left", true) && TrayTooltipCache.UsesEta(status) && history.SecondsLeft(status.Key, status.Level) is double seconds ? localizer.FormatLeft(seconds, Language) : "";
                string tooltip = status.Key == PlaceholderKey ? Tr("menu.no_devices") : tooltipCache.Get(localizer,status,DisplayName(status),left,Language);
                var desired = (renderOptions, tooltip);
                // icon_render_state (#569): a fully charged device shows a steady ring.
                bool animate = renderOptions.Charging && renderOptions.Online && !status.Full && Flag("animation", true);
                if(selectedAsset is not null && animate)activeCustom.Add((selectedAsset,renderOptions));
                if (!force && rendered.TryGetValue(status.Key, out var previous) && previous == desired && renderedSelections.GetValueOrDefault(status.Key)==(selectedAsset??"")) continue;
                if (animate)
                {
                    Interlocked.Increment(ref Diagnostics.TrayRuntimeMetrics.AnimationStatePublications);
                    var state = renderOptions;
                    animatedStates[status.Key] = state;
                    var frames = selectedAsset is not null ? selectedIcons.Frames(state,selectedAsset) : new SafeHIcon[IconRenderer.ChargingFrames];
                    if(selectedAsset is null)for (int i = 0; i < frames.Length; i++) frames[i] = animation.GetHIconAt(state, i);
                    if (icons.UpdateAnimated(status.Key, tooltip, frames)) {rendered[status.Key] = desired;renderedSelections[status.Key]=selectedAsset??"";}
                    else rendered.Remove(status.Key);
                }
                else
                {
                    animatedStates.Remove(status.Key);
                    Interlocked.Increment(ref Diagnostics.TrayRuntimeMetrics.StaticIconRenders);
                    using var icon = selectedAsset is null ? renderer.RenderHIcon(renderOptions) : selectedIcons.Render(renderOptions,selectedAsset);
                    if (icons.UpdateStatic(status.Key, tooltip, icon)) {rendered[status.Key] = desired;renderedSelections[status.Key]=selectedAsset??"";}
                    else rendered.Remove(status.Key);
                }
            }
            catch (Exception error) { Log(error); }
        }
        selectedIcons.Retain(activeCustom);
    }
    private NotificationOptions CurrentNotificationOptions() => notificationOptions with
    { Low = Integer("low",20), FullAlert = Flag("full_alert",true), Notify = !options.Demo && Flag("notify",true), QuietFullscreen = Flag("quiet_fullscreen",true), Language = Language };
    private void DispatchSingleClick(string key)
    {
        if(disposed||icons.Entries.FirstOrDefault(e=>e.Key==key) is not {} entry)return;
        var status=statuses.GetValueOrDefault(key)??new(key,Tr("menu.no_devices"),Online:false);
        var view=new TrayDeviceView(key,DisplayName(status),localizer.DeviceState(status,language:Language),status.Level,status.Charging,status.Online,DevicePresentationKind.Automatic(status));
        if(IconRectangle(entry) is {} anchor)presentation.ShowFlyout(view,anchor);
    }
    private void OnMessage(uint message, nuint wParam, nint lParam, int nativeMessageTime)
    {
        if(disposed)return;
        switch (DeviceEvents.Classify(message, wParam))
        {
            case DeviceEvents.Device: lifecycle.DeviceChanged(); return;
            case DeviceEvents.Resume: lifecycle.Resumed(); return;
        }
        if (message == 0x0016 && wParam != 0) { presentation.Exit(); return; }
        if (lifecyclePolicy.Message(message) == TrayLifecycleAction.ExplorerRestarted)
        {
            Diagnostics.TrayTrace.Log("Shell TaskbarCreated received; rebind desired entries");
            // Native owner has already reset/re-registered its handles. This
            // acknowledgement is idempotent and only refreshes DPI/theme data.
            icons.ExplorerRestarted(); RefreshVisuals();
        }
        else if (lifecyclePolicy.Message(message) == TrayLifecycleAction.Redraw)
        {
            Diagnostics.TrayTrace.Log($"Shell metrics invalidated message=0x{message:x}");
            RefreshVisuals();
        }
        else if (message == TrayWindow.CallbackMessage)
        {
            uint id = (uint)((ulong)lParam >> 16) & 0xFFFF;
            uint action = (uint)lParam & 0xFFFF;
            if(action is 0x201 or 0x202 or 0x203 or 0x204 or 0x205 or 0x206 or 0x7b or 0x400 or 0x401) Diagnostics.TrayTrace.Log($"tray click action=0x{action:x} id={id} point=({(short)((ulong)wParam&65535)},{(short)(((ulong)wParam>>16)&65535)})");
            if (icons.Find(id) is not { } entry) { Diagnostics.TrayTrace.Log("unknown tray callback identity");return; }
            var status = statuses.GetValueOrDefault(entry.Key) ?? new(entry.Key, Tr("menu.no_devices"), Online:false);
            var view = new TrayDeviceView(entry.Key, DisplayName(status), localizer.DeviceState(status, language:Language), status.Level, status.Charging, status.Online, DevicePresentationKind.Automatic(status));
            long eventTime=TrayClickPolicy.UnwrapMessageTime(nativeMessageTime,Environment.TickCount64);
            var click=clicks.Handle(entry.Key,action,eventTime,GetDoubleClickTime());
            if(action is 0x007b) {if(IconRectangle(entry) is { } menuAnchor)presentation.ShowContextMenu(view,menuAnchor);return;}
            if(click==TrayClickAction.Settings)
            {
                Diagnostics.TrayTrace.Log("WM_LBUTTONDBLCLK/double-release -> Settings "+entry.Key);presentation.ShowSettings(view);
            }
            // Dispatch on the same callback, with no timer/double-click wait.
            // The classifier still consumes paired NIN_SELECT/trailing releases.
            else if(click==TrayClickAction.Flyout)DispatchSingleClick(entry.Key);
        }
    }
    private void OnLifecycle(LifecycleSignal signal)
    {
        if (disposed) return;
        diagnosticsLifecycleEvents++;
        switch (lifecyclePolicy.Signal(signal))
        {
            case TrayLifecycleAction.Redraw: RefreshVisuals(); break;
            case TrayLifecycleAction.DevicesChanged: RequestRefresh(); break;
            case TrayLifecycleAction.Suspend: suspended=true; polling.Suspend(); notifications.ResetContinuity(); TrySaveHistory(true); UpdateTimer(); break;
            case TrayLifecycleAction.Resume: suspended=false; polling.Resume(); RequestRefresh(); notifications.ResetContinuity(); RefreshVisuals(); UpdateTimer(); break;
        }
    }
    public void Tick()
    {
        Interlocked.Increment(ref Diagnostics.TrayRuntimeMetrics.UiTicks);
        if (disposed) return;
        double seconds = uptime.Elapsed.TotalSeconds;
        if (options.RunForSeconds is int duration && seconds >= duration) { presentation.Exit(); return; }
        shellRecovery.Tick(uptime.ElapsedMilliseconds);
        if (notifications.HeldCount > 0) notifications.FlushHeld(CurrentNotificationOptions());
        FlushHeldUpdates();
        UpdateTimer();
    }
    private static TrayShellMetrics? ReadTaskbarMetrics()
    {
        if(NativeTrayShell.TryTaskbarMetrics(out var metrics))return metrics;
        Diagnostics.TrayTrace.Log("Shell metrics unavailable; retain last valid icon size and retry on the existing Tick");
        return null;
    }
    private void RefreshVisuals()
    {
        shellRecovery.Request(uptime.ElapsedMilliseconds);
        shellRecovery.Tick(uptime.ElapsedMilliseconds);
        UpdateTimer();
    }
    private bool RestoreShell(TrayShellMetrics metrics)
    {
        int currentPixels=SupportedPixels(metrics.Pixels);
        bool currentTheme=DetectTheme();
        // A broadcast invalidates our measurement, not the already-correct
        // pixels. Unrelated setting changes must not page Skia/rendering back
        // into RAM. Missing registrations still take the recovery path.
        if(currentPixels==pixels && currentTheme==lightTaskbar
            && icons.RegisteredCount>0 && icons.RegisteredCount==icons.Entries.Count)return true;
        if(currentPixels!=pixels || currentTheme!=lightTaskbar)
        {
            // Geometry/renderer are unchanged. Only discard frames of the old
            // physical size/theme, once new metrics are actually available.
            animation.Clear(); selectedIcons.ClearFrames();animatedStates.Clear();
        }
        pixels=currentPixels;lightTaskbar=currentTheme;rendered.Clear();
        Draw(true);UpdateTimer();
        SettingsPreviewInvalidated?.Invoke();
        bool restored=icons.RegisteredCount>0 && icons.RegisteredCount==icons.Entries.Count;
        Diagnostics.TrayTrace.Log($"Shell rebind dpi={metrics.Dpi} pixels={pixels} taskbar=0x{metrics.Window:x} monitor=0x{metrics.Monitor:x} source={metrics.Source} registered={icons.RegisteredCount}/{icons.Entries.Count} animated={animatedStates.Count} tickMs={TickInterval.TotalMilliseconds} restored={restored}");
        return restored;
    }
    public void RequestRefresh() { polling.RequestRefresh(); Interlocked.Exchange(ref refreshRequested, 1); if(options.Demo)_=PumpOnceAsync(); }
    public TrayAnchor? AnchorFor(string key) => icons.Entries.FirstOrDefault(e=>e.Key==key) is { } entry ? IconRectangle(entry) : null;
    // Integration QA traverses the actual hidden WndProc and version-4 identity;
    // this is not physical mouse input and is available only in the synthetic smoke run.
    public unsafe void ReplayCallbackForSmoke(string key,uint action)
    {
        if(!options.Demo||!options.UiSmoke)throw new InvalidOperationException("Callback replay is restricted to demo UI smoke.");
        var entry=icons.Entries.First(e=>e.Key==key);
        var anchor=IconRectangle(entry)??throw new InvalidOperationException("No real registered icon rectangle.");
        nuint point=(nuint)((uint)(ushort)((anchor.Left+anchor.Right)/2)|((uint)(ushort)((anchor.Top+anchor.Bottom)/2)<<16));
        if(!NativePostMessage((nint)window.Handle.Value,TrayWindow.CallbackMessage,point,(nint)((entry.Id<<16)|(action&0xffff))))
            throw new System.ComponentModel.Win32Exception(System.Runtime.InteropServices.Marshal.GetLastWin32Error());
    }
    [System.Runtime.InteropServices.DllImport("user32.dll",EntryPoint="PostMessageW",SetLastError=true)]
    [return:System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)]
    private static extern bool NativePostMessage(nint hwnd,uint message,nuint wparam,nint lparam);
    private unsafe TrayAnchor? IconRectangle(TrayEntry entry)
    {
        var identity=new Windows.Win32.UI.Shell.NOTIFYICONIDENTIFIER {cbSize=(uint)sizeof(Windows.Win32.UI.Shell.NOTIFYICONIDENTIFIER),hWnd=icons.GetIconOwner(entry.Key),uID=TrayShellIdentity.SharedUid};
        int hr=PInvoke.Shell_NotifyIconGetRect(in identity,out var rectangle).Value;
        string source="hwnd+uid";
        if(hr>=0&&rectangle.right>rectangle.left&&rectangle.bottom>rectangle.top) {
            Diagnostics.TrayTrace.Log($"anchor Shell_NotifyIconGetRect/{source} id={entry.Id} rect={rectangle.left},{rectangle.top},{rectangle.right},{rectangle.bottom}");
            return new(rectangle.left,rectangle.top,rectangle.right,rectangle.bottom);
        }
        // A cursor anchor is permitted only while this click is inside the visible overflow panel.
        var overflow=PInvoke.FindWindow("NotifyIconOverflowWindow",null);
        if(!overflow.IsNull&&NativeIsWindowVisible((nint)overflow.Value)&&NativeGetWindowRect((nint)overflow.Value,out var bounds)&&PInvoke.GetCursorPos(out var point)
            &&point.X>=bounds.Left&&point.X<bounds.Right&&point.Y>=bounds.Top&&point.Y<bounds.Bottom) {
            Diagnostics.TrayTrace.Log($"anchor overflow-cursor id={entry.Id} hr=0x{hr:x}");return new(point.X,point.Y,point.X+1,point.Y+1);
        }
        Diagnostics.TrayTrace.Log($"anchor unavailable id={entry.Id} hr=0x{hr:x}; no guessed cursor fallback");return null;
    }
    [System.Runtime.InteropServices.DllImport("user32.dll")]private static extern uint GetDoubleClickTime();
    [System.Runtime.InteropServices.DllImport("user32.dll")]private static extern int GetMessageTime();
    [System.Runtime.InteropServices.DllImport("user32.dll",EntryPoint="IsWindowVisible")]private static extern bool NativeIsWindowVisible(nint window);
    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]private struct NativeRect {public int Left,Top,Right,Bottom;}
    [System.Runtime.InteropServices.DllImport("user32.dll",EntryPoint="GetWindowRect")]private static extern bool NativeGetWindowRect(nint window,out NativeRect rectangle);
    public void SetSetting(string key, JsonNode? value) => ApplyGlobalSetting(key, value);
    public void SetDeviceSetting(string map, string key, JsonNode? value)
    {
        string field = map switch
        {
            "names" => value is null ? "reset_name" : "name", "lows" => "low_override", "hidden" => "hidden",
            "icons" => "pictogram", "controller_brands" => "brand", "controller_colors" => "brand_color",
            _ => throw new ArgumentException("Invalid device setting.")
        };
        if (map == "hidden" && value is null) value = JsonValue.Create(false);
        if (map == "icons" && value is null) value = JsonValue.Create("");
        if (map == "controller_brands" && value is null) value = JsonValue.Create("default");
        if (map == "controller_colors" && value is null) value = JsonValue.Create(false);
        SetDevicePreference(key, field, value);
    }
    public void SetAutostart(bool enabled)
    {
        if (options.Demo) throw new InvalidOperationException("Autostart is disabled in demo.");
        if (!autostart.SetEnabled(enabled)) throw new IOException("Autostart requires a permanent application folder.");
        SnapshotChanged?.Invoke();
    }
    public void WriteDiagnostics(bool open = true)
    {
        if (disposed || stop.IsCancellationRequested) return;
        _ = ObserveDiagnosticsAsync(GenerateDiagnosticsAsync(open,stop.Token));
    }
    public async Task<string> GenerateDiagnosticsAsync(bool open = false,CancellationToken cancel = default)
    {
        ObjectDisposedException.ThrowIf(disposed,this);
        cancel.ThrowIfCancellationRequested();
        // This method is dispatched by the tray/Settings UI. Capture those owned
        // values here; the worker never touches config, statuses or UI services.
        var snapshot = polling.Snapshot;
        var theme = new[] { $"taskbar icons: {pixels} physical pixels", $"Windows taskbar theme: {(NativeTrayShell.LightTaskbar() ? "light" : "dark")}" };
        var context = new DiagnosticsContext
        {
            Version = HaloBattery.Core.Metadata.ApplicationVersion.Current, Timestamp = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
            Results = statuses.Values.ToArray(), DataFolder = paths.DataDirectory, Portable = paths.Portable,
            Settings = config, HistoryLines = history.Report(), LightTaskbar = lightTaskbar,
            FullScreenAppRunning = userState.FullscreenAppRunning(), HeldNotifications = notifications.HeldCount,
            DisabledProviders = preferences.Disabled, StatusPath = paths.StatusPath,
            WindowEvents = new(diagnosticsLifecycleRunning, diagnosticsLifecycleEvents), ThemeReport = () => theme,
            Providers = snapshot.Diagnostics,
        };
        await diagnosticsWriter.RequestAsync(context, open, cancel).ConfigureAwait(false);
        return await File.ReadAllTextAsync(paths.DiagnosticsPath,cancel).ConfigureAwait(false);
    }
    private async Task ObserveDiagnosticsAsync(Task operation)
    {
        try { await operation.ConfigureAwait(false); }
        catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
        catch (Exception error)
        {
            if (!stop.IsCancellationRequested) presentation.Dispatch(() => { if (!disposed && !stop.IsCancellationRequested) Log(error); });
        }
    }
    private void TrySaveHistory(bool force = false)
    { try { history.Save(force);dayHistory.Save(force,DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()/1000d); } catch (Exception error) when (error is IOException or UnauthorizedAccessException) { Log(error); } }
    private void Log(Exception error)
        => Log(error.ToString());
    private void LogInfo(string line)
    {
        Trace.WriteLine(line); Diagnostics.TrayTrace.Log(line);
        if (options.Demo) return;
        try { Directory.CreateDirectory(paths.DataDirectory); File.AppendAllText(paths.LogPath, $"{DateTimeOffset.Now:O} {line}\n", new UTF8Encoding(false)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Trace.WriteLine(e); }
    }
    private void Log(string error)
    {
        Trace.WriteLine(error); Diagnostics.TrayTrace.Log(error);
        if (smokeErrors.Count < 32) smokeErrors.Add(error);
        if (options.Demo) return;
        try { Directory.CreateDirectory(paths.DataDirectory); File.AppendAllText(paths.LogPath, $"{DateTimeOffset.Now:O} [Tray] {error}\n", new UTF8Encoding(false)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Trace.WriteLine(e); }
    }
    public void Dispose()
    {
        if (disposed) return;
        StopSettingsParity();
        shellRecovery.Dispose();stop.Cancel(); diagnosticsWriter.Dispose(); lifecycle.Dispose(); polling.Updated -= QueueSnapshot; polling.Dispose();
        TrySaveHistory(true);
        try
        {
        if (options.ReportPath is not null)
        {
            using var process = Process.GetCurrentProcess();
            var report = new TraySmokeReport(icons.RegisteredCount, icons.SuccessfulUpdates, pixels,
                uptime.Elapsed.TotalSeconds, process.WorkingSet64, process.PrivateMemorySize64, process.HandleCount, smokeErrors.ToArray());
            Directory.CreateDirectory(Path.GetDirectoryName(options.ReportPath)!);
            File.WriteAllText(options.ReportPath, JsonSerializer.Serialize(report, TraySmokeJsonContext.Default.TraySmokeReport), new UTF8Encoding(false));
        }
        }
        finally
        {
            disposed = true;
            try { icons.Dispose(); }
            finally { animation.Dispose(); selectedIcons.Dispose(); renderer.Dispose(); stop.Dispose(); }
        }
    }
}

internal sealed record TraySmokeReport(int RegisteredIcons, long SuccessfulUpdates, int Pixels, double ElapsedSeconds,
    long WorkingSetBytes, long PrivateBytes, int Handles, string[] Errors);
[JsonSerializable(typeof(TraySmokeReport))]
internal partial class TraySmokeJsonContext : JsonSerializerContext;
