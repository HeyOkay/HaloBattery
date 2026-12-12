using System.Runtime.InteropServices;
using System.Text.Json.Nodes;

namespace HaloBattery.Settings;

// Nonce-gated Demo pipe only. No verification window, input injection, forced
// collection or normal-launch endpoint. These requests exercise production paths.
internal sealed partial class UnifiedTrayHost
{
    private void ProbeDay(string key)
    {
        NextDayShowIsNonActivatingProbe=true;
        ShowFlyout(DemoView(key),runtime.AnchorFor(key)??throw new InvalidOperationException("Missing tray anchor"));
    }
    private void ProbeMenu(string key)
    {
        trayMenu.NextShowIsNonActivatingResourceProbe=true;
        ShowContextMenu(DemoView(key),runtime.AnchorFor(key)??throw new InvalidOperationException("Missing tray anchor"));
    }
    private async Task<JsonNode?> HandleTransitionProbe(JsonObject request)
    {
        if(!runtime.Demo||!FeatureVerificationGuard.Allowed)
            throw new InvalidOperationException("Transitions require isolated authenticated Demo");
        string command=request["command"]!.GetValue<string>();
        if(command=="transition-intent")
        {
            string key=request["key"]?.GetValue<string>()??"demo:mouse";
            switch(request["kind"]?.GetValue<string>())
            {
                case "day":ProbeDay(key);break;
                case "menu":ProbeMenu(key);break;
                case "submenu":trayMenu.ExpandForSmoke(request["id"]!.GetValue<string>());break;
                case "collapse":trayMenu.CollapseForTransitionProbe(request["id"]?.GetValue<string>()??"root");break;
                case "dismiss-day":CloseDay();break;
                case "dismiss-menu":trayMenu.RequestDismiss();break;
                case "close":await trayMenu.HideAsync();await DestroyDay();break;
                default:throw new ArgumentException("Unknown transition intent");
            }
            int delay=Math.Clamp(request["waitMs"]?.GetValue<int>()??0,0,500);
            if(delay>0)await Task.Delay(delay);
            return DemoSnapshot();
        }
        if(command!="transition-batch")throw new ArgumentException("Unknown transition probe");
        int cycles=Math.Clamp(request["cycles"]?.GetValue<int>()??5,1,25);
        var foreground=CustomMenuNative.GetForegroundWindow();
        CustomMenuNative.GetCursorPos(out var cursor);
        await trayMenu.HideAsync();await DestroyDay();
        // A superseded double-click continuation must not destroy a newer day.
        // Retirement yields before any Settings construction, so no Settings UI
        // or activation is needed to exercise this real callback race.
        ProbeDay("demo:mouse");if(showingDay is {} raceDay)await raceDay;
        ShowSettings(DemoView("demo:mouse"));
        ProbeDay("demo:headset");if(showingDay is {} winner)await winner;
        if(showingSettings is {} staleSettings)await staleSettings;
        if(dayWindow is null||dayKey!="demo:headset"||settings is not null)
            throw new InvalidOperationException("Stale Settings continuation destroyed newer day");
        await DestroyDay();
        var samples=new JsonArray();samples.Add((JsonNode)TransitionResources("before"));
        int reusedDays=0,reusedMenus=0,latestWins=0,submenuChecks=0,menuMotionChecks=0;
        for(int i=0;i<cycles;i++)
        {
            ProbeDay("demo:mouse");if(showingDay is {} first)await first;
            await Task.Delay(35);
            var card=dayWindow??throw new InvalidOperationException("First day missing");
            nint dayHwnd=card.NativeWindowHandle;
            ProbeDay("demo:keyboard");if(showingDay is {} second)await second;
            if(dayWindow?.NativeWindowHandle!=dayHwnd||dayKey!="demo:keyboard")throw new InvalidOperationException("Day did not reuse live HWND");
            reusedDays++;
            await Task.Delay(25);
            // Context entry must not wait for the full outgoing day animation.
            ProbeMenu("demo:mouse");await Task.Delay(25);
            if(!trayMenu.IsOpen)throw new InvalidOperationException("Menu not admitted during day dismissal");
            ProbeDay("demo:mouse");await Task.Delay(12);
            ProbeDay("demo:headset");if(showingDay is {} latest)await latest;
            await WaitDemoCondition(()=>dayWindow?.PresentationForSmoke().Entry.Completed==true,2000);
            if(dayKey!="demo:headset"||dayWindow?.NativeWindowHandle!=dayHwnd)throw new InvalidOperationException("Latest pending day/reuse lost");
            latestWins++;
            ProbeMenu("demo:mouse");if(showingMenu is {} rootOpening)await rootOpening;
            nint root=trayMenu.SnapshotForSmoke().OwnerHwnd;
            ProbeMenu("demo:keyboard");await Task.Delay(25);
            ProbeMenu("demo:headset");if(showingMenu is {} rootLatest)await rootLatest;
            if(trayMenu.SnapshotForSmoke().OwnerHwnd!=root)throw new InvalidOperationException("Menu root did not reuse live HWND");
            reusedMenus++;
            trayMenu.ExpandForSmoke("this-device");await Task.Delay(20);
            trayMenu.ExpandForSmoke("low");await Task.Delay(20);
            trayMenu.CollapseForTransitionProbe("root");
            trayMenu.ExpandForSmoke("this-device");await Task.Delay(20);
            trayMenu.ExpandForSmoke("low");
            await WaitDemoCondition(()=>trayMenu.PresentationForSmoke().Length==3&&trayMenu.PresentationForSmoke().All(p=>p.Animation.Completed),2000);
            var menu=trayMenu.SnapshotForSmoke();
            if(!(menu.Levels[2].ZOrderIndex<menu.Levels[1].ZOrderIndex&&menu.Levels[1].ZOrderIndex<menu.Levels[0].ZOrderIndex))
                throw new InvalidOperationException("Three-level menu z-order regressed");
            submenuChecks++;
            var openMotion=trayMenu.PresentationForSmoke();
            if(openMotion.Any(p=>p.Animation.DurationMs!=250||p.Animation.OffsetDip!=(p.Id=="root"?36:0)||p.Animation.CloseDurationMs!=167))
                throw new InvalidOperationException("Root or submenu does not use its required motion");
            // Retiring menus keep their complete graph alive for the exit batch.
            trayMenu.RequestDismiss();
            var closingMotion=trayMenu.TransitionRetiringPresentations();
            if(closingMotion.Length<3||closingMotion.Any(p=>!p.Animation.Playing||p.Animation.Showing||p.Animation.CloseDurationMs!=167))
                throw new InvalidOperationException("Menu vanished before its shared close animation");
            menuMotionChecks++;
            await WaitDemoCondition(()=>!trayMenu.IsOpen&&trayMenu.TransitionOwnedCount==0&&ownedDays.Count==0&&retiringDays.Count==0,3000);
            samples.Add((JsonNode)TransitionResources("closed-"+i));
        }
        bool sameForeground=CustomMenuNative.GetForegroundWindow()==foreground;
        CustomMenuNative.GetCursorPos(out var afterCursor);
        if(!sameForeground)throw new InvalidOperationException("Foreground changed during nonactivating check");
        return new JsonObject
        {
            ["Cycles"]=cycles,["DayReuseChecks"]=reusedDays,["MenuReuseChecks"]=reusedMenus,
            ["LatestIntentChecks"]=latestWins,["SubmenuZOrderChecks"]=submenuChecks,["MenuMotionChecks"]=menuMotionChecks,
            ["StaleSettingsContinuation"]=true,
            ["ForegroundUnchanged"]=sameForeground,["CursorBefore"]=$"{cursor.X},{cursor.Y}",
            ["CursorAfter"]=$"{afterCursor.X},{afterCursor.Y}",["InputInjected"]=false,["ForcedCollection"]=false,
            ["Samples"]=samples,["Final"]=DemoSnapshot(),
        };
    }
    private JsonObject TransitionResources(string phase)
    {
        using var process=System.Diagnostics.Process.GetCurrentProcess();process.Refresh();
        int windows=0;var seen=new HashSet<nint>();
        void Visit(nint hwnd)
        {
            if(hwnd==0||!seen.Add(hwnd))return;
            QaWindowPid(hwnd,out uint pid);if(pid==Environment.ProcessId)windows++;
            for(nint child=CustomMenuNative.GetWindow(hwnd,5);child!=0;child=CustomMenuNative.GetWindow(child,2))Visit(child);
        }
        for(nint top=CustomMenuNative.GetTopWindow(0);top!=0;top=CustomMenuNative.GetWindow(top,2))
        {QaWindowPid(top,out uint pid);if(pid==Environment.ProcessId)Visit(top);}
        return new JsonObject{["Phase"]=phase,["Utc"]=DateTimeOffset.UtcNow.ToString("O"),
            ["Hwnd"]=windows,["Gdi"]=TransitionGetGuiResources(process.Handle,0),["User"]=TransitionGetGuiResources(process.Handle,1),
            ["Handles"]=process.HandleCount,["Threads"]=process.Threads.Count,
            ["PrivateBytes"]=process.PrivateMemorySize64,["WorkingSet"]=process.WorkingSet64,
            ["OwnedDays"]=ownedDays.Count,["RetiringDays"]=retiringDays.Count,["OwnedMenus"]=trayMenu.TransitionOwnedCount,
            ["DismissSubscribers"]=ShellDismissMonitor.Diagnostics.Subscribers,["InputSwitchHooks"]=ShellInputSwitchRetirement.ActiveHooks};
    }
    [DllImport("user32.dll",EntryPoint="GetGuiResources")]
    private static extern uint TransitionGetGuiResources(nint process,uint flags);
}

internal sealed partial class TrayContextMenu
{
    internal int TransitionOwnedCount=>owned.Count;
    internal CustomMenuLevelDiagnostics[] TransitionRetiringPresentations()=>owned.Where(w=>w.IsRetiring).Select(w=>w.DiagnosticSnapshot()).ToArray();
    internal void CollapseForTransitionProbe(string id)
    {
        if(!FeatureVerificationGuard.Allowed)throw new InvalidOperationException("Not a verification host");
        var parent=levels.FirstOrDefault(w=>w.Id==id)??throw new InvalidOperationException("Missing parent "+id);
        CloseDescendants(parent,true);
    }
}
