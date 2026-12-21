using System.Diagnostics;
using HaloBattery.Settings.Controls;
using System.Runtime.InteropServices;
using Microsoft.UI.Xaml;
namespace HaloBattery.Settings;
public partial class App : Application
{
 private MainWindow? window;
 private UnifiedTrayHost? trayHost;
 // Explicit identity prevents Windows from heuristically grouping this native
 // companion with an unrelated application. Set it before creating any UI.
 // https://learn.microsoft.com/windows/win32/api/shobjidl_core/nf-shobjidl_core-setcurrentprocessexplicitappusermodelid
 [DllImport("shell32.dll",CharSet=CharSet.Unicode,ExactSpelling=true)]
 private static extern int SetCurrentProcessExplicitAppUserModelID(string appId);
 public App()
 {
  var identityResult=SetCurrentProcessExplicitAppUserModelID(HaloBattery.Tray.Notifications.NativeNotificationState.AppUserModelId);
  if(identityResult<0)LogStartup("Setting application identity failed",Marshal.GetExceptionForHR(identityResult));
  else LogStartup("Application identity: HaloBattery");
  UnhandledException+=(_,e)=>LogStartup("Unhandled XAML exception",e.Exception);
 }
 protected override async void OnLaunched(LaunchActivatedEventArgs args)
 {
  // Application.Resources is unavailable in Application.Start's construction
  // callback with explicit runtime activation. Preserve the accepted resource
  // dictionary, loading it only after the application has been launched.
  Microsoft.UI.Xaml.XamlTypeInfo.XamlControlsXamlMetaDataProvider.Initialize();
  LogStartup("Before InitializeComponent");
  try{InitializeComponent();LogStartup("Initialized XAML resources");}
  catch(Exception error){LogStartup("InitializeComponent failed",error);throw;}

  if(!Environment.GetCommandLineArgs().Contains("--fixture-state"))
  {
   var connection=UnifiedProgram.Connection??throw new InvalidOperationException("Missing tray parent connection.");
   trayHost=new UnifiedTrayHost(this,connection);
   connection.Bind(trayHost);
   return;
  }
  var bridge=new SettingsBridge();
  try
  {

   // Restore geometry before showing the lightweight splash. Backend startup
   // continues in parallel; the settings tree is built behind the same HWND.
   var initialState=bridge.InitializeAsync();
   var directory=InitialWindowStateDirectory();
   UiState? state=null;
   if(directory is null) { state=await initialState;directory=Path.GetFullPath(state.DataDir); }
   var saved=await new WindowStateStore(directory).LoadAsync();
   window=new MainWindow(bridge,UiState.Empty,directory,saved);
   window.Closed+=(_,_)=>bridge.Dispose();
   window.ShowStartupSplash();
   state??=await initialState;
   if(window.IsClosingSettings) return;
   window.ApplyState(state);
   bridge.Attach(window);
   if(bridge.FixtureMode)window.ShowSettingsWindow(state.Page,state.SelectedDeviceKey);
   await window.CompleteStartupAsync();
   LogStartup("Activated native window");
  }
  catch(Exception error)
  {
   LogStartup("Window launch failed",error);
   bridge.Dispose();
   if(window is not null)await window.ShutdownSettingsWindowAsync();
   Exit();
  }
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
  var profile=Value("--profile-dir");
  if(profile.Length==0)profile=Value("--data-dir");
  return profile.Length>0?Path.GetFullPath(profile):null;
 }
 private static void LogStartup(string stage,Exception? error=null)
 {
  UiEventLog.Write(stage,error);
  if(error is not null)Console.Error.WriteLine(error);
  // Fixture diagnostics stay beside the explicitly selected test fixture.
  // Production launches do not create diagnostic files or touch user settings.
  var args=Environment.GetCommandLineArgs();var at=Array.IndexOf(args,"--fixture-state");
  if(at<0||at+1>=args.Length)return;
  try
  {
   var directory=Path.GetDirectoryName(Path.GetFullPath(args[at+1]))!;
   var appPri=Path.Combine(AppContext.BaseDirectory,typeof(App).Assembly.GetName().Name+".pri");
   var line=$"{DateTimeOffset.UtcNow:O} {stage}; base={AppContext.BaseDirectory}; appPri={File.Exists(appPri)}; appXbf={File.Exists(Path.Combine(AppContext.BaseDirectory,"App.xbf"))}";
   if(error is not null)line+="\n"+error;
   if(stage=="Activated native window")
    foreach(ProcessModule module in Process.GetCurrentProcess().Modules)
     if(module.ModuleName.StartsWith("Microsoft.UI.Xaml",StringComparison.OrdinalIgnoreCase)||module.ModuleName.StartsWith("Microsoft.WindowsAppRuntime",StringComparison.OrdinalIgnoreCase))line+="\n"+module.FileName;
   File.AppendAllText(Path.Combine(directory,"native-errors.log"),line+Environment.NewLine,System.Text.Encoding.UTF8);
  }
  catch(Exception loggingError){Debug.WriteLine(loggingError);}
 }
}
