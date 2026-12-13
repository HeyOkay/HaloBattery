using System.Text.Json.Nodes;
using HaloBattery.Core.Metadata;
using HaloBattery.Core.Presentation;
using HaloBattery.Host.Surfaces;
using HaloBattery.Tray.Diagnostics;
using HaloBattery.Tray.Interprocess;
using HaloBattery.Tray.Shell;

namespace HaloBattery.Host;

internal sealed partial class NativeApplication
{
    private bool SurfaceLight
    {
        get
        {
            if (qaLight is { } value) return value;
            using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return key?.GetValue("AppsUseLightTheme") is not int light || light != 0;
        }
    }
    private NativeSkiaDay Day
    {
        get
        {
            if (nativeDay is not null) return nativeDay;
            nativeDay = new(Dispatch);
            nativeDay.Changed += SyncWidgetPin;
            nativeDay.Hidden += () => memory.SurfaceClosed("native-day");
            nativeDay.RefreshRequested += () =>
            {
                if (nativeDayKey is { } key && runtime.DayCard(key, SurfaceLight) is { } data)
                    nativeDay.ApplyModel(data);
            };
            return nativeDay;
        }
    }
    private NativeSkiaMenu Menu
    {
        get
        {
            if (nativeMenu is not null) return nativeMenu;
            nativeMenu = new(Dispatch, TrayTrace.Log)
            {
                ContextAnchor = (x, y) => widget?.IsAnchor(x, y) == true
            };
            nativeMenu.Changed += SyncWidgetPin;
            nativeMenu.Hidden += () => memory.SurfaceClosed("native-menu");
            return nativeMenu;
        }
    }
    private void HideNativeSurfaces(bool animated = true)
    {
        nativeDay?.Hide(animated); nativeMenu?.Hide(animated);
    }
    private double? dayRequestFirstFrameMs, menuRequestFirstFrameMs;
    private void ShowNativeDay(string key, TrayAnchor anchor, bool toggle = true, bool nativeInputIntent = false)
    {
        if (disposed || exiting) return;
        long start = System.Diagnostics.Stopwatch.GetTimestamp();
        nativeMenu?.Hide();
        if (toggle && nativeDay is { IsVisible: true } && nativeDayKey == key)
        { nativeDay.Hide(); return; }
        if (runtime.DayCard(key, SurfaceLight) is not { } model) return;
        memory.SurfaceOpened("native-day");
        nativeDayKey = key; nativeDayAnchor = anchor;
        Day.FromWidget = widget is not null;
        Day.NextShowIsNonActivatingResourceProbe = !nativeInputIntent;
        Day.Show(model, anchor);
        dayRequestFirstFrameMs = Day.FirstFrameTicks >= start ? System.Diagnostics.Stopwatch.GetElapsedTime(start, Day.FirstFrameTicks).TotalMilliseconds : null;
        TrayTrace.Log("Native Skia day shown key=" + key);
    }
    private IReadOnlyList<TrayMenuEntry> Preferences()
    {
        var config = runtime.Config;
        string language = config["language"]?.GetValue<string>() ?? "en";
        var disabled = (config["disabled_providers"] as JsonArray)?.OfType<JsonValue>()
            .Select(v => v.TryGetValue<string>(out string? name) ? name : null).OfType<string>() ?? [];
        return TrayPreferencesFallback.Build(localizer, language, config,
            localizer.Languages.Values.Select(value => new SettingsCatalogChoice(value.Code, value.Name)).ToArray(),
            SettingsParityCatalog.Families(localizer, language, disabled), runtime.AutostartEnabled,
            new(runtime.SetSetting, runtime.SetProviderEnabled, runtime.SetAutostart,
                () => Observe(runtime.CheckUpdateAsync())));
    }
    private void ShowNativeMenu(string key, TrayAnchor anchor, bool nativeInputIntent)
    {
        if (disposed || exiting) return;
        long start = System.Diagnostics.Stopwatch.GetTimestamp();
        nativeDay?.Hide();
        var config = runtime.Config;
        string language = config["language"]?.GetValue<string>() ?? "en";
        var current = runtime.FindTrayDevice(key);
        string detail = current is null ? "" : localizer.DeviceState(current, runtime.EstimatedTime(current), language);
        var update = runtime.UpdateSnapshot;
        string? updateLabel = string.IsNullOrEmpty(update.Version) ? null : localizer.Translate(
            HaloBattery.Core.Updates.UpdateItemText.Key(update), language,
            parameters: new Dictionary<string, object?> { ["version"] = update.Version, ["progress"] = update.Progress });
        var actions = new TrayMenuActions((device, page) =>
        {
            HideNativeSurfaces(false);
            Show("settings", device, anchor, new() { ["page"] = page }, nativeInputIntent);
        }, runtime.RequestRefresh, () => runtime.WriteDiagnostics(), Exit,
            (device, value) => runtime.SetDeviceSetting("lows", device, value.HasValue ? JsonValue.Create(value.Value) : null),
            device => runtime.SetDeviceSetting("hidden", device, JsonValue.Create(true)), runtime.RenameDevice)
        {
            UpdateLabel = updateLabel,
            Update = updateLabel is null ? null : () => Observe(runtime.StartUpdateAsync()),
            SettingsFallback = presentation.PreferencesOnly,
            Preferences = presentation.PreferencesOnly ? Preferences() : []
        };
        var entries = TrayMenuModel.Build(localizer, language, config, ApplicationVersion.Current,
            () => runtime.FindTrayDevice(key), detail, actions);
        if (current is not null)
            entries = NativeDeviceMenu.Complete(entries, localizer, language, config, key,
                (field, value) => runtime.SetDevicePreference(key, field, value));
        entries = NativeDeviceMenu.WithHiddenDevices(entries, localizer, language, config,
            hiddenKey => runtime.SetDevicePreference(hiddenKey, "hidden", JsonValue.Create(false)));
        Menu.Language = language;
        Menu.NextShowIsNonActivatingResourceProbe = !nativeInputIntent;
        memory.SurfaceOpened("native-menu");
        Menu.Show(anchor, entries, SurfaceLight, fromWidget: widget is not null);
        menuRequestFirstFrameMs = System.Diagnostics.Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        TrayTrace.Log("Native Skia menu shown key=" + key);
    }
    private static bool IsNativeQaCommand(string command) => command is
        "widget-preview" or "native-cursor-check" or "snapshot" or "day" or "menu" or "menu-pixels" or "expand" or "invoke" or "rename" or "commit-rename" or "cancel-rename" or
        "dismiss-menu" or "dismiss-day" or "close" or "theme" or "native-info-hover" or "native-select" or "native-settings" or "native-child-state" or "native-key" or "native-text" or "pointer" or "pointer-reconcile" or "native-backdrop-mode";
    private JsonObject HandleNativeQa(JsonObject request)
    {
        string command = request["command"]?.GetValue<string>() ?? "snapshot";
        string key = request["key"]?.GetValue<string>() ?? (options.Demo ? "demo:mouse" : runtime.Devices.FirstOrDefault()?.Key ?? "halobattery:idle");
        TrayAnchor Anchor() => runtime.AnchorFor(key) ?? throw new InvalidOperationException("No registered tray icon anchor: " + key);
        switch (command)
        {
            case "widget-preview":
                if (!options.Demo || widget is null) throw new InvalidOperationException("Widget demo required.");
                widget.Preview(request["slot"]?.GetValue<int>(), request["light"]?.GetValue<bool>(),
                    request["action"]?.GetValue<string>());
                break;
            case "native-cursor-check":
                if(!options.Demo)throw new InvalidOperationException("Cursor verification requires isolated Demo.");
                if(request["showHint"]?.GetValue<bool>()==true)nativeMenu?.ArmHintForCursorProbe();
                return new(){["Day"]=nativeDay is {IsVisible:true}?nativeDay.ProbeCursors():null,["Menu"]=nativeMenu?.ProbeCursors()};
            case "day": ShowNativeDay(key, Anchor(), toggle: false); break;
            case "menu": case "menu-pixels": ShowNativeMenu(key, Anchor(), nativeInputIntent: false); break;
            case "expand":
                string entry = request["id"]!.GetValue<string>();
                if (!Menu.Open(request["level"]?.GetValue<string>() ?? (entry == "low" ? "this-device" : "root"), entry))
                    throw new ArgumentException("No native submenu: " + entry);
                // A semantic QA expansion includes the logical pointer's move
                // into that child in the same dispatch, as normal hover does.
                // Never send or capture OS input to hold a submenu open.
                Menu.PointerForQaTarget(entry);
                break;
            case "pointer":
                if (request["level"] is JsonValue level)
                {
                    if (!Menu.PointerForQaTarget(level.GetValue<string>(), request["id"]?.GetValue<string>()))
                        throw new ArgumentException("No native pointer target.");
                }
                else Menu.SetPointerForQaCoordinates(request["x"]?.GetValue<int>(), request["y"]?.GetValue<int>());
                break;
            case "pointer-reconcile": Menu.ReconcilePointerForQa(); break;
            case "native-select":
                if (!Menu.Select(request["level"]?.GetValue<string>() ?? "root", request["id"]!.GetValue<string>())) throw new ArgumentException("No native menu entry.");
                break;
            case "invoke":
                if (!Menu.Invoke(request["level"]?.GetValue<string>() ?? "root", request["id"]!.GetValue<string>())) throw new ArgumentException("No native menu entry.");
                break;
            case "commit-rename":
                if (!Menu.Text(request["value"]!.GetValue<string>()) || !Menu.Key(0x0d)) throw new ArgumentException("No active name editor.");
                break;
            case "rename": if (!Menu.BeginRename()) throw new ArgumentException("No rename header."); break;
            case "cancel-rename": Menu.Key(0x1b); break;
            case "native-key": Menu.Key(request["keyCode"]!.GetValue<uint>()); break;
            case "native-text": if (!Menu.Text(request["value"]!.GetValue<string>())) throw new ArgumentException("No active editor."); break;
            case "dismiss-menu": nativeMenu?.Hide(); break;
            case "dismiss-day": nativeDay?.Hide(); break;
            case "close": HideNativeSurfaces(); break;
            case "native-backdrop-mode":
                // Authenticated isolated-Demo QA only. No user preference or
                // persistent configuration is changed by a backend comparison.
                if (!options.Demo) throw new InvalidOperationException("Backdrop comparison requires Demo.");
                var backend = request["backend"]?.GetValue<string>() switch
                {
                    "swca" => NativeBackdropBackend.CanonicalTintSwca,
                    "transient" => NativeBackdropBackend.SystemTransient,
                    _ => throw new ArgumentException("Unknown native backdrop comparison backend.")
                };
                HideNativeSurfaces(false);
                NativeSkiaSurface.ConfigureBackdrop(backend,
                    request["nativeFrameHint"]?.GetValue<bool>() ?? true,
                    request["customShadow"]?.GetValue<bool>() ?? true);
                break;
            case "theme":
                qaLight = request["light"]!.GetValue<bool>();
                nativeMenu?.UpdateTheme(qaLight.Value);
                if (nativeDay is { IsVisible: true } && nativeDayKey is { } dayKey && nativeDayAnchor is { } dayAnchor)
                    ShowNativeDay(dayKey, dayAnchor, toggle: false);
                break;
            case "native-info-hover": nativeDay?.Hover(request["inside"]!.GetValue<bool>()); break;
            case "native-settings":
                HideNativeSurfaces(false);
                Show("settings", key, Anchor(), new() { ["page"] = request["page"]?.GetValue<string>() ?? "general" });
                break;
        }
        return NativeShellSnapshot();
    }
    private JsonObject NativeShellSnapshot() => new()
    {
        ["Pid"] = Environment.ProcessId, ["TrayPid"] = Environment.ProcessId,
        ["NativeUserInteractionCount"] = Interlocked.Read(ref nativeUserInteractionCount),
        ["NativeTextStartup"] = nativeTextStartup.DeepClone(),
        ["NativeBackdropConfiguration"] = NativeSkiaSurface.BackdropConfigurationDiagnostics(),
        ["UiPid"] = child.ProcessId, ["UiRunning"] = child.ProcessId.HasValue,
        ["UiLaunchCount"] = child.LaunchCount, ["UiLastExitCode"] = child.LastExitCode,
        ["Widget"] = widget?.Snapshot(),
        ["Day"] = nativeDay?.Diagnostics(), ["Menu"] = nativeMenu?.Diagnostics(),
        ["NativeTextCache"] = new JsonObject
        {
            ["FontCount"] = NativeSurfaceText.CachedFontCount, ["FontBytes"] = NativeSurfaceText.CachedFontBytes,
            ["ScratchBytes"] = NativeSurfaceText.PhysicalScratchBytes,
            ["FontContextCreations"] = NativeSurfaceText.FontContextCreationCount,
            ["Rendering"] = "physical-size grayscale glyph coverage; exact premultiplied BOX reduction"
        },
        ["PreferencesOnly"] = presentation.PreferencesOnly,
        ["DayRequestFirstFrameMs"] = dayRequestFirstFrameMs, ["MenuRequestShowMs"] = menuRequestFirstFrameMs,
        ["ChildLaunch"] = child.LastLaunch is not { } launch ? null : new JsonObject
        {
            ["Executable"] = launch.Executable, ["ParentProcessId"] = launch.ParentProcessId,
            ["ChildProcessId"] = launch.ChildProcessId, ["StartupFlags"] = launch.StartupFlags,
            ["CreationFlags"] = launch.CreationFlags, ["KillOnJobClose"] = launch.KillOnJobClose,
            ["IsProcessInJob"] = launch.IsProcessInJob
        },
        ["Snapshot"] = RuntimeSnapshotBuilder.CaptureJson(runtime)
    };
}
