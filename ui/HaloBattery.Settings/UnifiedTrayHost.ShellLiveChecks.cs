using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json.Nodes;
using HaloBattery.Tray.Shell;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Graphics;

namespace HaloBattery.Settings;

internal sealed partial class UnifiedTrayHost
{
 private Window? shellVerificationWindow;
 private bool shellVerificationStarted;
 private nint shellVerificationPriorForeground;
 private TaskCompletionSource? shellMenuInvocation;
 private readonly JsonObject shellChecks=new();
 private void StartShellVerificationWindow()
 {
  shellVerificationPriorForeground=VerifyGetForegroundWindow();
  var window=new Window {Title="HaloBattery shell verification"};shellVerificationWindow=window;
  var status=new TextBlock {Text="Activate this test window to run native shell checks.",TextWrapping=TextWrapping.Wrap};
  var run=new Button {Content="Run verification"};
  window.Content=new StackPanel {Padding=new(20),Spacing=14,Children={status,run}};
  window.AppWindow.Resize(new SizeInt32(520,180));
  async void Start(bool fromCommand=false)
  {
   if(shellVerificationStarted||disposed)return;
   if(!fromCommand&&VerifyGetForegroundWindow()!=WinRT.Interop.WindowNative.GetWindowHandle(window))return;
   shellVerificationStarted=true;run.IsEnabled=false;status.Text="Running native menu Z-order, focus and placement checks...";
   await Task.Yield();
   try{await RunShellVerificationAsync();}catch(Exception error){CheckFailed("Unexpected",error);shellChecks["Overall"]="FAIL";SaveShellChecks();ReportHost("shell-checks-fail",error.ToString());}
   status.Text=shellChecks["Overall"]?.GetValue<string>()=="PASS"?"PASS - all shell checks passed.":"FAIL - see the saved shell-checks.json report.";
   Environment.ExitCode=shellChecks["Overall"]?.GetValue<string>()=="PASS"?0:1;
   await Task.Delay(500);Exit();
  }
  window.Closed+=(_,_)=>{if(ReferenceEquals(shellVerificationWindow,window))shellVerificationWindow=null;};
  run.Click+=(_,_)=>Start(true);
  // A real click activates this window on pointer DOWN. Do not start a popup
  // from that activation: its later pointer UP would immediately dismiss it.
  window.AppWindow.Show();window.Activate();
  TryEnqueueUi(()=>{if(VerifyGetForegroundWindow()==WinRT.Interop.WindowNative.GetWindowHandle(window))Start();});
  Log($"Shell verification window hwnd=0x{WinRT.Interop.WindowNative.GetWindowHandle(window):x} visible={window.AppWindow.IsVisible} foreground=0x{VerifyGetForegroundWindow():x}");
 }
 private async Task OpenMenuForVerification(string key)
 {
  var signal=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);shellMenuInvocation=signal;
  try
  {
   runtime.ReplayCallbackForSmoke(key,0x7b);
   await signal.Task.WaitAsync(TimeSpan.FromSeconds(3));
   if(showingMenu is null)throw new InvalidOperationException("No real menu invocation was admitted.");
   await showingMenu.WaitAsync(TimeSpan.FromSeconds(3));
   var snapshot=await WaitForMenuDepth(1);RecordOwnerVisibility(snapshot);
  }
  finally {if(ReferenceEquals(shellMenuInvocation,signal))shellMenuInvocation=null;}
 }
 private async Task<StockMenuPresentationSnapshot> WaitForMenuDepth(int depth)
 {
  var watch=Stopwatch.StartNew();Exception? last=null;
  do
  {
   try {var snapshot=trayMenu.SnapshotForSmoke();if(snapshot.Levels.Count>=depth)return snapshot;}
   catch(InvalidOperationException error){last=error;}
   // Observation only: this wait never raises or reorders a popup.
   await Task.Delay(16);
  }while(watch.Elapsed<TimeSpan.FromSeconds(2));
  throw new InvalidOperationException("Native menu depth did not reach "+depth,last);
 }
 private void RecordOwnerVisibility(StockMenuPresentationSnapshot snapshot)
 {
  var result=shellChecks["OwnerInvisible"] as JsonObject;
  if(result is null){result=new JsonObject{["Samples"]=new JsonArray()};shellChecks["OwnerInvisible"]=result;}
  bool haveRect=VerifyGetWindowRect(snapshot.InterpreterHwnd,out var bounds);
  long ownerStyle=snapshot.OwnerVisibility.ExtendedStyle;bool layered=(ownerStyle&0x80000)!=0;bool hidden=!VerifyIsWindowVisible(snapshot.InterpreterHwnd);
  bool haveAlpha=VerifyGetLayeredWindowAttributes(snapshot.InterpreterHwnd,out uint color,out byte alpha,out uint flags);
  int width=bounds.Right-bounds.Left,height=bounds.Bottom-bounds.Top;
  bool compact=haveRect&&width>=0&&height>=0&&width<=1&&height<=1;
  bool zeroAlpha=layered&&haveAlpha&&(flags&2)!=0&&alpha==0;
  ((JsonArray)result["Samples"]!).Add((JsonNode)new JsonObject{["Hwnd"]=$"0x{snapshot.InterpreterHwnd:x}",["WS_EX"]=$"0x{ownerStyle:x}",
   ["Width"]=width,["Height"]=height,["Layered"]=layered,["AlphaReadback"]=haveAlpha,["Alpha"]=alpha,["AlphaFlags"]=flags,["Compact"]=compact,["PhysicallyInvisible"]=hidden||zeroAlpha||compact,["Hidden"]=hidden});
  if(!haveRect||(!compact&&!zeroAlpha&&!hidden))
  {result["Status"]="FAIL";throw new InvalidOperationException("Tk interpreter root must stay withdrawn or compact; no fullscreen popup owner is allowed.");}
  if(result["Status"]?.GetValue<string>()!="FAIL")result["Status"]="PASS";
  Log("Shell check PASS owner cannot occlude desktop: native alpha="+alpha+" flags="+flags+" size="+width+"x"+height);
 }
 [StructLayout(LayoutKind.Sequential)]private struct VerifyNativeRect {internal int Left,Top,Right,Bottom;}
 [DllImport("user32.dll",EntryPoint="GetWindowRect")][return:MarshalAs(UnmanagedType.Bool)]private static extern bool VerifyGetWindowRect(nint hwnd,out VerifyNativeRect rect);
 [DllImport("user32.dll",EntryPoint="GetLayeredWindowAttributes")][return:MarshalAs(UnmanagedType.Bool)]private static extern bool VerifyGetLayeredWindowAttributes(nint hwnd,out uint color,out byte alpha,out uint flags);
 private static JsonObject RectangleJson(RectInt32 r)=>new(){["X"]=r.X,["Y"]=r.Y,["Width"]=r.Width,["Height"]=r.Height};
 private static JsonObject MenuJson(StockMenuPresentationSnapshot snapshot)
 {
  var levels=new JsonArray();
  foreach(var level in snapshot.Levels)levels.Add((JsonNode)new JsonObject{["Id"]=level.Id,["Hwnd"]=$"0x{level.Hwnd:x}",
   ["WS_EX"]=$"0x{level.ExtendedStyle:x}",["ZOrderIndex"]=level.ZOrderIndex,["VisualRect"]=RectangleJson(level.VisualRect),["WindowRect"]=RectangleJson(level.WindowRect)});
  return new(){["OwnerHwnd"]=$"0x{snapshot.OwnerHwnd:x}",["ForegroundHwnd"]=$"0x{snapshot.ForegroundHwnd:x}",["OwnerWS_EX"]=$"0x{snapshot.OwnerExtendedStyle:x}",["Levels"]=levels};
 }
 private void SaveShellChecks()
 {
  if(reportPath is null)return;
  shellChecks["Utc"]=DateTimeOffset.UtcNow.ToString("O");
  File.WriteAllText(reportPath+".shell-checks.json",shellChecks.ToJsonString(new(){WriteIndented=true}),new System.Text.UTF8Encoding(false));
 }
 private void CheckFailed(string name,Exception error)
 {var result=shellChecks[name] as JsonObject??new JsonObject();result["Status"]="FAIL";result["Error"]=error.ToString();if(shellChecks[name] is null)shellChecks[name]=result;Log("Shell check FAIL "+name+" "+error);SaveShellChecks();}
 private async Task RunShellVerificationAsync()
 {
  string key=runtime.Devices.First().Key;
  StockMenuLevelSnapshot? baseline=null;int? menuGap=null;bool allowed=false;
  try
  {
   await OpenMenuForVerification(key);

   await trayMenu.CaptureForSmoke(reportPath+".menu-root.png");
   try
   {
    trayMenu.ExpandForSmoke("this-device");await WaitForMenuDepth(2);
    trayMenu.ExpandForSmoke("low");var expanded=await WaitForMenuDepth(3);
    var result=MenuJson(expanded);shellChecks["ZOrder3Levels"]=result;
    if(expanded.ForegroundHwnd!=expanded.OwnerHwnd)throw new InvalidOperationException("Menu owner did not hold foreground during the native cascade check.");
    if((expanded.OwnerExtendedStyle&8)==0)throw new InvalidOperationException("Reference Tk panel lost its native TOPMOST style.");
    if(expanded.Levels.Select(level=>level.Hwnd).Distinct().Count()!=3)throw new InvalidOperationException("Three distinct native popup HWNDs were not observed.");
    for(int i=1;i<expanded.Levels.Count;i++)
     if(expanded.Levels[i].ZOrderIndex<0||expanded.Levels[i].ZOrderIndex>=expanded.Levels[i-1].ZOrderIndex)
      throw new InvalidOperationException("Native child menu is not strictly above its parent. See HWND and WS_EX snapshot.");
    result["Status"]="PASS";Log("Shell check PASS Z-order root < device < low (native HWND walk)");
    await WindowCapture.CaptureForSyntheticRunAsync(expanded.Levels[2].Hwnd,reportPath+".menu-third.png");
   }
   catch(Exception error){CheckFailed("ZOrder3Levels",error);}
   SaveShellChecks();
  }
  catch(Exception error){CheckFailed("ZOrder3Levels",error);}
  await trayMenu.HideAsync();
  try
  {
   // Independent test: UIA submenu expansion above changes WinUI's cached input
   // device from None to Keyboard (stock rows change 40 to 32 DIP). Do not compare
   // rectangles from opposite sides of that input-mode change as a focus test.
   // No UIA expansion or input action occurs between the following two opens.
   await OpenMenuForVerification(key);
   var first=trayMenu.SnapshotForSmoke();baseline=first.Levels.Single(level=>level.Id=="root");
   var firstGeometry=TrayShellGeometry.Resolve(runtime.AnchorFor(key)??throw new InvalidOperationException("Real tray RECT unavailable."));
   menuGap=firstGeometry.GapFromTaskbar(baseline.VisualRect);
   allowed=VerifyAllowSetForegroundWindow((uint)Environment.ProcessId);
   await trayMenu.HideAsync();
   // Test-only foreground authorization while this application owns foreground;
   // no global policy changes and no simulated user input are involved.
   nint external=VerifyFindWindow("Shell_TrayWnd",null);
   bool granted=external!=0&&VerifySetForegroundWindow(external);
   nint actual=0;
   if(granted)actual=await ObserveForeground(external);
   string targetKind="Shell_TrayWnd";
   if(actual!=external&&shellVerificationPriorForeground!=0)
   {
    var priorClass=new System.Text.StringBuilder(256);VerifyGetClassName(shellVerificationPriorForeground,priorClass,priorClass.Capacity);
    // Use an already open ordinary external app if Shell intentionally remains non-active.
    if(priorClass.ToString().StartsWith("Chrome_WidgetWin_",StringComparison.Ordinal)||priorClass.ToString() is "CabinetWClass" or "Notepad")
    {
     external=shellVerificationPriorForeground;targetKind=priorClass.ToString();granted=VerifySetForegroundWindow(external);
     if(granted)actual=await ObserveForeground(external);
    }
   }
   VerifyGetWindowThreadProcessId(actual,out uint pid);
   if(!granted||actual==0||actual!=external||pid==0||pid==(uint)Environment.ProcessId)throw new InvalidOperationException($"External foreground transfer failed: allowed={allowed} granted={granted} target=0x{external:x} actual=0x{actual:x} pid={pid}.");
   await OpenMenuForVerification(key);var second=trayMenu.SnapshotForSmoke();var root=second.Levels.Single(level=>level.Id=="root");
   var geometry=TrayShellGeometry.Resolve(runtime.AnchorFor(key)??throw new InvalidOperationException("Real tray RECT unavailable."));
   int gap=geometry.GapFromTaskbar(root.VisualRect);
   var result=new JsonObject{["Rect1"]=RectangleJson(baseline.WindowRect),["Rect2"]=RectangleJson(root.WindowRect),
    ["Gap1px"]=menuGap,["Gap2px"]=gap,["ExpectedGapPx"]=ReferenceMenuGap(geometry),["ExternalTargetKind"]=targetKind,["ExternalTargetHwnd"]=$"0x{external:x}",["ExternalHwnd"]=$"0x{actual:x}",["ExternalPid"]=pid,["AllowForeground"]=allowed,["FirstMenu"]=MenuJson(first),["SecondMenu"]=MenuJson(second)};
   shellChecks["CoordinatesAfterFocus"]=result;
   if(!baseline.WindowRect.Equals(root.WindowRect))throw new InvalidOperationException("Native popup rect1 != rect2 after actual foreground transfer (required 0px delta).");
   if(Math.Abs(menuGap.Value-ReferenceMenuGap(firstGeometry))>1||Math.Abs(gap-ReferenceMenuGap(geometry))>1)throw new InvalidOperationException("Menu gap differs from reference 8 DIP.");
   result["Status"]="PASS";menuGap=gap;Log("Shell check PASS rect1 == rect2 after external foreground, 0px delta");
  }
  catch(Exception error){CheckFailed("CoordinatesAfterFocus",error);}
  try
  {
   if(!trayMenu.IsOpen)await OpenMenuForVerification(key);
   var typography=trayMenu.TypographyForSmoke();
   var result=new JsonObject{["NameFontFamily"]=typography.NameFontFamily,["CommandFontFamily"]=typography.CommandFontFamily,
    ["NameFontSize"]=typography.NameFontSize,["CommandFontSize"]=typography.CommandFontSize,["NameRowHeight"]=typography.NameRowHeight,
    ["CommandRowHeight"]=typography.CommandRowHeight,["NameWeight"]=typography.NameWeight,["SettingsWeight"]=typography.SettingsWeight};
   shellChecks["MenuTypography"]=result;
   if(typography.NameFontFamily!=typography.CommandFontFamily||Math.Abs(typography.NameFontSize-typography.CommandFontSize)>.001||
    typography.NameRowHeight<=0||typography.CommandRowHeight<=0||typography.NameWeight!=700||typography.SettingsWeight!=400)
    throw new InvalidOperationException("Tk title and command must use the same reference13px scaled face, title bold700 and body normal400; real Tk line metrics must be positive.");
   result["Status"]="PASS";
  }
  catch(Exception error){CheckFailed("MenuTypography",error);}
  try
  {
   if(!trayMenu.IsOpen)await OpenMenuForVerification(key);
   var before=trayMenu.SnapshotForSmoke().Levels.Single(level=>level.Id=="root");
   await trayMenu.BeginRenameForSmokeAsync();
   var after=trayMenu.SnapshotForSmoke().Levels.Single(level=>level.Id=="root");
   var geometry=TrayShellGeometry.Resolve(runtime.AnchorFor(key)??throw new InvalidOperationException("Real tray RECT unavailable."));
   var result=new JsonObject{["VisualRectBefore"]=RectangleJson(before.VisualRect),["VisualRectAfter"]=RectangleJson(after.VisualRect),
    ["GapBeforePx"]=geometry.GapFromTaskbar(before.VisualRect),["GapAfterPx"]=geometry.GapFromTaskbar(after.VisualRect),["ExpectedGapPx"]=ReferenceMenuGap(geometry),
    ["Action"]="Same BeginEdit handler as Tk header double-click, including real Entry focus after event dispatch"};
   shellChecks["RenameStable"]=result;
   if(!before.VisualRect.Equals(after.VisualRect)||geometry.GapFromTaskbar(after.VisualRect)!=ReferenceMenuGap(geometry))
    throw new InvalidOperationException("Rename changed the menu visual RECT (required 0px delta) or reference 8 DIP menu taskbar gap.");
   result["Status"]="PASS";Log("Shell check PASS rename visual RECT unchanged, 0px delta");
   await trayMenu.CaptureForSmoke(reportPath+".menu-rename.png");
   await trayMenu.CancelRenameForSmoke();
  }
  catch(Exception error){CheckFailed("RenameStable",error);}
  await trayMenu.HideAsync();
  try
  {
   if(menuGap is null)throw new InvalidOperationException("Measured menu gap unavailable.");
   runtime.ReplayCallbackForSmoke(key,0x201);runtime.ReplayCallbackForSmoke(key,0x202);runtime.ReplayCallbackForSmoke(key,0x400);
   var watch=Stopwatch.StartNew();while((dayWindow is null||!dayWindow.IsPresented)&&watch.Elapsed<TimeSpan.FromSeconds(3))await Task.Delay(16);
   var card=dayWindow??throw new InvalidOperationException("Native day window did not appear.");
   if(!card.IsPresented)throw new InvalidOperationException("Native day window did not finish its reveal.");
   var animationWatch=Stopwatch.StartNew();while(!card.PresentationForSmoke().Entry.Completed&&animationWatch.Elapsed<TimeSpan.FromSeconds(2))await Task.Delay(16);
   var geometry=TrayShellGeometry.Resolve(runtime.AnchorFor(key)??throw new InvalidOperationException("Real tray RECT unavailable."));
   var bounds=card.VisiblePanelBounds();int gap=geometry.GapFromTaskbar(bounds);
   var result=new JsonObject{["MenuGapPx"]=menuGap,["FlyoutGapPx"]=gap,["ExpectedMenuGapPx"]=ReferenceMenuGap(geometry),["ExpectedFlyoutGapPx"]=geometry.GapPixels,["Scale"]=geometry.Scale,["VisibleFrame"]=RectangleJson(bounds),["Hwnd"]=$"0x{card.NativeWindowHandle:x}"};
   shellChecks["ReferenceGaps"]=result;
   if(gap!=geometry.GapPixels||menuGap.Value!=ReferenceMenuGap(geometry))throw new InvalidOperationException("Reference gaps must remain menu8DIP / actual card caller12DIP.");
   result["Status"]="PASS";Log("Shell check PASS literal reference gaps: menu8DIP/card12DIP");
   await WindowCapture.CaptureForSyntheticRunAsync(card.NativeWindowHandle,reportPath+".flyout.png");
   var presentation=card.PresentationForSmoke();
   int ncResult=VerifyDwmGetWindowAttribute(card.NativeWindowHandle,1,out int nonClientEnabled,4);
   var reference=presentation.Reference;
   var surfaceResult=new JsonObject{["UnifiedRoot"]=presentation.Entry.UnifiedRoot,["NativeFrameEnabled"]=nonClientEnabled,["NativeFrameReadHr"]=ncResult,
    ["Completed"]=presentation.Entry.Completed,["DurationMs"]=presentation.Entry.DurationMs,["CloseDurationMs"]=presentation.Entry.CloseDurationMs,["OffsetDip"]=presentation.Entry.OffsetDip,["StartOpacity"]=presentation.Entry.StartOpacity,
    ["OpenCubic"]=ReferenceCardAnimation.OpenCubicBezier,["CloseCubic"]=ReferenceCardAnimation.CloseCubicBezier,["ShadowElevationDip"]=presentation.Entry.ShadowElevationDip,
    ["HasGrain"]=reference.HasGrain,["HasDivider"]=reference.HasDivider,["WidthDip"]=reference.Width,["HeightDip"]=reference.Height,["ContourThicknessDip"]=reference.ContourThicknessDip,["CornerRadiusDip"]=reference.CornerRadiusDip,
    ["LayoutMargin"]=$"{reference.LayoutMargin.Left},{reference.LayoutMargin.Top},{reference.LayoutMargin.Right},{reference.LayoutMargin.Bottom}",
    ["SummaryMargin"]=$"{reference.SummaryMargin.Left},{reference.SummaryMargin.Top},{reference.SummaryMargin.Right},{reference.SummaryMargin.Bottom}",
    ["RegularFont"]=reference.RegularFont,["MediumFont"]=reference.MediumFont,["Foreground"]=reference.Foreground,["Secondary"]=reference.Secondary,["Contour"]=reference.Contour,["NativeAcrylicActive"]=presentation.NativeAcrylicActive};
   shellChecks["ReferenceFlyoutVisuals"]=surfaceResult;
   if(!presentation.Entry.UnifiedRoot||!presentation.Entry.Completed||ncResult<0||nonClientEnabled!=0||presentation.Entry.StartOpacity!=0||
    reference.HasDivider||reference.HasGrain||reference.Width!=360||reference.ContourThicknessDip!=1||reference.CornerRadiusDip!=8||
    reference.LayoutMargin!=new Thickness(19,17,19,11)||reference.SummaryMargin!=new Thickness(0,11,38,11)||
    presentation.Entry.DurationMs!=250||presentation.Entry.CloseDurationMs!=167||presentation.Entry.OffsetDip!=36||presentation.Entry.ShadowElevationDip!=32||
    reference.NameSize!=13||reference.StatusSize!=11||reference.NumberSize!=36||reference.PercentSize!=18||!presentation.NativeAcrylicActive)
    throw new InvalidOperationException("Flyout differs from the literal source visual/animation parameters.");
   surfaceResult["Status"]="PASS";
  }
  catch(Exception error){CheckFailed("ReferenceGaps",error);}
  try
  {
   var cycles=new JsonArray();var result=new JsonObject{["Cycles"]=cycles};shellChecks["FlyoutLifecycle"]=result;
   for(int cycle=0;cycle<3;cycle++)
   {
    JsonObject? closing=dayWindow is {} existing?await CloseReferenceCard(existing):null;
    await DestroyDay();
    // Independent click cycles must exceed the OS double-click interval.
    // Otherwise the real click policy correctly routes a quick second UP to Settings.
    await Task.Delay(checked((int)VerifyGetDoubleClickTime())+25);
    // Test-only stress of external backdrop finalization after explicit UI-thread retirement.
    GC.Collect();GC.WaitForPendingFinalizers();GC.Collect();
    runtime.ReplayCallbackForSmoke(key,0x201);runtime.ReplayCallbackForSmoke(key,0x202);runtime.ReplayCallbackForSmoke(key,0x400);
    var watch=Stopwatch.StartNew();
    while((dayWindow is null||!dayWindow.IsPresented||!dayWindow.PresentationForSmoke().Entry.Completed)&&watch.Elapsed<TimeSpan.FromSeconds(3))await Task.Delay(16);
    var next=dayWindow??throw new InvalidOperationException("Day card did not reopen after backdrop retirement/finalization.");
    var frame=next.VisiblePanelBounds();var geometry=TrayShellGeometry.Resolve(runtime.AnchorFor(key)??throw new InvalidOperationException("Real tray RECT unavailable."));
    if(!next.IsPresented||!next.PresentationForSmoke().Entry.Completed||geometry.GapFromTaskbar(frame)!=geometry.GapPixels)
     throw new InvalidOperationException("Day card reopen animation or 12 DIP placement failed.");
    foreach(bool light in new[]{true,false,true})
    {
     var theme=DayModel(key)??throw new InvalidOperationException("Demo model unavailable for theme cycle.");theme.Light=light;next.ApplyModel(theme);
     await Task.Delay(32); // Observe the next theme/compositor turn; no window positioning.
     if(!next.PresentationForSmoke().NativeAcrylicActive)throw new InvalidOperationException("Acrylic was lost during in-place theme changes.");
    }
    if(next.PresentationForSmoke().Entry.MaterialConnections!=1)throw new InvalidOperationException("Theme changes replaced the owned external backdrop link.");
    cycles.Add((JsonNode)new JsonObject{["Cycle"]=cycle+1,["Hwnd"]=$"0x{next.NativeWindowHandle:x}",["GapPx"]=geometry.GapFromTaskbar(frame),["EntryCompleted"]=true,["Close"]=closing,["ThemeChanges"]=3,["MaterialConnections"]=next.PresentationForSmoke().Entry.MaterialConnections});
   }
   result["Status"]="PASS";
  }
  catch(Exception error){CheckFailed("FlyoutLifecycle",error);}
  try{await DestroyDay();await trayMenu.HideAsync();GC.Collect();GC.WaitForPendingFinalizers();GC.Collect();}catch(Exception error){CheckFailed("Cleanup",error);}
  bool success=new[]{"ZOrder3Levels","CoordinatesAfterFocus","ReferenceGaps","OwnerInvisible","RenameStable","MenuTypography","ReferenceFlyoutVisuals","FlyoutLifecycle"}.All(name=>shellChecks[name]?["Status"]?.GetValue<string>()=="PASS") && shellChecks["Cleanup"] is null;
  shellChecks["Overall"]=success?"PASS":"FAIL";SaveShellChecks();ReportHost(success?"shell-checks-pass":"shell-checks-fail");
 }
 private async Task<JsonObject> CloseReferenceCard(BatteryDayWindow card)
 {
  var completed=new TaskCompletionSource<JsonObject>(TaskCreationOptions.RunContinuationsAsynchronously);
  var watch=Stopwatch.StartNew();
  void Dismissed(object? sender,EventArgs args)
  {
   try
   {
    var entry=card.PresentationForSmoke().Entry;
    completed.TrySetResult(new JsonObject{["CloseCompleted"]=entry.CloseCompleted,["DurationMs"]=entry.CloseDurationMs,["MeasuredMs"]=watch.Elapsed.TotalMilliseconds,["FinalOpacity"]=entry.CurrentOpacity,["FinalShowing"]=entry.Showing});
   }
   catch(Exception error){completed.TrySetException(error);}
  }
  card.Dismissed+=Dismissed;
  try
  {
   card.Close();var result=await completed.Task.WaitAsync(TimeSpan.FromSeconds(3));
   if(result["CloseCompleted"]?.GetValue<bool>()!=true||result["DurationMs"]?.GetValue<int>()!=167||result["FinalOpacity"]?.GetValue<double>()!=0||result["FinalShowing"]?.GetValue<bool>()!=false)
    throw new InvalidOperationException("Reference close animation did not finish its167ms/fade0 before dismissal.");
   return result;
  }
  finally{card.Dismissed-=Dismissed;}
 }
 private static async Task<nint> ObserveForeground(nint expected)
 {
  var watch=Stopwatch.StartNew();nint actual;
  do{actual=VerifyGetForegroundWindow();if(actual==expected)return actual;await Task.Delay(16);}while(watch.Elapsed<TimeSpan.FromSeconds(1));
  return actual;
 }
 private static int ReferenceMenuGap(TrayShellSnapshot geometry)=>(int)Math.Round(8*geometry.Scale);
 [DllImport("user32.dll",EntryPoint="IsWindowVisible")][return:MarshalAs(UnmanagedType.Bool)]private static extern bool VerifyIsWindowVisible(nint hwnd);
 [DllImport("user32.dll",EntryPoint="GetDoubleClickTime")]private static extern uint VerifyGetDoubleClickTime();
 [DllImport("dwmapi.dll",EntryPoint="DwmGetWindowAttribute")]private static extern int VerifyDwmGetWindowAttribute(nint hwnd,int attribute,out int value,int size);
 [DllImport("user32.dll",EntryPoint="GetClassNameW",CharSet=CharSet.Unicode)]private static extern int VerifyGetClassName(nint hwnd,System.Text.StringBuilder name,int count);
 [DllImport("user32.dll",EntryPoint="GetForegroundWindow")]private static extern nint VerifyGetForegroundWindow();
 [DllImport("user32.dll",EntryPoint="SetForegroundWindow")][return:MarshalAs(UnmanagedType.Bool)]private static extern bool VerifySetForegroundWindow(nint hwnd);
 [DllImport("user32.dll",EntryPoint="FindWindowW",CharSet=CharSet.Unicode)]private static extern nint VerifyFindWindow(string name,string? title);
 [DllImport("user32.dll",EntryPoint="GetWindowThreadProcessId")]private static extern uint VerifyGetWindowThreadProcessId(nint hwnd,out uint pid);
 [DllImport("user32.dll",EntryPoint="AllowSetForegroundWindow")][return:MarshalAs(UnmanagedType.Bool)]private static extern bool VerifyAllowSetForegroundWindow(uint pid);
}
