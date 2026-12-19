using System.Text.Json.Nodes;
using HaloBattery.Core.Diagnostics;

namespace HaloBattery.Settings;

internal sealed partial class UnifiedTrayHost
{
    // Called only after the existing nonce-authenticated Demo transport guard.
    // Methods also reject an accidental call from normal operation.
    private async Task<JsonNode?> HandleFeatureShellQa(JsonObject request)
    {
        string command = request["command"]?.GetValue<string>() ?? "";
        if (!command.StartsWith("feature-", StringComparison.Ordinal)) return null;
        if (!FeatureChecksAllowed)
            throw new InvalidOperationException("Feature diagnostics require the opt-in demo host.");
        switch (command)
        {
            case "feature-trace-pressure":
                // Authenticated isolated-Demo QA only. The caller deliberately
                // leaves stdout unread; UI publication must never wait for it.
                int count = Math.Clamp(request["count"]?.GetValue<int>() ?? 0, 0, 512);
                string payload = new('x', 1024);
                for (int index = 0; index < count; index++)
                    HaloBattery.Tray.Diagnostics.TrayTrace.Log($"TRACE_PRESSURE {index} {payload}");
                if (count > 0) HaloBattery.Tray.Diagnostics.TrayTrace.Log("TRACE_PRESSURE_END");
                var trace = HaloBattery.Tray.Diagnostics.TrayTrace.GetStatistics();
                return new JsonObject
                {
                    ["UiResponded"] = true, ["Published"] = count,
                    ["ConsoleQueued"] = trace.ConsoleQueued, ["ConsoleDropped"] = trace.ConsoleDropped,
                    ["ConsoleWritten"] = trace.ConsoleWritten, ["FileQueued"] = trace.FileQueued,
                    ["FileDropped"] = trace.FileDropped, ["FileWritten"] = trace.FileWritten,
                    ["ConsolePending"] = trace.ConsolePending, ["FilePending"] = trace.FilePending,
                    ["ConsoleFailures"] = trace.ConsoleFailures, ["FileFailures"] = trace.FileFailures,
                    ["WorkerCount"] = trace.WorkerCount
                };
            case "feature-pool-isolation":
                var isolation = await PoolIsolationCheck.RunAsync(uiDispatcher.Stopping);
                var blockerThreads = new JsonArray();
                foreach (int thread in isolation.BlockerManagedThreadIds) blockerThreads.Add((JsonNode)JsonValue.Create(thread)!);
                return new JsonObject
                {
                    ["Passed"]=isolation.Passed,["IsolationPassed"]=isolation.IsolationPassed,
                    ["Minimum4Confirmed"]=isolation.Minimum4Confirmed,["NoHardware"]=isolation.NoHardware,
                    ["All4Entered"]=isolation.All4Entered,["FastCompletedBeforeRelease"]=isolation.FastCompletedBeforeRelease,
                    ["FastPublishedBeforeRelease"]=isolation.FastPublishedBeforeRelease,
                    ["BlockersStarted"]=isolation.BlockersStarted,["BlockersReturned"]=isolation.BlockersReturned,
                    ["BlockersActiveAfterCleanup"]=isolation.BlockersActiveAfterCleanup,["SelfTimeouts"]=isolation.SelfTimeouts,
                    ["FastCallbacks"]=isolation.FastCallbacks,["CleanupCompleted"]=isolation.CleanupCompleted,
                    ["CleanupDeferred"]=isolation.CleanupDeferred,["Cancelled"]=isolation.Cancelled,
                    ["Error"]=isolation.Error,["CleanupError"]=isolation.CleanupError,
                    ["ElapsedMilliseconds"]=isolation.ElapsedMilliseconds,["AllBlockedAtMilliseconds"]=isolation.AllBlockedAtMilliseconds,
                    ["HealthyAfterAllBlockedMilliseconds"]=isolation.HealthyAfterAllBlockedMilliseconds,
                    ["PublicationAfterAllBlockedMilliseconds"]=isolation.PublicationAfterAllBlockedMilliseconds,
                    ["ProcessorCount"]=isolation.ProcessorCount,["MinimumWorkers"]=isolation.MinimumWorkers,
                    ["MinimumIo"]=isolation.MinimumIo,["MaximumWorkers"]=isolation.MaximumWorkers,["MaximumIo"]=isolation.MaximumIo,
                    ["PoolThreadsBefore"]=isolation.PoolThreadsBefore,["PoolThreadsAllBlocked"]=isolation.PoolThreadsAllBlocked,
                    ["PoolThreadsHealthy"]=isolation.PoolThreadsHealthy,["PoolThreadsAfter"]=isolation.PoolThreadsAfter,
                    ["BlockerManagedThreadIds"]=blockerThreads,["HealthyManagedThreadId"]=isolation.HealthyManagedThreadId,
                    ["OrchestratorManagedThreadId"]=isolation.OrchestratorManagedThreadId,
                    ["AllBlockersWerePoolWorkers"]=isolation.AllBlockersWerePoolWorkers,["HealthyWasPoolWorker"]=isolation.HealthyWasPoolWorker
                };
            case "feature-memory":
                // Admission is guarded above. First explicit sample enables future timing only.
                QaTimingProbe.Enabled = true;
                var memorySample=DemoMemoryDiagnostics.Sample(collect:false);
                var heap=GC.GetGCMemoryInfo();
                memorySample["GcCommitted"]=heap.TotalCommittedBytes;
                memorySample["GcHeapAtCollection"]=heap.HeapSizeBytes;
                memorySample["GcFragmentation"]=heap.FragmentedBytes;
                memorySample["GcMemoryInfoIndex"]=heap.Index;
                memorySample["GcFinalizationPendingCount"]=heap.FinalizationPendingCount;
                memorySample["GcPromotedBytes"]=heap.PromotedBytes;
                var generations=new JsonArray();
                for(int index=0;index<heap.GenerationInfo.Length;index++)
                {
                    var generation=heap.GenerationInfo[index];
                    generations.Add((JsonNode)new JsonObject
                    {
                        ["Index"]=index,["Name"]=index switch {0=>"Gen0",1=>"Gen1",2=>"Gen2",3=>"LOH",4=>"POH",_=>"Unknown"},
                        ["SizeBeforeBytes"]=generation.SizeBeforeBytes,["SizeAfterBytes"]=generation.SizeAfterBytes,
                        ["FragmentationBeforeBytes"]=generation.FragmentationBeforeBytes,["FragmentationAfterBytes"]=generation.FragmentationAfterBytes
                    });
                }
                memorySample["GcGenerationInfo"]=generations;
                memorySample["GcAllocatedTotal"]=GC.GetTotalAllocatedBytes(precise:false);
                memorySample["GcCollections0"]=GC.CollectionCount(0);
                memorySample["GcCollections1"]=GC.CollectionCount(1);
                memorySample["GcCollections2"]=GC.CollectionCount(2);
                memorySample["ThreadPoolThreads"]=ThreadPool.ThreadCount;
                memorySample["ThreadPoolPending"]=ThreadPool.PendingWorkItemCount;
                memorySample["ThreadPoolCompleted"]=ThreadPool.CompletedWorkItemCount;
                ThreadPool.GetMinThreads(out int minimumWorkers, out int minimumIo);
                ThreadPool.GetMaxThreads(out int maximumWorkers, out int maximumIo);
                memorySample["ProcessorCount"]=Environment.ProcessorCount;
                memorySample["ThreadPoolMinimumWorkers"]=minimumWorkers;
                memorySample["ThreadPoolMinimumIo"]=minimumIo;
                memorySample["ThreadPoolMaximumWorkers"]=maximumWorkers;
                memorySample["ThreadPoolMaximumIo"]=maximumIo;
                var timingStages = new JsonArray();
                foreach (var timing in QaTimingProbe.ReadStages()) timingStages.Add((JsonNode)QaTimingJson(timing));
                var providerHeads = new JsonArray();
                foreach (var timing in runtime.ProviderPollHeadTimings) providerHeads.Add((JsonNode)QaTimingJson(timing));
                memorySample["QaTiming"]=new JsonObject
                {
                    ["Enabled"]=QaTimingProbe.Enabled,["TimestampFrequency"]=QaTimingProbe.TimestampFrequency,
                    ["Stages"]=timingStages,["ProviderPollHeads"]=providerHeads,
                    ["Semantics"]="Cumulative since first guarded memory sample; provider time ends when PollAsync returns Task; atomic scalar snapshots are not transactional."
                };
                memorySample["MonitorContentions"]=Monitor.LockContentionCount;
                memorySample["SkiaResourceBytes"]=SkiaSharp.SKGraphics.GetResourceCacheTotalBytesUsed();
                memorySample["SkiaFontBytes"]=SkiaSharp.SKGraphics.GetFontCacheUsed();
                using(var process=System.Diagnostics.Process.GetCurrentProcess())memorySample["ProcessThreads"]=process.Threads.Count;
                memorySample["OwnedDays"]=ownedDays.Count;
                memorySample["RetiringDays"]=retiringDays.Count;
                memorySample["SettingsClosures"]=settingsClosures.Count;
                memorySample["SettingsOpen"]=settings is {IsClosingSettings:false,IsSettingsWindowHidden:false};
                memorySample["SettingsCached"]=settings is {IsClosingSettings:false,IsSettingsWindowHidden:true};
                memorySample["MenuOpen"]=trayMenu.IsOpen;
                memorySample["MenuActiveLevels"]=trayMenu.ResourceProbeSurfaces.Length;
                var dismissHooks=ShellDismissMonitor.Diagnostics;
                memorySample["DismissHooks"]=new JsonObject
                {
                    ["Subscribers"]=dismissHooks.Subscribers,["ForegroundActive"]=dismissHooks.ForegroundHookActive,
                    ["MouseActive"]=dismissHooks.MouseHookActive,["OwnerThreadId"]=dismissHooks.OwnerThreadId,["Generation"]=dismissHooks.Generation
                };
                memorySample["InputSwitchRetirementHooks"]=ShellInputSwitchRetirement.ActiveHooks;
                memorySample["RetainedTrayHIcons"]=runtime.RetainedTrayHIcons;
                memorySample["OwnerAffinityContext"]=SynchronizationContext.Current is HaloBattery.Tray.Shell.OwnerAffinityDispatcher;
                memorySample["UiEnqueueOwnerCount"]=runtime.UiEnqueueOwnerCount;
                memorySample["UiEnqueueOwnerThreadId"]=runtime.UiEnqueueOwnerThreadId;
                memorySample["UiEnqueueCount"]=uiDispatcher.EnqueueCount;
                memorySample["UiEnqueueManagedThreadId"]=uiDispatcher.LastEnqueueManagedThreadId;
                memorySample["FullscreenQueryCount"]=runtime.FullscreenQueryCount;
                memorySample["FullscreenQueryThreadId"]=runtime.FullscreenQueryThreadId;
                return memorySample;
            case "feature-shell":
                string action=request["action"]?.GetValue<string>()??"snapshot";
                if(action is not ("snapshot" or "day" or "menu" or "expand" or "dismiss-day" or "dismiss-menu" or "close"))
                    throw new ArgumentException("Shell QA action is not allowed.");
                // Rebuild an allowlisted request, never forward arbitrary command,
                // collect/exit/capture fields. Menu uses the existing no-activate path.
                var shellRequest=new JsonObject{["command"]=action=="menu"?"menu-pixels":action};
                string? deviceKey=request["key"]?.GetValue<string>();
                if(action is "day" or "menu")
                {
                    if(string.IsNullOrEmpty(deviceKey)||runtime.FindTrayDevice(deviceKey) is null)
                        throw new ArgumentException("An existing real tray device key is required.");
                }
                if(!string.IsNullOrEmpty(deviceKey))shellRequest["key"]=deviceKey;
                if(action=="expand")shellRequest["id"]=request["id"]?.GetValue<string>()??throw new ArgumentException("Submenu id is required.");
                return await HandleDemoShellRequest(shellRequest);
            case "feature-verify-quiet-tray":
                VerifyFeatureQuietTray();
                break;
            case "feature-settings":
                await ShowSettings(request["key"]?.GetValue<string>() ?? "demo:mouse", request["page"]?.GetValue<string>() ?? "about");
                if(settings is { } preparedSettings)
                {
                    await preparedSettings.WaitForRestoredSettingsViewAsync();
                    await WaitDemoCondition(()=>!preparedSettings.IsSettingsWindowHidden,3000);
                }
                break;
            case "feature-settings-view":
                await (settings ?? throw new InvalidOperationException("Settings is not open."))
                    .SetFeatureViewForRetirementCheckAsync();
                break;
            case "feature-ui-tooltips":
                return await (settings ?? throw new InvalidOperationException("Settings is not open."))
                    .CheckToolTipsForFeatureAsync(request);
            case "feature-settings-reopen":
                var reopening=settings ?? throw new InvalidOperationException("Settings has not been created.");
                reopening.ShowSettingsWindow(null,null);
                await reopening.WaitForRestoredSettingsViewAsync();
                await WaitDemoCondition(()=>!reopening.IsSettingsWindowHidden,3000);
                break;
            case "feature-settings-reopen-close":
                var racing=settings ?? throw new InvalidOperationException("Settings has not been created.");
                racing.ShowSettingsWindow(null,null);
                await racing.ShutdownSettingsWindowAsync();
                await racing.WaitForRestoredSettingsViewAsync();
                await Task.Delay(60);
                if(!racing.IsSettingsWindowHidden)throw new InvalidOperationException("Cancelled Settings reopen became visible.");
                break;
            case "feature-hidden-rename":
                if(settings is not {IsSettingsWindowHidden:true})throw new InvalidOperationException("Settings must be hidden.");
                runtime.RenameDevice(request["key"]?.GetValue<string>()??throw new ArgumentException("Device key required."),request["name"]?.GetValue<string>()??"");
                break;
            case "feature-settings-close-during-startup":
                var pendingOpen=ShowSettings(request["key"]?.GetValue<string>()??"demo:mouse","devices");
                await WaitDemoCondition(()=>settings is not null,3000);
                settings!.RequirePendingStartupForFeatureQa();
                await settings.ShutdownSettingsWindowAsync();
                await pendingOpen.WaitAsync(TimeSpan.FromSeconds(5));
                if(settings is not {IsSettingsWindowHidden:true,IsClosingSettings:false})
                    throw new InvalidOperationException("Early close did not leave the single cached window hidden.");
                break;
            case "feature-settings-close-twice":
                await (settings??throw new InvalidOperationException("Settings has not been created."))
                    .CloseTwiceWithPendingSaveForFeatureQaAsync();
                break;
            case "feature-settings-close":
                if (settings is { } owner)
                {
                    var completion = settingsClosures.TryGetValue(owner, out var signal) ? signal.Task : Task.CompletedTask;
                    try {await owner.ShutdownSettingsWindowAsync(); if(owner.IsClosingSettings)await completion.WaitAsync(TimeSpan.FromSeconds(5));}
                    catch(Exception error){UiEventLog.Write("Feature Settings close failed",error);throw;}
                }
                break;
            case "feature-language":
                if (settings is not { IsClosingSettings: false })
                    await ShowSettings("demo:mouse", "about");
                if (settings is not { IsClosingSettings: false } currentSettings)
                    throw new InvalidOperationException("Settings could not be opened.");
                await currentSettings.SetFeatureLanguageAsync(request["language"]?.GetValue<string>() ?? "en");
                break;
            case "feature-whatsnew":
                if (settings is { IsClosingSettings: false } activeSettings)
                    await activeSettings.InvokeWhatsNewForFeatureQaAsync();
                else Command("showWhatsNew", new());
                await WaitDemoCondition(() => whatsNewWindow is { IsClosed: false }, 3000);
                break;
            case "feature-whatsnew-widget":
                await (whatsNewWindow ?? throw new InvalidOperationException("What's New is not open."))
                    .SetDiagnosticWidgetAsync(request["value"]?.GetValue<bool>() ?? throw new ArgumentException("A boolean value is required."));
                break;
            case "feature-whatsnew-hover":
                return await (whatsNewWindow ?? throw new InvalidOperationException("What's New is not open."))
                    .CheckDiagnosticHoverAsync();
            case "feature-whatsnew-mode":
                await (whatsNewWindow ?? throw new InvalidOperationException("What's New is not open."))
                    .SelectDiagnosticModeAsync(request["all"]?.GetValue<bool>() ?? throw new ArgumentException("A boolean value is required."));
                break;
            case "feature-whatsnew-close":
                if (whatsNewWindow is { } closing)
                {
                    closing.InvokeDiagnosticGotIt();
                    await closing.Retirement.WaitAsync(TimeSpan.FromSeconds(3));
                }
                break;
            case "feature-whatsnew-theme":
                (whatsNewWindow ?? throw new InvalidOperationException("What's New is not open."))
                    .SetDiagnosticTheme(request["light"]?.GetValue<bool>());
                await Task.Delay(50);
                break;
            case "feature-whatsnew-chrome":
                (whatsNewWindow ?? throw new InvalidOperationException("What's New is not open."))
                    .SetDiagnosticChromeState(request["target"]?.GetValue<string>() ?? "got-it", request["state"]?.GetValue<string>() ?? "normal");
                await Task.Delay(100);
                break;
            case "feature-whatsnew-focus-link":
                var focusWindow = whatsNewWindow ?? throw new InvalidOperationException("What's New is not open.");
                bool focused = focusWindow.FocusDiagnosticLink();
                await Task.Delay(100);
                return new JsonObject { ["FocusAccepted"] = focused, ["WhatsNew"] = focusWindow.DiagnosticSnapshot() };
            case "feature-whatsnew-move":
                (whatsNewWindow ?? throw new InvalidOperationException("What's New is not open."))
                    .MoveDiagnosticBy(request["dx"]?.GetValue<int>() ?? 0, request["dy"]?.GetValue<int>() ?? 0);
                await Task.Delay(50);
                break;
            case "feature-capture":
                var window = whatsNewWindow is { IsClosed: false } visible ? visible :
                    throw new InvalidOperationException("What's New is not open.");
                string path = SafeQaPath(request["path"]?.GetValue<string>() ?? throw new ArgumentException("Capture path is required."));
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                await Task.Delay(100);
                var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(window);
                DemoDesktopCapture.Capture(CustomMenuNative.Bounds(hwnd), path);
                break;
            case "feature-snapshot": break;
            default: return null;
        }
        return FeatureShellSnapshot();
    }

    private static JsonObject QaTimingJson(QaTimingSnapshot value) => new()
    {
        ["Name"]=value.Name,["Started"]=value.Started,["Completed"]=value.Completed,
        ["TotalTicks"]=value.TotalTicks,["MaximumTicks"]=value.MaximumTicks,
        ["LastCompletedManagedThreadId"]=value.LastCompletedManagedThreadId
    };
    private readonly Queue<WeakReference<MainWindow>> featureRetiredSettings=new();
    private void RecordRetiredSettingsForFeatureChecks(MainWindow owner)
    {
        if(!FeatureChecksAllowed)return;
        if(featureRetiredSettings.Count>=16)featureRetiredSettings.Dequeue();
        featureRetiredSettings.Enqueue(new(owner));
    }
    private JsonObject FeatureShellSnapshot()
    {
        var config = runtime.Config;
        var devices=new JsonArray();foreach(var device in runtime.Devices)devices.Add((JsonNode)new JsonObject{["Key"]=device.Key,["Name"]=device.Name,["Level"]=device.Level,["Charging"]=device.Charging,["ChargingKnown"]=device.ChargingKnown,["Online"]=device.Online});
        return new JsonObject
        {
            ["QuietTrayInput"]=featureQuietTray,["IgnoredTrayInputs"]=featureIgnoredTrayInputs,
            ["RetiredSettingsTracked"]=featureRetiredSettings.Count,["RetiredSettingsAlive"]=featureRetiredSettings.Count(reference=>reference.TryGetTarget(out _)),
            ["Devices"]=devices,["Pid"] = Environment.ProcessId, ["SettingsOpen"] = settings is { IsClosingSettings: false,IsSettingsWindowHidden:false },
            ["SettingsCached"] = settings is { IsClosingSettings:false,IsSettingsWindowHidden:true },
            ["Settings"] = settings is { IsClosingSettings: false } owner ? owner.FeatureSettingsSnapshot() : null,
            ["WhatsNew"] = whatsNewWindow?.DiagnosticSnapshot(),
            ["DisplayMode"] = config["display_mode"]?.DeepClone(),
            ["WidgetDisplay"] = config["widget_display"]?.DeepClone(),
            ["Language"] = config["language"]?.DeepClone(), ["LastVersion"] = config["last_version"]?.DeepClone(),
            ["LastChannel"] = config["last_channel"]?.DeepClone(), ["CustomIcons"] = config["custom_icons"]?.DeepClone(),
            ["SelectedDeviceKey"] = selectedKey, ["DataDirectory"] = runtime.Paths.DataDirectory
        };
    }
}
