using System.Text.Json.Nodes;
using HaloBattery.Core.Rendering;
using HaloBattery.Core.Presentation;
using HaloBattery.Core.History;
using SkiaSharp;
using System.Runtime.InteropServices;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Localization;
using HaloBattery.Core.Memory;
using HaloBattery.Tray.Shell;
using HaloBattery.Tray.Notifications;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Windowing;
using Microsoft.Windows.AppNotifications;
using Windows.Foundation;
using Windows.Graphics;
namespace HaloBattery.Settings;

internal sealed partial class UnifiedTrayHost : ITrayPresentation,IDisposable
{
 private readonly App app;
 private readonly TrayLifetimeWindow lifetime;
 private readonly HashSet<BatteryDayWindow> ownedDays=[];
 private readonly Dictionary<MainWindow,TaskCompletionSource> settingsClosures=[];
 private readonly RemoteTrayRuntime runtime;
 private readonly UiPipeConnection connection;
 private readonly Microsoft.UI.Dispatching.DispatcherQueue uiQueue=Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread();
 private readonly TrayContextMenu trayMenu;
 private readonly OwnerAffinityDispatcher uiDispatcher=UnifiedProgram.UiDispatcher ?? throw new InvalidOperationException("Unified UI dispatcher is not initialized.");
 private BatteryDayWindow? dayWindow;
 private string settingsPage="general";
 private readonly MemoryTrimmer memory=new();
 private readonly Localizer localizer=new();
 private MainWindow? settings;
 private SettingsBridge? bridge;
 private bool disposed;
 private string? selectedKey;
 private readonly string? reportPath;
 private bool toastRegistered;
 private string? toastRegistrationError;
 private Task? openingSettings;
 private readonly IconRenderer previewRenderer=new();
 private string T(string key)=>localizer.Translate(key,runtime.Config["language"]?.GetValue<string>()??"en");
 internal UnifiedTrayHost(App app,UiPipeConnection connection)
 {
  this.app=app;this.connection=connection;
  lifetime=new TrayLifetimeWindow(Log);
  var options=TrayOptions.Parse(connection.PublicArguments);
  reportPath=options.ReportPath;
  trayMenu=new(Log);trayMenu.Hidden+=()=>{memory.SurfaceClosed("menu");ReconsiderUiIdle();};
  runtime=new RemoteTrayRuntime(connection.Peer,connection.InitialSnapshot,uiDispatcher);
  runtime.SnapshotChanged+=OnSnapshot;
  runtime.CommandFailed+=OnRemoteCommandFailed;
  runtime.ActivityChanged+=ReconsiderUiIdle;
  runtime.SettingsPreviewInvalidated+=()=>{previewSession?.Invalidate();bridge?.RefreshDirectState();};
  try { AppNotificationManager.Default.Register();toastRegistered=true; }
  catch(Exception error) {toastRegistrationError=error.ToString();System.Diagnostics.Debug.WriteLine(error);}
  ReportHost("initialized");
  if(options.ReportPath is not null) memory.Completed+=result=>
  {
   var line=new JsonObject { ["Utc"]=DateTimeOffset.UtcNow.ToString("O"),["BeforeWS"]=result.Before.WorkingSetBytes,["AfterWS"]=result.After.WorkingSetBytes,["PrivateBytes"]=result.After.PrivateBytes,["Success"]=result.Success }.ToJsonString();
   File.AppendAllText(options.ReportPath+".trims.jsonl",line+Environment.NewLine);
  };
  memory.Completed += DemoMemoryDiagnostics.RecordTrim;
  memory.ColdStartCompleted();
  if(options.UiSmoke)StartShellVerificationWindow();
  StartDemoShellDiagnostics(options);
  StartProfileFeatureChecks();
  // Startup version/update planning belongs to the persistent tray process.
 }
 private void OnSnapshot() {
  bridge?.RefreshDirectState();
  if(whatsNewWindow is { IsClosed:false, HasWidgetOffer:true } notes)notes.SyncWidgetMode(WidgetMode, WidgetAll, WidgetPreviewStyle.FromConfig(runtime.Config));
  if(dayWindow is {IsClosing:false} card && dayKey is { } key && DayModel(key) is { } model)ApplyDay(card,model);
 }
 private void ApplyDay(BatteryDayWindow card,BatteryDayModel model) {
  card.ApplyModel(model);
 }
 private string? dayKey;
 private bool AppLight=>new Windows.UI.ViewManagement.UISettings().GetColorValue(Windows.UI.ViewManagement.UIColorType.Background).R>127;
 private BatteryDayModel? DayModel(string key) {
  if(runtime.DayCard(key,AppLight) is not { } d)return null;
  return new() { Key=d.Key,Name=d.Name,Kind=d.Kind,Level=d.Level,Approx=d.Approximate,Approximate=d.Approximate,
   Remaining=d.Remaining,Status=d.Status,Today=d.Today,Time=d.Time,Legend=d.Legend,InfoTitle=d.InfoTitle,InfoBody=d.InfoBody,NoHistory=d.NoHistory,
   Light=d.Light,Progress=d.Progress,ForecastEnd=d.ForecastEnd,ForecastEndLevel=d.ForecastEndLevel,
   TimeTicks=d.TimeTicks.Select(t=>new BatteryDayAxisTick{Position=t.Position,Label=t.Label}).ToArray(),
   Bins=d.Bins.Select(b=>new BatteryDayBin{Level=b.Level,Coverage=b.Coverage,Charging=b.Charging,ChargingKnown=b.ChargingKnown,ChargingFraction=b.ChargingFraction,Approximate=b.Approximate,Observed=b.Observed,Forecast=b.Forecast}).ToArray() };
 }
 private void CloseDay()
 {
  if(dayWindow is not {} card)return;
  if(card.IsDismissed){dayWindow=null;dayKey=null;_=ObserveRetireDay(card);}
  else card.Close();
 }
 private BatteryDayWindow? pendingDayReuse;
 internal bool NextDayShowIsNonActivatingProbe {get;set;}
 private readonly Dictionary<BatteryDayWindow,Task> retiringDays=new();
 private Task RetireDay(BatteryDayWindow card,bool deferForInputSwitch=false) {
  if(retiringDays.TryGetValue(card,out var pending)){if(!deferForInputSwitch)card.CompleteInputSwitchRetirement();return pending;}
  async Task Retire() {await Task.Yield();try {await card.DestroyAsync(deferForInputSwitch);}finally{retiringDays.Remove(card);}}
  var retirement=Retire();retiringDays[card]=retirement;return retirement;
 }
 private async Task ObserveRetireDay(BatteryDayWindow card) {
  try {await RetireDay(card,deferForInputSwitch:true);}catch(Exception error){Log("day retirement error "+error);ReportHost("day-retirement-error",error.ToString());}
 }
 private async Task DestroyDay() {
  pendingDayReuse=null;dayWindow=null;dayKey=null;
  foreach(var owned in ownedDays.ToArray())await RetireDay(owned);
  if(retiringDays.Count>0)await Task.WhenAll(retiringDays.Values.ToArray());
 }
 private static void Log(string message)=>HaloBattery.Tray.Diagnostics.TrayTrace.Log(message);
 public void BindDispatchOwner(Func<Func<bool>,bool> owner)=>uiDispatcher.Bind(owner);
 private bool TryEnqueueUi(Action action)=>uiDispatcher.TryEnqueue(action);
 public void Dispatch(Action action)=>TryEnqueueUi(()=>{try{action();}catch(Exception e){Log(e.ToString());ReportHost("dispatch-error",e.ToString());}});
 private Task? showingDay;
 private int dayGeneration;
 public void ShowFlyout(TrayDeviceView device,TrayAnchor position) {if(!disposed&&!exiting){CancelUiIdle();showingDay=OpenDay(device,position);}}
 private async Task OpenDay(TrayDeviceView device,TrayAnchor position)
 {
  int generation=++dayGeneration;
  bool nonActivatingProbe=NextDayShowIsNonActivatingProbe;NextDayShowIsNonActivatingProbe=false;
  try {
  Log($"LMB day Flyout requested {position}");
  // Hide the old menu now; its UI-thread native retirement does not gate entry.
  trayMenu.Hide();
  if(disposed||exiting||generation!=dayGeneration)return;
  if(dayWindow is {IsClosing:false,IsDismissed:false} && dayKey==device.Key){CloseDay();return;}
  if(dayWindow is {IsClosing:true,CanReuse:true} closingCard)
  {
   // The reference queues only the latest request while its167ms exit finishes.
   // Dismissed leaves this hidden instance alive for that pending request only.
   pendingDayReuse=closingCard;bool dismissed=await closingCard.WaitForDismissalAsync();
   if(disposed||exiting||generation!=dayGeneration)return;
   if(ReferenceEquals(pendingDayReuse,closingCard))pendingDayReuse=null;
   // Forced teardown completes the wait with false. Never reuse that owner;
   // a cancelled animation on a still-live owner may instead start fresh entry.
   if(!dismissed&&!closingCard.CanReuse&&ReferenceEquals(dayWindow,closingCard)){dayWindow=null;dayKey=null;}
  }
  if(disposed||exiting||generation!=dayGeneration)return;
  if(DayModel(device.Key) is not { } model){_=ShowSettings(null,"general");return;}
  var card=dayWindow;
  if(card is not {CanReuse:true})
  {
   string surfaceId="day-"+Guid.NewGuid().ToString("N");
   card=new BatteryDayWindow(model);dayWindow=card;ownedDays.Add(card);memory.SurfaceOpened(surfaceId);
   var owner=card;
   owner.Dismissed+=(_,_)=>
   {
    Log("day Flyout dismissed");
    if(ReferenceEquals(pendingDayReuse,owner))return;
    if(ReferenceEquals(dayWindow,owner)){dayWindow=null;dayKey=null;}
    _=ObserveRetireDay(owner);
   };
   void DayOwnerClosed(object sender,WindowEventArgs args)
   {
    owner.Closed-=DayOwnerClosed;
    ownedDays.Remove(owner);
    if(ReferenceEquals(dayWindow,owner)){dayWindow=null;dayKey=null;}
    if(ReferenceEquals(pendingDayReuse,owner))pendingDayReuse=null;
    memory.SurfaceClosed(surfaceId);
    ReconsiderUiIdle();
   }
   owner.Closed+=DayOwnerClosed;
   owner.RefreshRequested+=(_,_)=>{if(ReferenceEquals(dayWindow,owner)&&dayKey is {} key&&DayModel(key) is {} next)ApplyDay(owner,next);};
  }
  dayKey=device.Key;
  card.ApplyModel(model);
  card.NextShowIsNonActivatingProbe=nonActivatingProbe;
  card.ShowAt(TrayShellGeometry.Resolve(position));
  Log("day Flyout shown source=review-kofi-546 BatteryDayWindow");
  }catch(Exception e)
  {
   if(generation==dayGeneration)
   {
    pendingDayReuse=null;
    if(dayWindow is {} failed){dayWindow=null;dayKey=null;_=ObserveRetireDay(failed);}
   }
   Log("day error "+e);ReportHost("day-error",e.ToString());
  }
 }
 public void ShowSettings(TrayDeviceView device) {if(disposed||exiting)return;CancelUiIdle();int generation=++dayGeneration;showingSettings=OpenSettingsFromTray(device.Key,generation);}
 private Task? showingSettings;
 private async Task OpenSettingsFromTray(string key,int generation) {
  try {
   // DBLCLK supersedes the first click immediately. Use the existing retirement
   // API: it synchronously cancels Composition/Hide before its queued cleanup,
   // without invoking Close() or waiting for the normal167ms dismiss animation.
   var interrupted=ownedDays.Select(card=>card.DestroyAsync()).ToArray();
   await trayMenu.HideAsync();await Task.WhenAll(interrupted);
   if(disposed||exiting||generation!=dayGeneration)return;
   await DestroyDay();
   if(disposed||exiting||generation!=dayGeneration)return;await ShowSettings(key,"devices");
  }
  catch(Exception e){Log("double-click Settings error "+e);ReportHost("settings-error",e.ToString());}
 }
 public void ShowContextMenu(TrayDeviceView device,TrayAnchor position) {
  if(disposed||exiting)return;CancelUiIdle();trayMenu.PrepareActivation(position);showingMenu=OpenContextMenu(device,position);shellMenuInvocation?.TrySetResult();
 }
 private async Task OpenContextMenu(TrayDeviceView device,TrayAnchor position)
 {
  int generation=++dayGeneration;
  try {
  Log($"RMB Menu requested {position}");pendingDayReuse=null;CloseDay();if(disposed||exiting||generation!=dayGeneration)return;
  var current=runtime.FindTrayDevice(device.Key);
  string detail=current is null?"":localizer.DeviceState(current,runtime.EstimatedTime(current),runtime.Config["language"]?.GetValue<string>()??"en");
  var actions=new TrayMenuActions((key,page)=>{_=ShowSettings(key,page);},runtime.RequestRefresh,()=>runtime.WriteDiagnostics(),Exit,
   (key,value)=>runtime.SetDeviceSetting("lows",key,value.HasValue?JsonValue.Create(value.Value):null),
   key=>runtime.SetDeviceSetting("hidden",key,JsonValue.Create(true)),runtime.RenameDevice)
   {
    UpdateLabel=UpdateMenuLabel(),
    Update=string.IsNullOrEmpty(runtime.UpdateSnapshot.Version)?null:()=>{_=ObserveSettingsActionAsync(()=>runtime.StartUpdateAsync());},
    SettingsFallback=settingsFallback,
    Preferences=settingsFallback?BuildPreferencesFallback():[]
   };
  var entries=TrayMenuModel.Build(localizer,runtime.Config["language"]?.GetValue<string>()??"en",runtime.Config,HaloBattery.Core.Metadata.ApplicationVersion.Current,()=>runtime.FindTrayDevice(device.Key),detail,actions);
  await ShowMenuCore(position,entries,generation);
  }catch(Exception e){if(generation==dayGeneration)trayMenu.Hide();Log("menu preparation failed "+e);ReportHost("menu-error",e.ToString());}
 }
 private string? UpdateMenuLabel()
 {
  var update=runtime.UpdateSnapshot;
  if(string.IsNullOrEmpty(update.Version))return null;
  string key=HaloBattery.Core.Updates.UpdateItemText.Key(update);
  return localizer.Translate(key,runtime.Config["language"]?.GetValue<string>()??"en",parameters:
   new Dictionary<string,object?>{{"version",update.Version},{"progress",update.Progress}});
 }
 private bool settingsFallback;
 private Task? showingMenu;
 private async Task ShowMenuCore(TrayAnchor position,IReadOnlyList<TrayMenuEntry> entries,int generation) {
  try{trayMenu.Language=runtime.Config["language"]?.GetValue<string>()??"en";await trayMenu.ShowAsync(position,entries,AppLight,null);if(trayMenu.IsOpen)memory.SurfaceOpened("menu");}
  catch(Exception e){if(generation==dayGeneration)trayMenu.Hide();Log("menu failed "+e);ReportHost("menu-error",e.ToString());memory.SurfaceClosed("menu");}
 }
 private void ReportHost(string stage,string? error=null)
 {
  if(reportPath is null)return;
  try
  {
   var data=new JsonObject{["Utc"]=DateTimeOffset.UtcNow.ToString("O"),["Stage"]=stage,["ToastRegistered"]=toastRegistered,["ToastRegistrationError"]=toastRegistrationError,["Error"]=error};
   Directory.CreateDirectory(Path.GetDirectoryName(reportPath)!);
   File.WriteAllText(reportPath+".host.json",data.ToJsonString());
  }
  catch(Exception failure){System.Diagnostics.Debug.WriteLine(failure);}
 }
 private async Task ShowSettings(string? key,string page="devices")
 {
  CancelUiIdle();
  selectedKey=key;settingsPage=page;int generation=++dayGeneration;
  if(disposed||exiting)return;
  await trayMenu.HideAsync();
  if(disposed||exiting||generation!=dayGeneration)return;
  await DestroyDay();
  if(disposed||exiting||generation!=dayGeneration)return;
  if(openingSettings is not null){await openingSettings;if(!disposed&&!exiting&&settings is {IsClosingSettings:false})settings.ShowSettingsWindow(settingsPage,selectedKey);return;}
  if(settings is {IsClosingSettings:false}) {settings.ShowSettingsWindow(settingsPage,selectedKey);return;}
  if(settings is not null)return;
  openingSettings=OpenSettingsCore();await openingSettings;
 }
 private async Task OpenSettingsCore()
 {
  Log("Settings opening");memory.SurfaceOpened("settings");
  var openingClock=System.Diagnostics.Stopwatch.StartNew();
  var phaseClock=System.Diagnostics.Stopwatch.StartNew();
  void Phase(string name) {Log($"Settings phase={name} elapsed={phaseClock.Elapsed.TotalMilliseconds:F1}ms total={openingClock.Elapsed.TotalMilliseconds:F1}ms");phaseClock.Restart();}
  SettingsBridge? createdBridge=null;MainWindow? createdWindow=null;SettingsPreviewSession? createdPreview=null;
  try
  {
   // Always yield before completion so the opening task is installed before cleanup.
   await Task.Yield();
   if(disposed||exiting)return;
   createdPreview=new SettingsPreviewSession(runtime);
   var catalog=new HaloBattery.Core.Iconify.IconifyCatalogService(runtime.Paths.DataDirectory,Path.Combine(AppContext.BaseDirectory,"Assets","IconifyRegistry"));
   settingsCatalog=catalog;
   createdBridge=new SettingsBridge(State,Command,createdPreview.Render,(request,token)=>RequestCatalogAsync(catalog,request,token),catalog,OnSettingsVisibilityChanged,runtime.FlushAsync);
   var state=await createdBridge.InitializeAsync();
   Phase("bridge");
   var saved=await new WindowStateStore(runtime.Paths.DataDirectory).LoadAsync();
   Phase("window-state");
   if(disposed||exiting)return;
   createdWindow=new MainWindow(createdBridge,state,runtime.Paths.DataDirectory,saved){ReuseSettingsWindow=true};
   Phase("constructor");
   var owner=createdWindow;var ownerBridge=createdBridge;var ownerPreview=createdPreview;
   var closed=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);settingsClosures.Add(owner,closed);
   owner.PrepareInitialSettingsView(settingsPage,selectedKey);
   settings=owner;bridge=ownerBridge;previewSession=ownerPreview;
   void OwnerClosed(object sender,WindowEventArgs args)
   {
    owner.Closed-=OwnerClosed;
    Log("Settings closed");ownerBridge.Dispose();ownerPreview.Dispose();settingsClosures.Remove(owner);closed.TrySetResult();
    if(ReferenceEquals(settings,owner)){settings=null;bridge=null;previewSession=null;settingsCatalog=null;if(!disposed)memory.SurfaceClosed("settings");}
    RecordRetiredSettingsForFeatureChecks(owner);
   }
   owner.Closed+=OwnerClosed;
   ownerBridge.Attach(owner);owner.ShowStartupSplash();
   Phase("splash-start");
   await owner.CompleteStartupAsync();
   Phase("complete-startup");
   if(!disposed && !exiting && !owner.IsClosingSettings && !owner.IsSettingsWindowHidden)owner.ShowSettingsWindow(settingsPage,selectedKey);
   Phase("reveal");
   settingsFallback=false;
   Log("Settings shown");
  }
  catch(Exception error)
  {
   settingsFallback=true;
   Log("Settings error: "+error);ReportHost("settings-error",error.ToString());
   if(createdWindow is not null)await createdWindow.DestroySettingsWindowAsync();
  }
  finally
  {
   openingSettings=null;
   if(createdWindow is null){createdBridge?.Dispose();createdPreview?.Dispose();if(!disposed)memory.SurfaceClosed("settings");}
  }
 }
 private UiState State()
 {
  var cfg=runtime.Config;
  var language=cfg["language"]?.GetValue<string>()??"en";
  var result=new UiState
  {
   Version=HaloBattery.Core.Metadata.ApplicationVersion.Current,Language=language,
   DataDir=runtime.Paths.DataDirectory,StatusPath=runtime.Paths.StatusPath,Page=settingsPage,
   SelectedDeviceKey=selectedKey,IconLightTaskbar=runtime.LightTaskbar,Autostart=runtime.AutostartEnabled
  };
  foreach(var pair in cfg)result.Settings[pair.Key]=SettingsJson.Element(pair.Value);
  result.Labels=SettingsParityCatalog.Labels(localizer,language);
  result.Devices=runtime.SettingsDevices.Select(d=>
  {
   var preferences=SettingsDevicePreferences.Read(cfg,d);
   var custom=runtime.CustomSelection(d.Key);
   return new DeviceState
   {
    Key=d.Key,CustomIconId=custom?.AssetId??"",CustomIconName=custom?.IconId??"",
    CustomIconUnavailable=custom is {Available:false},Name=preferences.Name,
    Description=runtime.SettingsDescription(d),Kind=DevicePresentationKind.Automatic(d),
    Pictogram=preferences.Pictogram,Level=d.Level,Charging=d.ChargingKnown?d.Charging:null,
    Online=d.Online,Paused=d.PollingPaused,Hidden=preferences.Hidden,LowOnly=preferences.LowOnly,LowOverride=preferences.LowOverride,
    Controller=preferences.Controller,Brand=preferences.Brand,BrandColor=preferences.BrandColor
   };
  }).OrderBy(d=>d.Name,StringComparer.OrdinalIgnoreCase).ToList();
  if(!result.Devices.Any(d=>d.Key==selectedKey))selectedKey=result.Devices.FirstOrDefault()?.Key;
  result.SelectedDeviceKey=selectedKey;
  result.Ring=runtime.SettingsPreviewOptions(selectedKey,out _).Ring;
  result.Options.Languages=localizer.Languages.Values.Select(l=>UiOption.Create(l.Code,l.Name)).ToList();
  int Integer(string key,int fallback)=>cfg[key] is JsonValue number && number.TryGetValue<int>(out int value)?value:fallback;
  result.Options.Intervals=SettingsParityCatalog.Intervals(localizer,language,Integer("interval",HaloBattery.Core.Config.ConfigStore.DefaultPollIntervalSeconds)).Select(o=>UiOption.Create(o.Value,o.Label)).ToList();
  result.Options.Thresholds=SettingsParityCatalog.Thresholds(localizer,language,Integer("low",20)).Select(o=>UiOption.Create(o.Value,o.Label)).ToList();
  result.Options.Pictograms=SettingsParityCatalog.Pictograms(localizer,language).Select(o=>UiOption.Create(o.Value,o.Label)).ToList();
  result.Options.Brands=SettingsParityCatalog.Brands(localizer,language).Select(o=>UiOption.Create(o.Value,o.Label)).ToList();
  result.Options.IconThemes=SettingsParityCatalog.IconThemes(localizer,language,cfg["icon_theme"]?.GetValue<string>()??"auto").Select(o=>UiOption.Create(o.Value,o.Label)).ToList();
  result.Options.RingColors=SettingsParityCatalog.RingColors(localizer,language).Select(o=>UiOption.Create(o.Value,o.Label)).ToList();
  var disabled=HaloBattery.Core.Config.ProviderPolicy.Disabled(cfg);
  result.Providers=SettingsParityCatalog.Families(localizer,language,disabled).Select(f=>new ProviderState{Name=f.Name,Label=f.Label,Enabled=f.Enabled}).ToList();
  var update=runtime.UpdateSnapshot;
  result.Update=new(){Version=update.Version,Progress=update.Progress,InstallOk=update.InstallOk,Status=update.Status,Message=update.Message};
  return result;
 }
 private void Command(string name,JsonObject args)
 {
  string Text(string key)=>args[key]?.GetValue<string>()??"";
  bool Boolean(string key)=>args[key] is JsonValue value && value.TryGetValue<bool>(out bool enabled)
   ? enabled : throw new ArgumentException("A boolean is required: "+key);
  switch(name)
  {
   case "setGlobal":
    if(Text("key")=="autostart")runtime.SetAutostart(Boolean("value"));
    else runtime.SetSetting(Text("key"),args["value"]?.DeepClone());
    break;
   case "setDevice":
    string field=Text("field"),key=Text("deviceKey");
    // Fence a queued catalog Apply before the builtin selection clears its binding.
    if(field=="pictogram")iconSelectionRevisions.Advance(key);
    runtime.SetDevicePreference(key,field,args["value"]?.DeepClone());
    break;
   case "setProvider":runtime.SetProviderEnabled(Text("name"),Boolean("enabled"));break;
   case "setIconContent":runtime.SetIconContent(Text("mode"));break;
   case "refresh":runtime.RequestRefresh();break;
   case "diagnostics":runtime.WriteDiagnostics();break;
   case "checkUpdate":_=ObserveSettingsActionAsync(()=>runtime.CheckUpdateAsync());break;
   case "startUpdate":_=ObserveSettingsActionAsync(()=>runtime.StartUpdateAsync());break;
   case "openData":_=OpenSettingsDataFolderAsync();break;
   case "openWebsite" or "openDiscord" or "openProject" or "openIssue" or "openKofi":_=OpenSettingsLinkAsync(name);break;
   case "showWhatsNew":ShowWhatsNew();break;
   case "quit":Exit();break;
   case "selectDevice":
    if(!runtime.SettingsDevices.Any(d=>d.Key==Text("deviceKey")))throw new ArgumentException("Device no longer available.");
    selectedKey=Text("deviceKey");break;
   default:throw new ArgumentException("Unknown settings command: "+name);
  }
 }
 public void Notify(BatteryNotification notification)
 {
  var xml=new System.Xml.Linq.XElement("toast",new System.Xml.Linq.XElement("visual",new System.Xml.Linq.XElement("binding",new System.Xml.Linq.XAttribute("template","ToastGeneric"),new System.Xml.Linq.XElement("text",notification.Title),new System.Xml.Linq.XElement("text",notification.Text))));
  // App SDK names the history-only flag SuppressDisplay. Keep the system
  // entry silent too, since the tray owns low-battery sound reminders.
  if(notification.SuppressPopup)
   xml.Add(new System.Xml.Linq.XElement("audio",new System.Xml.Linq.XAttribute("silent","true")));
  var entry = new AppNotification(xml.ToString()) { SuppressDisplay = notification.SuppressPopup };
  if (notification.IsWarning)
  {
   var id = BatteryWarningId.ForDevice(notification.DeviceKey);
   entry.Tag = id.Tag;
   entry.Group = id.Group;
  }
  AppNotificationManager.Default.Show(entry);
 }
 private bool exiting;
 public async void Exit()
 {
  if(disposed||exiting||quitRequested)return;
  quitRequested=true;CancelUiIdle();
  try
  {
   if(bridge is {} activeBridge)await activeBridge.CompleteCatalogWritesAsync();
   await runtime.FlushAsync();
   await connection.Peer.CallAsync("quit",new(){["exitCode"]=Environment.ExitCode}).WaitAsync(TimeSpan.FromSeconds(10));
  }
  catch(Exception error){Log("Quit parent request failed "+error);await ShutdownUiAsync();}
 }
 private bool quitRequested;
 private async Task ShutdownUiAsync()
 {
  if(exiting||disposed)return;exiting=true;UnifiedProgram.ExitRequested=true;++dayGeneration;
  Log("Exit requested");
  try
  {
   await trayMenu.HideAsync();
   if(showingDay is {} day)await day;
   if(showingMenu is {} menu)await menu;
   if(showingSettings is {} fromTray)await fromTray;
   if(openingSettings is {} opening)await opening;
   if(bridge is {} activeBridge)await activeBridge.CompleteCatalogWritesAsync();
   await runtime.FlushAsync();
   if(settings is {} current)
   {
    var closed=settingsClosures.TryGetValue(current,out var signal)?signal.Task:Task.CompletedTask;
    await current.DestroySettingsWindowAsync();
    await closed; // A second Shutdown call may return before the first close finishes.
   }
   await RetireWhatsNewWindowAsync();
   await DestroyDay();
   // UI windows and their owned external links are already fully retired.
   // An IO/native-runtime reporting failure must not strand a disposed host
   // behind its keepalive window or prevent explicit Exit from completing.
   try {Dispose();}
   catch(Exception error){Log("Exit runtime disposal error "+error);}
   lifetime.Dispose(); // Last XAML window closes ONLY after UI resources are retired.
   Log("Exit completed; WinUI keepalive closed");
   app.Exit();
  }
  catch(Exception error)
  {
   // Keep the lifetime window/UI queue alive on cleanup failure; do not turn an
   // async-void Exit error into an unhandled native callback exception.
   Log("Exit cleanup failed "+error);ReportHost("exit-error",error.ToString());
   exiting=false;UnifiedProgram.ExitRequested=false;uiIdlePolicy.ResumeAfterFailedShutdown();bridge?.ResumeCatalogRequests();
  }
 }
 public void Dispose()
 {
  if(disposed)return;CloseWhatsNewWindow();disposed=true;CancelUiIdle();runtime.SnapshotChanged-=OnSnapshot;
  bridge?.Dispose();settings=null;bridge=null;
  profileFeatureDiagnostics?.Dispose();profileFeatureDiagnostics=null;
  demoShellDiagnostics?.Dispose();demoShellDiagnostics=null;uiDispatcher.Stop();trayMenu.Dispose();memory.Dispose();previewRenderer.Dispose();runtime.Dispose();shellVerificationWindow?.Close();shellVerificationWindow=null;
  try{AppNotificationManager.Default.Unregister();}catch(Exception error){System.Diagnostics.Debug.WriteLine(error);}
 }
}
