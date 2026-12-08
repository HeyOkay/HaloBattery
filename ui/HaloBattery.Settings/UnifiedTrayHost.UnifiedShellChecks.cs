using System.Runtime.InteropServices;
using System.Text.Json.Nodes;
using HaloBattery.Tray.Shell;
using HaloBattery.Core.Presentation;
using Windows.Graphics;
using Microsoft.UI.Xaml;

namespace HaloBattery.Settings;

// Explicit demo-only test seam. It creates no XAML Window and is absent from
// normal operation unless a caller provides a nonce in its own environment.
internal sealed partial class UnifiedTrayHost
{
 private DemoShellDiagnostics? demoShellDiagnostics;
 private int demoExitPending;
 private JsonObject? qaLastClosedDay;
 private JsonObject? qaLastRace;
 private void StartDemoShellDiagnostics(TrayOptions options)
 {
  string? nonce=Environment.GetEnvironmentVariable("HALOBATTERY_SHELL_QA_TOKEN");
  if(UnifiedProgram.Connection is not null)return; // The native parent owns the public QA endpoint.
  if(!options.Demo||string.IsNullOrEmpty(nonce))return;
  demoShellDiagnostics=new(nonce,uiQueue,HandleDemoShellRequest,Log,TryEnqueueUi);
  demoShellDiagnostics.ResponseWritten+=()=>
  {
   if(Interlocked.Exchange(ref demoExitPending,0)!=0)TryEnqueueUi(Exit);
  };
  Log("Demo shell diagnostics pipe="+demoShellDiagnostics.PipeName+"; no verification window");
 }
 private async Task<JsonNode?> HandleDemoShellRequest(JsonObject request)
 {
  string command=request["command"]?.GetValue<string>()??"snapshot";
  string key=request["key"]?.GetValue<string>()??"demo:mouse";
  if(command.StartsWith("transition-",StringComparison.Ordinal))return await HandleTransitionProbe(request);
  if(command.StartsWith("feature-",StringComparison.Ordinal))
  {
   var featureResult=await HandleSettingsParityQa(request) ?? await HandleIconifyShellQa(request) ?? await HandleFeatureShellQa(request);
   if(featureResult is not null)return featureResult;
  }
  switch(command)
  {
   case "snapshot":break;
   case "resource-probe":
    var surfaces=request["surface"]?.GetValue<string>()=="menu"?trayMenu.ResourceProbeSurfaces:dayWindow?.ResourceProbeSurface is {} activeSurface?[activeSurface]:Array.Empty<ShellAnimatedSurface>();
    if(surfaces.Length==0)throw new InvalidOperationException("No resource probe surface");
    string probe=request["probe"]!.GetValue<string>();
    if(probe=="qi")
    {
     var q=await surfaces[0].ProbeSystemMaterialAsync();
     return new JsonObject{["Connected"]=q.Connected,["BrushAvailable"]=q.BrushAvailable,["QueryAttempted"]=q.QueryAttempted,["HResultHex"]=q.HResultHex,["BrushType"]=q.BrushType,["OsBrushSupported"]=q.OsBrushSupported,["TimedOut"]=q.TimedOut,["Error"]=q.Error};
    }
    foreach(var targetSurface in surfaces)
    {
     if(probe=="shadow")targetSurface.SetSystemShadowForProbe(request["mode"]!.GetValue<int>());
     else if(probe=="xaml")targetSurface.SetXamlResourceMaterialForProbe(request["enabled"]!.GetValue<bool>());
     else throw new InvalidOperationException("Unknown resource probe");
    }
    await Task.Delay(150);break;
   case "grain":
    bool grainEnabled=request["enabled"]!.GetValue<bool>();trayMenu.SetGrainForSmoke(grainEnabled);dayWindow?.SetGrainForSmoke(grainEnabled);await Task.Delay(150);break;

   case "day-outside-race":
    ShowFlyout(DemoView(key),runtime.AnchorFor(key)??throw new InvalidOperationException("No real icon anchor"));
    if(dayWindow is not {} preparing)throw new InvalidOperationException("No preparing card");
    qaLastRace=new JsonObject{["BeforeReveal"]=!preparing.IsPresented,["ForegroundBefore"]=CustomMenuNative.GetForegroundWindow().ToInt64()};
    preparing.OutsideDownForSmoke(-30000,-30000);
    await WaitDemoCondition(()=>ownedDays.Count==0,2000);
    qaLastRace["ForegroundAfter"]=CustomMenuNative.GetForegroundWindow().ToInt64();break;
   case "bar-animation":
    var icon=runtime.AnchorFor(key)??throw new InvalidOperationException("No real icon anchor");
    var geometry=TrayShellGeometry.Resolve(icon);
    if(geometry.Edge!=TrayTaskbarEdge.Bottom)throw new InvalidOperationException("This desktop pixel check requires the current bottom taskbar");
    string prefix=SafeQaPath(request["path"]!.GetValue<string>());
    var strip=new RectInt32(Math.Clamp((icon.Left+icon.Right)/2-240,geometry.WorkArea.X,geometry.WorkArea.X+geometry.WorkArea.Width-480),geometry.WorkArea.Y+geometry.WorkArea.Height,480,8);
    DemoDesktopCapture.Capture(strip,prefix+"-baseline.png");
    bool captureClose=request["close"]?.GetValue<bool>()==true;
    if(captureClose)CloseDay();
    else
    {
     ShowFlyout(DemoView(key),icon);
     if(showingDay is {} showingCard)await showingCard;
     // Count from a real ready host, not from asynchronous HWND construction.
     await WaitDemoCondition(()=>dayWindow?.PresentationForSmoke().Entry is {Playing:true} or {Completed:true},2000);
    }
    int previous=0;foreach(int elapsed in new[]{20,60,110,160,230,300}){await Task.Delay(elapsed-previous);previous=elapsed;DemoDesktopCapture.Capture(strip,prefix+"-"+elapsed+".png");}
    if(captureClose)await WaitDemoCondition(()=>ownedDays.Count==0,2000);
    else await WaitDemoCondition(()=>dayWindow?.PresentationForSmoke().Entry.Completed==true,2000);
    break;

   case "pointer":
    if(request["x"] is null)trayMenu.SetPointerForSmoke(null,null);
    else trayMenu.SetPointerForSmoke(request["x"]!.GetValue<int>(),request["y"]!.GetValue<int>());
    break;
   case "pointer-reconcile":trayMenu.ReconcilePointerForSmoke();break;
   case "outside-down":
    int px=request["x"]!.GetValue<int>(),py=request["y"]!.GetValue<int>();
    if(dayWindow is {} clickedCard)clickedCard.OutsideDownForSmoke(px,py);
    trayMenu.OutsideDownForSmoke(px,py);if(request["wait"]?.GetValue<bool>()!=false)await Task.Delay(250);break;

   case "activate-owned":
    nint owned=trayMenu.IsOpen?trayMenu.SnapshotForSmoke().OwnerHwnd:settings is not null?WinRT.Interop.WindowNative.GetWindowHandle(settings):dayWindow?.NativeWindowHandle??0;
    if(owned==0)throw new InvalidOperationException("No owned visible window");QaSwitchToWindow(owned,false);await Task.Delay(50);break;
   case "menu-pixels":
    trayMenu.NextShowIsNonActivatingResourceProbe=true;
    goto case "menu";
   case "menu":
    ShowContextMenu(DemoView(key),runtime.AnchorFor(key)??throw new InvalidOperationException("No real icon anchor"));
    if(showingMenu is {} menu)await menu;
    break;
   case "expand":
    trayMenu.ExpandForSmoke(request["id"]!.GetValue<string>());
    await WaitDemoCondition(()=>trayMenu.PresentationForSmoke().All(p=>p.Animation.Completed),2000);
    break;
   case "key":trayMenu.KeyForSmoke(Enum.Parse<Windows.System.VirtualKey>(request["keyName"]!.GetValue<string>()));await Task.Delay(250);break;
   case "rename":await trayMenu.BeginRenameForSmokeAsync();break;
   case "cancel-rename":await trayMenu.CancelRenameForSmoke();break;
   case "commit-rename":await trayMenu.CommitRenameForSmokeAsync(request["value"]!.GetValue<string>());break;
   case "invoke":trayMenu.InvokeForSmoke(request["id"]!.GetValue<string>());break;
   case "day":
    ShowFlyout(DemoView(key),runtime.AnchorFor(key)??throw new InvalidOperationException("No real icon anchor"));
    if(showingDay is {} day)await day;
    await WaitDemoCondition(()=>dayWindow?.PresentationForSmoke().Entry.Completed==true,2000);
    break;
   case "theme":
    bool light=request["light"]!.GetValue<bool>();trayMenu.UpdateThemeForSmoke(light);
    if(dayWindow is {} card&&dayKey is {} dayId&&DayModel(dayId) is {} model){model.Light=light;card.ApplyModel(model);}
    await Task.Delay(50);break;
   case "dismiss-menu":trayMenu.RequestDismiss();await Task.Delay(250);break;
   case "dismiss-day":
    if(dayWindow is {} closingCard)
    {
     void ClosedAnimation(object? sender,EventArgs args)
     {
      var actual=closingCard.PresentationForSmoke();qaLastClosedDay=new JsonObject{["Animation"]=QaAnimation(actual.Entry),["Surface"]=QaSurface(actual.Surface!)};
     }
     closingCard.Dismissed+=ClosedAnimation;
     try{CloseDay();await WaitDemoCondition(()=>ownedDays.Count==0,2000);}finally{closingCard.Dismissed-=ClosedAnimation;}
    }
    break;
   case "close":await trayMenu.HideAsync();await DestroyDay();break;
   case "collect":
    await trayMenu.HideAsync();await DestroyDay();await Task.Run(()=>{GC.Collect();GC.WaitForPendingFinalizers();GC.Collect();});await Task.Delay(20);break;
   case "focus-taskbar":
    var shell=QaFindWindow("Shell_TrayWnd",null);if(shell==0)throw new InvalidOperationException("No Shell_TrayWnd");
    bool granted=CustomMenuNative.SetForegroundWindow(shell);await Task.Delay(250);
    return new JsonObject{["Requested"]=shell.ToInt64(),["Granted"]=granted,["Actual"]=CustomMenuNative.GetForegroundWindow().ToInt64()};
   case "capture":
    string path=Path.GetFullPath(request["path"]!.GetValue<string>());
    string allowed=Path.GetFullPath(Environment.GetEnvironmentVariable("HALOBATTERY_SHELL_QA_OUTPUT")??Path.GetTempPath());
    if(!path.StartsWith(allowed.TrimEnd(Path.DirectorySeparatorChar)+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase))throw new InvalidOperationException("Capture path outside QA output");
    Directory.CreateDirectory(Path.GetDirectoryName(path)!);
    if(request["desktop"]?.GetValue<bool>()==true)
    {
     nint target=request["surface"]?.GetValue<string>()=="menu"?trayMenu.SnapshotForSmoke().OwnerHwnd:dayWindow?.NativeWindowHandle??0;
     if(target==0)throw new InvalidOperationException("No surface to capture");DemoDesktopCapture.Capture(CustomMenuNative.Bounds(target),path);
    }
    else if(request["surface"]?.GetValue<string>()=="menu")await trayMenu.CaptureForSmoke(path);
    else if(dayWindow is {} captured)await WindowCapture.CaptureForSyntheticRunAsync(captured.NativeWindowHandle,path);
    else throw new InvalidOperationException("No card to capture");
    break;
   case "exit":Interlocked.Exchange(ref demoExitPending,1);break;
   default:throw new InvalidOperationException("Unknown demo shell command");
  }
  return DemoSnapshot();
 }
 private TrayDeviceView DemoView(string key)
 {
  var device=runtime.FindTrayDevice(key)??throw new InvalidOperationException("Unknown demo device");
  return new(key,runtime.DeviceName(device),localizer.DeviceState(device,language:runtime.Config["language"]?.GetValue<string>()??"en"),device.Level,device.Charging,device.Online,device.Kind);
 }
 private static async Task WaitDemoCondition(Func<bool> ready,int timeout)
 {
  var clock=System.Diagnostics.Stopwatch.StartNew();while(!ready()){if(clock.ElapsedMilliseconds>timeout)throw new TimeoutException("Demo UI condition not reached");await Task.Delay(16);}
 }
 private JsonObject DemoSnapshot()
 {
  var result=new JsonObject{["Pid"]=Environment.ProcessId,["Foreground"]=CustomMenuNative.GetForegroundWindow().ToInt64(),["OwnedDays"]=ownedDays.Count,["RetiringDays"]=retiringDays.Count,["SettingsOpen"]=settings is {IsClosingSettings:false,IsSettingsWindowHidden:false},["SettingsOpening"]=openingSettings is not null};
  var anchor=runtime.AnchorFor("demo:mouse");if(anchor is {} a){var g=TrayShellGeometry.Resolve(a);result["Scale"]=g.Scale;result["WorkArea"]=QaRect(g.WorkArea);result["GapPixels"]=g.GapPixels;}
  if(dayWindow is {IsClosing:false} card)
  {
   var p=card.PresentationForSmoke();result["Day"]=new JsonObject{["Hwnd"]=card.NativeWindowHandle.ToInt64(),["NativeRect"]=QaRect(CustomMenuNative.Bounds(card.NativeWindowHandle)),["VisibleRect"]=QaRect(p.VisibleBounds),["Surface"]=QaSurface(p.Surface!),["Animation"]=QaAnimation(p.Entry),["WidthDip"]=p.Reference.Width,["HeightDip"]=p.Reference.Height,["Margin"]=$"{p.Reference.LayoutMargin.Left},{p.Reference.LayoutMargin.Top},{p.Reference.LayoutMargin.Right},{p.Reference.LayoutMargin.Bottom}",["RegularFont"]=p.Reference.RegularFont,["MediumFont"]=p.Reference.MediumFont,["Plot"]=card.PlotForSmoke()};
  }
  if(trayMenu.IsOpen)
  {
   var snapshot=trayMenu.SnapshotForSmoke();var map=trayMenu.PresentationForSmoke().ToDictionary(p=>p.Id);var levels=new JsonArray();
   foreach(var level in snapshot.Levels)
   {
    var p=map[level.Id];levels.Add((JsonNode)new JsonObject{["Id"]=level.Id,["Hwnd"]=level.Hwnd.ToInt64(),["NativeRect"]=QaRect(level.WindowRect),["VisibleRect"]=QaRect(level.VisualRect),["ExStyle"]=level.ExtendedStyle,["ZIndex"]=level.ZOrderIndex,["Surface"]=QaSurface(p.Surface),["Animation"]=QaAnimation(p.Animation),["DividerCount"]=p.DividerCount,["DividerPhysicalThickness"]=p.DividerPhysicalThickness,["DividerSharesContour"]=p.DividerSharesContour,["ContourBrushShared"]=p.ContourBrushShared,["NativeFrameDisabled"]=p.NativeFrameDisabled,["RenameHasFocus"]=p.RenameHasFocus});
   }
   var t=trayMenu.TypographyForSmoke();result["Menu"]=new JsonObject{["HasHiddenOwner"]=snapshot.HasHiddenOwner,["Levels"]=levels,["Font"]=t.CommandFontFamily,["FontSize"]=t.CommandFontSize,["NameFontSize"]=t.NameFontSize,["NameWeight"]=t.NameWeight,["SettingsWeight"]=t.SettingsWeight};
  }
  var retired=new JsonArray();
  foreach(var p in trayMenu.LastRetiredForSmoke)retired.Add((JsonNode)new JsonObject{["Id"]=p.Id,["Surface"]=QaSurface(p.Surface),["Animation"]=QaAnimation(p.Animation)});
  result["RetiredMenus"]=retired;result["LastClosedDay"]=qaLastClosedDay?.DeepClone();
  var windows=new JsonArray();int count=0;
  for(nint next=CustomMenuNative.GetTopWindow(0);next!=0&&count++<20000;next=CustomMenuNative.GetWindow(next,2))
  {
   if(next==QaFindWindow("Shell_TrayWnd",null))result["TaskbarZIndex"]=count-1;
   QaWindowPid(next,out uint pid);if(pid!=Environment.ProcessId)continue;
   var title=new System.Text.StringBuilder(256);QaWindowText(next,title,title.Capacity);string text=title.ToString();
   if(text.Length==0)continue;windows.Add((JsonNode)new JsonObject{["Hwnd"]=next.ToInt64(),["ZIndex"]=count-1,["Title"]=text,["Visible"]=CustomMenuNative.IsWindowVisible(next),["Rect"]=QaRect(CustomMenuNative.Bounds(next)),["ExStyle"]=CustomMenuNative.GetWindowLongPtr(next,-20).ToInt64()});
  }
  result["Windows"]=windows;
  var hooks=ShellDismissMonitor.Diagnostics;result["DismissHooks"]=new JsonObject{["Subscribers"]=hooks.Subscribers,["ForegroundActive"]=hooks.ForegroundHookActive,["MouseActive"]=hooks.MouseHookActive};
  result["InputSwitchRetirementHooks"]=ShellInputSwitchRetirement.ActiveHooks;
  if(trayMenu.IsOpen)
  {
   var targets=new JsonArray();foreach(var target in trayMenu.PointerTargetsForSmoke())targets.Add((JsonNode)new JsonObject{["Level"]=target.LevelId,["Id"]=target.EntryId,["Hwnd"]=target.Hwnd.ToInt64(),["Bounds"]=QaRect(target.Bounds),["OpensSubmenu"]=target.OpensSubmenu});
   var hover=trayMenu.HoverStateForSmoke();result["PointerTargets"]=targets;
   result["Hover"]=new JsonObject{["Synthetic"]=hover.SyntheticPointer,["X"]=hover.X,["Y"]=hover.Y,["Level"]=hover.HitLevel,["Entry"]=hover.HitEntry,["PendingLevel"]=hover.PendingLevel,["Pending"]=hover.PendingAction,["RetiringCount"]=hover.RetiringHwnd.Length};
  }
  var probes=new JsonArray();
  var allSurfaces=trayMenu.ResourceProbeSurfaces.AsEnumerable();
  if(dayWindow?.ResourceProbeSurface is {} cardSurface)allSurfaces=allSurfaces.Append(cardSurface);
  foreach(var resourceSurface in allSurfaces)probes.Add((JsonNode)new JsonObject{["Material"]=resourceSurface.ActualMaterialProbeKind,["Graph"]=resourceSurface.ActualMaterialProbeGraphType,["Connected"]=resourceSurface.ResourceXamlProbeConnected,["Shadow"]=resourceSurface.ActualShadowProbeKind,["XamlZ"]=resourceSurface.ShadowProbeXamlZ});
  result["ResourceProbes"]=probes;
  result["LastRace"]=qaLastRace?.DeepClone();return result;
 }
 private static string SafeQaPath(string value)
 {
  string path=Path.GetFullPath(value),allowed=Path.GetFullPath(Environment.GetEnvironmentVariable("HALOBATTERY_SHELL_QA_OUTPUT")??Path.GetTempPath());
  if(!path.StartsWith(allowed.TrimEnd(Path.DirectorySeparatorChar)+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase))throw new InvalidOperationException("Path outside QA output");return path;
 }
 private static JsonObject QaRect(RectInt32 r)=>new(){["X"]=r.X,["Y"]=r.Y,["Width"]=r.Width,["Height"]=r.Height};
 private static JsonObject QaSurface(ShellSurfaceDiagnostics s)=>new()
 {
  ["CornerRadius"]=s.CornerRadiusDip,["ContourColor"]=s.ContourColor,["BorderDip"]=s.BorderThicknessDip,["BorderPixels"]=s.BorderPhysicalThickness,["Padding"]=$"{s.Padding.Left},{s.Padding.Top},{s.Padding.Right},{s.Padding.Bottom}",["FadeOnly"]=s.FadeOnly,
  ["Material"]=new JsonObject{["Active"]=s.Material.AcrylicActive,["Kind"]=s.Material.Kind,["TintColor"]=s.Material.TintColor,["TintOpacity"]=s.Material.TintOpacity,["LuminosityOpacity"]=s.Material.LuminosityOpacity,["FallbackColor"]=s.Material.FallbackColor,["Connections"]=s.Material.Connections,["ThemeUpdates"]=s.Material.ThemeUpdates},
  ["NativeViewportApplied"]=s.NativeViewportApplied,
  ["WorkAreaClip"]=s.WorkAreaClip is {} clip?new JsonObject{["X"]=clip.X,["Y"]=clip.Y,["Width"]=clip.Width,["Height"]=clip.Height}:null,
  ["Grain"]=s.Grain is {} grain?new JsonObject{["Active"]=grain.Active,["TilePixels"]=grain.TilePhysicalPixels,["Opacity"]=grain.Opacity,["LoadStatus"]=grain.LoadStatus,["TileCount"]=grain.TileCount,["DecodedWidth"]=grain.DecodedWidth,["DecodedHeight"]=grain.DecodedHeight,["Scale"]=grain.Scale}:null,
  ["Shadow"]=new JsonObject{["Active"]=s.Shadow.Active,["BlurRadius"]=s.Shadow.BlurRadiusDip,["OffsetX"]=s.Shadow.OffsetX,["OffsetY"]=s.Shadow.OffsetY,["OffsetZ"]=s.Shadow.OffsetZ,["Color"]=s.Shadow.Color,["Opacity"]=s.Shadow.Opacity,["MaskRadius"]=s.Shadow.MaskCornerRadiusDip,["Width"]=s.Shadow.Width,["Height"]=s.Shadow.Height}
 };
 private static JsonObject QaAnimation(DayEntryDiagnostics a)=>new(){["UnifiedRoot"]=a.UnifiedRoot,["Playing"]=a.Playing,["OpenCompleted"]=a.Completed,["OpenMs"]=a.DurationMs,["OffsetDip"]=a.OffsetDip,["CloseCompleted"]=a.CloseCompleted,["CloseMs"]=a.CloseDurationMs,["Opacity"]=a.CurrentOpacity,["Connections"]=a.MaterialConnections};
 [DllImport("user32.dll",EntryPoint="SwitchToThisWindow")]private static extern void QaSwitchToWindow(nint hwnd,[MarshalAs(UnmanagedType.Bool)]bool altTab);
 [DllImport("user32.dll",EntryPoint="FindWindowW",CharSet=CharSet.Unicode)]private static extern nint QaFindWindow(string cls,string? title);
 [DllImport("user32.dll",EntryPoint="GetWindowThreadProcessId")]private static extern uint QaWindowPid(nint hwnd,out uint pid);
 [DllImport("user32.dll",EntryPoint="GetWindowTextW",CharSet=CharSet.Unicode)]private static extern int QaWindowText(nint hwnd,System.Text.StringBuilder text,int count);
}
