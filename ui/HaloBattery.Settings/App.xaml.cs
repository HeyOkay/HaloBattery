using System.Diagnostics;
using HaloBattery.Settings.Controls;
using System.Runtime.InteropServices;
using Microsoft.UI.Xaml;
namespace HaloBattery.Settings;
public partial class App : Application
{
 private MainWindow? window;
 private BatteryDayWindow? dayWindow;
 private SettingsBridge? bridge;
 private bool creatingSettings;
 private bool stopping;
 private bool settingsResourcesInstalled;
 private BatteryDayModel? pendingDay;
 // Explicit identity prevents Windows from heuristically grouping this native
 // companion with an unrelated application. Set it before creating any UI.
 // https://learn.microsoft.com/windows/win32/api/shobjidl_core/nf-shobjidl_core-setcurrentprocessexplicitappusermodelid
 [DllImport("shell32.dll",CharSet=CharSet.Unicode,ExactSpelling=true)]
 private static extern int SetCurrentProcessExplicitAppUserModelID(string appId);
 public App()
 {
  var identityResult=SetCurrentProcessExplicitAppUserModelID("HaloBattery.Settings");
  if(identityResult<0)LogStartup("Setting application identity failed",Marshal.GetExceptionForHR(identityResult));
  else LogStartup("Application identity: HaloBattery.Settings");
  UnhandledException+=(_,e)=>LogStartup("Unhandled XAML exception",e.Exception);
  LogStartup("Before InitializeComponent");
  try{InitializeComponent();LogStartup("Initialized XAML resources");}
  catch(Exception error){LogStartup("InitializeComponent failed",error);throw;}
 }
 protected override async void OnLaunched(LaunchActivatedEventArgs args)
 {
  bridge=new SettingsBridge();
  try
  {
   var dispatcher=Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread();
   bridge.SetDispatcher(action=>dispatcher.TryEnqueue(()=>action()));
   bridge.CreateSettings=CreateSettingsAsync;
   bridge.ApplyDay=ApplyDay;
   bridge.CloseDay=CloseDay;
   bridge.HasDayWindow=()=>dayWindow is not null;
   bridge.Shutdown=ShutdownAsync;
   if(Environment.GetCommandLineArgs().Contains("--day-flyout"))
   {
    // Popup mode never constructs even a hidden Settings window or its model.
    // A double-click can supersede the card while the child is handshaking.
    // The parent's explicit Settings state then selects the requested window.
    if(await bridge.InitializeDayAsync() is {} settingsState)
     await CreateSettingsAsync(settingsState);
    else if(bridge.InitialDayModel is {} model)ApplyDay(model,true);
    else throw new InvalidDataException("Missing initial day model");
    bridge.StartReading();
    return;
   }
   EnsureSettingsResources();
   // Restore geometry before showing the lightweight splash. Backend startup
   // continues in parallel; the settings tree is built behind the same HWND.
   var initialState=bridge.InitializeAsync();
   var directory=InitialWindowStateDirectory();
   UiState? state=null;
   if(directory is null) { state=await initialState;directory=Path.GetFullPath(state.DataDir); }
   var saved=await new WindowStateStore(directory).LoadAsync();
   var owner=window=new MainWindow(bridge,UiState.Empty,directory,saved);
   TrackSettingsWindow(owner);
   owner.ShowStartupSplash();
   state??=await initialState;
   if(owner.IsClosingSettings) return;
   owner.ApplyState(state);
   bridge.Attach(owner);
   if(bridge.FixtureMode)owner.ShowSettingsWindow(state.Page,state.SelectedDeviceKey);
   await owner.CompleteStartupAsync();
   LogStartup("Activated native window");
  }
  catch(Exception error)
  {
   LogStartup("Window launch failed",error);
   bridge?.Dispose();
   if(window is not null)await window.ShutdownSettingsWindowAsync();
   Exit();
  }
 }
 private void TrackSettingsWindow(MainWindow owner)
 {
  owner.Closed+=(_,_)=>
  {
   if(ReferenceEquals(window,owner))window=null;
   if(dayWindow is null && !creatingSettings)FinishExit();
  };
 }
 private async Task CreateSettingsAsync(UiState state)
 {
  if(stopping)return;
  creatingSettings=true;
  try
  {
   EnsureSettingsResources();
   var directory=Path.GetFullPath(state.DataDir);
   var saved=await new WindowStateStore(directory).LoadAsync();
   window=new MainWindow(bridge!,state,directory,saved);
   TrackSettingsWindow(window);
   bridge!.Attach(window);
   window.ShowStartupSplash();
   await window.CompleteStartupAsync();
  }
  finally
  {
   creatingSettings=false;
   if(window is null && dayWindow is null)FinishExit();
  }
 }
 private void EnsureSettingsResources()
 {
  if(settingsResourcesInstalled)return;
  ScrollBarAppearance.Install(Resources);
  settingsResourcesInstalled=true;
 }
 private void ApplyDay(BatteryDayModel model,bool show)
 {
  if(stopping)return;
  if(dayWindow?.IsClosing==true)
  {
   // A previous close may still be flushing the pipe. With Settings alive,
   // create the next popup only after its old visual tree has been released.
   if(window is not null && show)pendingDay=model;
   else if(pendingDay is not null)pendingDay=model;
   return;
  }
  if(dayWindow is null)
  {
   if(!show)return;
   var owner=new BatteryDayWindow(model);
   dayWindow=owner;
   owner.RefreshRequested+=OnDayRefresh;
   owner.BeforeCloseAsync=async ()=>
   {
    bridge!.SendDayClosed();
    if(window is null && !creatingSettings)bridge.SendProcessClosing();
    await bridge.FlushAsync();
   };
   owner.Closed+=(_,_)=>
   {
    owner.RefreshRequested-=OnDayRefresh;
    owner.BeforeCloseAsync=null;
    if(ReferenceEquals(dayWindow,owner))dayWindow=null;
    if(pendingDay is {} next && !stopping)
    {
     pendingDay=null;
     ApplyDay(next,true);
    }
    if(window is null && dayWindow is null && !creatingSettings)FinishExit();
   };
  }
  else dayWindow.ApplyModel(model);
  if(show)
  {
   var anchor=model.Anchor;var work=model.Work;
   if(anchor.Length<2 || work.Length<4)throw new InvalidDataException("Missing day placement");
   dayWindow.ShowAt(new Windows.Graphics.RectInt32(anchor[0],anchor[1],
    anchor.Length>=4?Math.Max(0,anchor[2]-anchor[0]):0,anchor.Length>=4?Math.Max(0,anchor[3]-anchor[1]):0),
    new Windows.Graphics.RectInt32(work[0],work[1],Math.Max(1,work[2]-work[0]),Math.Max(1,work[3]-work[1])),model.Scale);
   bridge!.SendDayVisible();
  }
 }
 private void CloseDay()
 {
  pendingDay=null;
  dayWindow?.Close();
 }
 private void OnDayRefresh(object? sender,EventArgs args)=>bridge?.RequestDayRefresh();
 private async Task ShutdownAsync()
 {
  if(stopping)return;
  stopping=true;
  if(window is not null)await window.ShutdownSettingsWindowAsync();
  dayWindow?.Close();
  if(dayWindow is null)FinishExit();
 }
 private void FinishExit()
 {
  stopping=true;
  bridge?.Dispose();
  bridge=null;
  Exit();
 }
 private static string? InitialWindowStateDirectory()
 {
  var args=Environment.GetCommandLineArgs();
  string Value(string name){var at=Array.IndexOf(args,name);return at>=0&&at+1<args.Length?args[at+1]:"";}
  var fixture=Value("--fixture-state");
  if(fixture.Length>0)
  {
   // Fixture JSON contains illustrative paths; it must never touch a profile.
   var output=Value("--verify-dir");
   return output.Length>0?Path.GetFullPath(output):Path.Combine(
    Path.GetDirectoryName(Path.GetFullPath(fixture))!,"native-window-state-"+Environment.ProcessId);
  }
  var profile=Value("--data-dir");
  return profile.Length>0?Path.GetFullPath(profile):null;
 }
 private static void LogStartup(string stage,Exception? error=null)
 {
  if(error is not null)Console.Error.WriteLine(error);
  // Fixture diagnostics stay beside the explicitly selected test fixture.
  // Production launches do not create diagnostic files or touch user settings.
  var args=Environment.GetCommandLineArgs();var at=Array.IndexOf(args,"--fixture-state");
  if(at<0||at+1>=args.Length)return;
  try
  {
   var directory=Path.GetDirectoryName(Path.GetFullPath(args[at+1]))!;
   var line=$"{DateTimeOffset.UtcNow:O} {stage}; base={AppContext.BaseDirectory}; appPri={File.Exists(Path.Combine(AppContext.BaseDirectory,"HaloBattery.Settings.pri"))}; appXbf={File.Exists(Path.Combine(AppContext.BaseDirectory,"App.xbf"))}";
   if(error is not null)line+="\n"+error;
   if(stage=="Activated native window")
    foreach(ProcessModule module in Process.GetCurrentProcess().Modules)
     if(module.ModuleName.StartsWith("Microsoft.UI.Xaml",StringComparison.OrdinalIgnoreCase)||module.ModuleName.StartsWith("Microsoft.WindowsAppRuntime",StringComparison.OrdinalIgnoreCase))line+="\n"+module.FileName;
   File.AppendAllText(Path.Combine(directory,"native-errors.log"),line+Environment.NewLine,System.Text.Encoding.UTF8);
  }
  catch(Exception loggingError){Debug.WriteLine(loggingError);}
 }
}
