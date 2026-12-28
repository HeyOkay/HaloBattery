using System.Globalization;
using System.Text.Json.Nodes;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Config;
using HaloBattery.Core.Metadata;
using HaloBattery.Core.Presentation;
using HaloBattery.Core.Rendering;
using HaloBattery.Core.Scheduling;
using HaloBattery.Core.Updates;
using HaloBattery.Tray.Notifications;

namespace HaloBattery.Tray.Shell;

public sealed partial class TrayApplication
{
    private readonly Dictionary<string, string> deviceOwners = new(StringComparer.Ordinal);
    private readonly Dictionary<string, UpdateNotice> heldUpdates = new(StringComparer.Ordinal);
    private readonly StatusFileWriter statusFile;
    private readonly LowBatterySoundScheduler lowSounds;
    private ApplicationUpdateService? updateService;
    public event Action<Uri>? UpdateReleaseRequested;
    public ApplicationUpdateSnapshot UpdateSnapshot => updateService?.Snapshot ?? new("", null, false, "idle", "", null, "");
    public Task<ApplicationUpdateSnapshot> CheckUpdateAsync() => (updateService ?? throw new InvalidOperationException("Updater is unavailable.")).CheckAsync(true, stop.Token);
    public Task<bool> StartUpdateAsync() => (updateService ?? throw new InvalidOperationException("Updater is unavailable.")).StartUpdateAsync(stop.Token);

    public IReadOnlyList<DeviceStatus> SettingsDevices
    {
        get
        {
            var snapshot = polling.Snapshot;
            var result = new Dictionary<string, DeviceStatus>(StringComparer.Ordinal);
            // Settings shows the tray's power states (with_power_state, #569).
            foreach (var status in snapshot.Statuses)
                if (StatusEnabled(status, snapshot)) result[status.Key] = status.WithPowerState();
            foreach (var status in statuses.Values)
                if (status.Key != PlaceholderKey && StatusEnabled(status, snapshot)) result.TryAdd(status.Key, status);
            if (config["hidden"] is JsonObject hidden)
                foreach (var pair in hidden)
                {
                    if (result.ContainsKey(pair.Key)) continue;
                    string name = pair.Value is JsonValue value && value.TryGetValue<string>(out string? saved) ? saved ?? pair.Key : pair.Value?.ToString() ?? "None";
                    result[pair.Key] = new(pair.Key, name, Online: false);
                }
            return result.Values.OrderBy(DisplayName, StringComparer.OrdinalIgnoreCase).ToArray();
        }
    }
    public string SettingsDescription(DeviceStatus status) => localizer.DeviceState(status, SettingsEstimate(status, Language), Language);
    private string SettingsEstimate(DeviceStatus status, string language)
    {
        if (!Flag("time_left", true) || status.Approx.Length > 0 || !status.ChargingKnown) return "";
        return history.SecondsLeft(status.Key, status.Level) is double seconds ? localizer.FormatLeft(seconds, language) : "";
    }
    private bool StatusEnabled(DeviceStatus status, PollSnapshot snapshot)
    {
        string? owner = snapshot.ProviderNamesByDeviceKey.GetValueOrDefault(status.Key) ?? deviceOwners.GetValueOrDefault(status.Key);
        if (owner == "bluetooth") return Flag("bluetooth", true);
        if (owner is not null && preferences.Disabled.Contains(owner)) return false;
        return owner is not null || !((status.Source == "bluetooth" || status.Key.StartsWith("bt:", StringComparison.Ordinal)) && !Flag("bluetooth", true));
    }
    public void SetProviderEnabled(string name, bool enabled)
    {
        if (!SettingsParityCatalog.IsFamily(name)) throw new ArgumentException("Provider is not available for normal polling.");
        // Opt-in types (the experimental earbud readers, #40) are turned on in enabled_providers.
        CommitSettings(ProviderPolicy.WithProvider(config, name, enabled));
        polling.SetProviderEnabled(name, enabled);
        if (!enabled) RemoveProviderDevices(name);
        Apply(polling.Snapshot with { FreshKeys = new HashSet<string>() });
        RequestRefresh();
    }
    private void RemoveProviderDevices(string provider)
    {
        foreach (string key in statuses.Keys.Where(key => deviceOwners.GetValueOrDefault(key) == provider).ToArray())
        { statuses.Remove(key); notifications.Forget(key); lowSounds.Forget(key); tooltipCache.Remove(key); }
    }
    public void SetDevicePreference(string key, string field, JsonNode? value)
    {
        var change = DevicePreferenceEditor.Apply(config, SettingsDevices, key, field, value);
        if (!change.Changed) return;
        CommitSettings(change.Settings);
        if (change.ResetLow) { notifications.ResetLow(key); lowSounds.Forget(key); }
        if (change.ClearCustom) { selectedIcons.Invalidate(); renderedSelections.Clear(); }
        Apply(polling.Snapshot with { FreshKeys = new HashSet<string>() });
        if (field == "hidden") RequestRefresh(); // Python hide/unhide wakes discovery, including a saved offline device.
        animation.Clear(); selectedIcons.ClearFrames(); rendered.Clear(); Draw(true);
        SettingsPreviewInvalidated?.Invoke(); SnapshotChanged?.Invoke();
    }
    public void SetIconContent(string mode)
    {
        CommitSettings(DevicePreferenceEditor.IconContent(config, mode));
        RefreshSettingsPresentation();
    }
    public void ConsumeCachedWhatsNewNotes()
    {
        if (!config.ContainsKey("whats_new_notes")) return;
        var next = (JsonObject)config.DeepClone();
        next.Remove("whats_new_notes");
        CommitSettings(next);
    }
    private void CommitSettings(JsonObject next)
    {
        if (disposed || !SettingsConfigTransaction.TryCommit(config, next, SaveSettings))
            throw new IOException("Config save failed.");
        pollingSettings.Configure(config);
    }
    private void RefreshSettingsPresentation()
    {
        animation.Clear(); selectedIcons.ClearFrames(); rendered.Clear();
        Draw(true); UpdateTimer(); RequestRefresh(); TryWriteStatus();
        SettingsPreviewInvalidated?.Invoke(); SnapshotChanged?.Invoke();
    }
    private void ApplyInitialProviderPreferences()
    {
        foreach (string name in preferences.Disabled) polling.SetProviderEnabled(name, false);
        polling.SetProviderEnabled("bluetooth", Flag("bluetooth", true));
    }
    private void ApplyGlobalSetting(string key, JsonNode? value)
    {
        if (!ConfigStore.IsValidSetting(key, value) || key is ProviderPolicy.DisabledKey or ProviderPolicy.EnabledKey or "widget_order") throw new ArgumentException("Invalid setting: " + key);
        if (key == "icon_theme" && (value is not JsonValue theme || !theme.TryGetValue<string>(out string? name) || name is not ("auto" or "white" or "black" or "windows" or "topbar")))
            throw new ArgumentException("Invalid icon theme.");
        if (key == RingColorSettings.ModeKey && (value is not JsonValue ring || !ring.TryGetValue<string>(out string? ringMode) || !RingColorSettings.Modes.Contains(ringMode)))
            throw new ArgumentException("Invalid ring colour.");
        if (key is "interval" or "low" && value is JsonValue number && number.TryGetValue<string>(out string? numeric))
            value = JsonValue.Create(int.Parse(numeric, NumberStyles.Integer, CultureInfo.InvariantCulture));
        bool previewPosition = key == "notification_corner" && !JsonNode.DeepEquals(config[key], value);
        var next = (JsonObject)config.DeepClone(); next[key] = value?.DeepClone();
        if (key == "update_check" && value is JsonValue flag && flag.TryGetValue<bool>(out bool check) && check) next["update_last"] = 0;
        CommitSettings(next);
        // Only a committed change from Settings should trigger a sample. Startup,
        // snapshot refreshes and a failed save must leave the desktop alone.
        if (previewPosition) presentation.PreviewCapsule(Tr("toast.preview"));
        // quiet_fullscreen needs no line here any more: CommitSettings reconfigures polling for every key.
        if (key == "separate_tray_icons") icons.SetSeparateIdentities(Flag("separate_tray_icons"));
        if (key == "playstation_full_mode" && playStationProvider is not null) playStationProvider.SwitchBluetooth = Flag("playstation_full_mode");
        if (key == "interval") polling.SetInterval(TimeSpan.FromSeconds(Integer("interval", ConfigStore.DefaultPollIntervalSeconds)));
        if (key == "bluetooth")
        {
            bool enabled = Flag("bluetooth", true);
            polling.SetProviderEnabled("bluetooth", enabled);
            if (!enabled) RemoveProviderDevices("bluetooth");
            Apply(polling.Snapshot with { FreshKeys = new HashSet<string>() });
        }
        if (key == "icon_theme") lightTaskbar = DetectTheme();
        if (key == RingColorSettings.ModeKey) RefreshAccent();
        if (key is "update_check" or AutoUpdatePolicy.AutoKey) updateService?.Configure(Flag("update_check", true), Flag(AutoUpdatePolicy.AutoKey));
        if (key == "status_file" && !Flag("status_file"))
            try { statusFile.Delete(); } catch (Exception error) when (error is IOException or UnauthorizedAccessException) { Log(error); }
        RefreshSettingsPresentation();
    }
    private void TryWriteStatus(bool running = true)
    {
        if (options.Demo || !Flag("status_file")) return;
        try
        {
            var payload = StatusFileWriter.Build(ApplicationVersion.Current, running ? statuses.Values : Array.Empty<DeviceStatus>(), config,
                DisplayName, preferences.Kind, LowFor, status => history.SecondsLeft(status.Key, status.Level),
                status => localizer.Describe(status, DisplayName(status), SettingsEstimate(status, "en"), "en"), DateTimeOffset.UtcNow, running);
            statusFile.Write(payload);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or System.Text.Json.JsonException) { Log(error); }
    }
    private void ApplyMonitoredTheme(bool light)
    {
        if(disposed||parityClosing||lightTaskbar==light)return;
        lightTaskbar=light;
        animation.Clear();selectedIcons.ClearFrames();animatedStates.Clear();rendered.Clear();
        Draw(true);UpdateTimer();SettingsPreviewInvalidated?.Invoke();
    }
    private bool parityClosing;
    // "Ring colour: Windows accent colour" (#590). The accent is read only while that choice is
    // selected, and again on every Windows settings broadcast (an accent change sends one).
    private bool RefreshAccent()
    {
        uint? next = RingColorSettings.Mode(config) == "accent" ? WindowsAccentColor.Read() : null;
        if (preferences.WindowsAccent == next) return false;
        preferences.WindowsAccent = next;
        return true;
    }
    private void ApplyAccentChange()
    {
        if (disposed || parityClosing) return;
        animation.Clear(); selectedIcons.ClearFrames(); animatedStates.Clear(); rendered.Clear();
        Draw(true); UpdateTimer(); SettingsPreviewInvalidated?.Invoke(); SnapshotChanged?.Invoke();
    }
    private void InitializeUpdateService(bool allowInstall)
    {
        if (preferences.Text("update_repo") != UpdatePackageClient.Repository)
        {
            var next = (JsonObject)config.DeepClone();
            foreach (string key in new[] { "update_latest", "update_url", "update_notified", "update_last" }) next.Remove(key);
            next["update_repo"] = UpdatePackageClient.Repository;
            try { CommitSettings(next); } catch (IOException error) { Log(error); }
        }
        double last = config["update_last"] is JsonValue value && value.TryGetValue<double>(out double number) && double.IsFinite(number) ? number : 0;
        var prefs = new UpdatePreferences(Flag("update_check", true), Flag(AutoUpdatePolicy.AutoKey), last,
            preferences.Text("update_latest"), preferences.Text("update_url"), preferences.Text("update_repo"), preferences.Text("update_notified"),
            config.ContainsKey(AutoUpdatePolicy.FailureKey), config[AutoUpdatePolicy.FailureKey]?.DeepClone());
        var context = new UpdateRuntimeContext(ApplicationVersion.Current, ApplicationVersion.Channel, AppContext.BaseDirectory,
            Environment.ProcessPath ?? Path.Combine(AppContext.BaseDirectory, "HaloBattery.exe"), paths.DataDirectory,
            Path.Combine(Path.GetTempPath(), "HaloBattery-update"), allowInstall && !options.Demo);
        updateService = new(context, new()
        {
            CommitAsync = CommitUpdateIntentAsync,
            OpenRelease = uri => presentation.Dispatch(() => { if (!disposed && !parityClosing) UpdateReleaseRequested?.Invoke(uri); }),
            RequestExit = () => presentation.Dispatch(() => { if (!disposed && !parityClosing) presentation.Exit(); }),
            Notify = notice => presentation.Dispatch(() => { if (!disposed && !parityClosing) NotifyUpdate(notice); }),
            AutomaticInstallReadyAsync = AutomaticUpdateReadyAsync
        }, prefs);
        updateService.SnapshotChanged += OnUpdateSnapshot;
    }
    /// <summary>
    /// Python App._automatic_update_ready (#631): not stopping, no full-screen app (independent of
    /// quiet_fullscreen) and no Settings/UI surface that a restart would interrupt. <paramref name="admit"/>
    /// runs in the same dispatched step as the observation: Settings opens on this dispatcher and refuses
    /// once the handoff began, so it cannot slip in between "ready" and the handoff.
    /// </summary>
    private Task<bool> AutomaticUpdateReadyAsync(Func<bool> admit, CancellationToken cancellationToken)
    {
        if (disposed || parityClosing) return Task.FromResult(false);
        var completed = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        presentation.Dispatch(() =>
        {
            try { completed.TrySetResult(!disposed && !parityClosing && !userState.FullscreenAppRunning() && !presentation.BusyForUpdate && admit()); }
            catch (Exception error) { completed.TrySetException(error); }
        });
        return completed.Task.WaitAsync(cancellationToken);
    }
    /// <summary>Python App._update_handoff: Settings must not open once the automatic handoff began.</summary>
    public bool UpdateHandoffActive => updateService?.HandoffActive ?? false;
    private Task<bool> CommitUpdateIntentAsync(UpdateCommitIntent intent, CancellationToken cancellationToken)
    {
        if (disposed || parityClosing) return Task.FromResult(false);
        if (cancellationToken.IsCancellationRequested) return Task.FromCanceled<bool>(cancellationToken);
        var completed = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        presentation.Dispatch(() =>
        {
            if (disposed || parityClosing || cancellationToken.IsCancellationRequested) { completed.TrySetResult(false); return; }
            try
            {
                var next = UpdateIntentApplication.Apply(config, intent);
                // The authoritative object is changed only after strict atomic save.
                CommitSettings(next);
                completed.TrySetResult(true);
            }
            catch (Exception error) { completed.TrySetException(error); }
        });
        return completed.Task.WaitAsync(cancellationToken);
    }
    private void OnUpdateSnapshot(ApplicationUpdateSnapshot snapshot) => presentation.Dispatch(() =>
    {
        if (!disposed && !parityClosing) SnapshotChanged?.Invoke();
    });
    private void NotifyUpdate(UpdateNotice notice)
    {
        if (options.Demo || options.TaskbarWidget || !Flag("notify", true)) return;
        if (Flag("quiet_fullscreen", true) && userState.FullscreenAppRunning())
        {
            if (!heldUpdates.ContainsKey(notice.Kind) && heldUpdates.Count >= 16) heldUpdates.Remove(heldUpdates.Keys.First());
            heldUpdates[notice.Kind] = notice; UpdateTimer(); return;
        }
        var parameters = new Dictionary<string, object?> { ["version"] = notice.Version, ["error"] = notice.Error,
            ["target"] = notice.Version, ["app"] = "Halo Battery" };
        string key = notice.Kind == "update" ? UpdateSnapshot.InstallOk ? "notification.update_install" : "notification.update" : notice.Kind;
        if (notice.Kind == "notification.update_not_completed") parameters["version"] = ApplicationVersion.Current;
        presentation.Notify(new("halobattery:update", notice.Kind, localizer.Translate("notification.update_title", Language, parameters: parameters),
            localizer.Translate(key, Language, parameters: parameters)));
    }
    public void ReportUpdateNotCompleted(string target) => NotifyUpdate(new("notification.update_not_completed", target));
    private void FlushHeldUpdates()
    {
        if (heldUpdates.Count == 0 || Flag("quiet_fullscreen", true) && userState.FullscreenAppRunning()) return;
        var pending = heldUpdates.Values.ToArray(); heldUpdates.Clear();
        foreach (var notice in pending) NotifyUpdate(notice);
    }
    private void StopSettingsParity()
    {
        parityClosing = true;
        themeMonitor.Dispose();
        if (updateService is { } service) { service.SnapshotChanged -= OnUpdateSnapshot; service.Dispose(); }
        heldUpdates.Clear();
        TryWriteStatus(running: false);
    }
}
