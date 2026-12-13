using System.Text.Json.Nodes;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Config;
using HaloBattery.Core.Diagnostics;
using HaloBattery.Core.History;
using HaloBattery.Core.Interprocess;
using HaloBattery.Core.Rendering;
using HaloBattery.Core.Updates;
using HaloBattery.Tray.Interprocess;
using HaloBattery.Tray.Shell;

namespace HaloBattery.Settings;

// Every synchronous member reads the last immutable wire snapshot. No pipe wait
// is permitted on the XAML dispatcher. Commands are serialized until saved/acked.
internal sealed partial class RemoteTrayRuntime : IDisposable
{
    private readonly SplitPipePeer peer;
    private readonly OwnerAffinityDispatcher dispatcher;
    private readonly SemaphoreSlim commands = new(1, 1);
    private readonly HashSet<Task> pending = [];
    private readonly object pendingGate=new();
    private TrayRuntimeSnapshot snapshot;
    private long snapshotTimestamp=System.Diagnostics.Stopwatch.GetTimestamp();
    private volatile bool disposed;
    private volatile bool parentDisconnected;
    internal RemoteTrayRuntime(SplitPipePeer peer, TrayRuntimeSnapshot initial, OwnerAffinityDispatcher dispatcher)
    { this.peer=peer; snapshot=initial; this.dispatcher=dispatcher; }
    public event Action? SnapshotChanged;
    public event Action? SettingsPreviewInvalidated;
    public event Action<Exception>? CommandFailed;
    public event Action? ActivityChanged;
    public bool WorkPending {get {lock(pendingGate)return pending.Count!=0;}}
    public AppPaths Paths => snapshot.Paths;
    public JsonObject Config => (JsonObject)snapshot.Config.DeepClone();
    public IReadOnlyList<DeviceStatus> Devices => snapshot.Devices;
    public IReadOnlyList<DeviceStatus> SettingsDevices => snapshot.SettingsDevices;
    public bool LightTaskbar => snapshot.LightTaskbar;
    public bool Demo => snapshot.Demo;
    public bool AutostartEnabled => snapshot.AutostartEnabled;
    public int ActualIconPixels => snapshot.ActualIconPixels;
    public ApplicationUpdateSnapshot UpdateSnapshot => snapshot.UpdateSnapshot;
    public int RetainedTrayHIcons => snapshot.RetainedTrayHIcons;
    public QaTimingSnapshot[] ProviderPollHeadTimings => snapshot.ProviderPollHeadTimings;
    public long FullscreenQueryCount => snapshot.FullscreenQueryCount;
    public uint FullscreenQueryThreadId => snapshot.FullscreenQueryThreadId;
    public long UiEnqueueOwnerCount => snapshot.UiEnqueueOwnerCount;
    public uint UiEnqueueOwnerThreadId => snapshot.UiEnqueueOwnerThreadId;
    public DeviceStatus? FindTrayDevice(string key) => snapshot.TrayDevices.FirstOrDefault(value=>value.Key==key);
    public string DeviceName(DeviceStatus device) => Detail(device.Key)?.Name ?? device.Name;
    public string EstimatedTime(DeviceStatus device) => Detail(device.Key)?.EstimatedTime ?? "";
    public string SettingsDescription(DeviceStatus device) => Detail(device.Key)?.SettingsDescription ?? "";
    public CustomIconSelection? CustomSelection(string key) => Detail(key)?.CustomSelection;
    public JsonObject CustomIconDiagnostics(string key) => (JsonObject)(Detail(key)?.CustomDiagnostics.DeepClone() ?? new JsonObject());
    public TrayAnchor? AnchorFor(string key) => Detail(key)?.Anchor;
    public BatteryDayData? DayCard(string key, bool light) => Detail(key)?.Day is {} day ? day with {Light=light} : null;
    private RuntimeDeviceSnapshot? Detail(string? key) => key is not null ? snapshot.DeviceDetails.GetValueOrDefault(key) : null;
    public IconRenderOptions SettingsPreviewOptions(string? key, out string? asset)
    {
        var detail=Detail(key ?? snapshot.SettingsDevices.FirstOrDefault()?.Key);
        asset=detail?.PreviewAssetId;
        var options=detail?.Preview ?? new(null,Online:false,Size:80,Kind:"",LightTaskbar:LightTaskbar,RingOnly:true);
        if(options.FullyCharged)return options; // a steady ring: no breathing phase (#569)
        double elapsed=System.Diagnostics.Stopwatch.GetElapsedTime(snapshotTimestamp).TotalSeconds;
        double phase=(options.AnimationPhase+elapsed/IconRenderer.ChargingPeriodSeconds)%1;
        phase=Math.Floor(phase*IconRenderer.ChargingFrames)/IconRenderer.ChargingFrames;
        return options with {AnimationPhase=phase};
    }
    internal void ApplySnapshot(TrayRuntimeSnapshot next)
    {
        if(disposed || next.Revision < snapshot.Revision)return;
        snapshot=next;
        snapshotTimestamp=System.Diagnostics.Stopwatch.GetTimestamp();
        SettingsPreviewInvalidated?.Invoke();
        SnapshotChanged?.Invoke();
    }
    private void Queue(string name, JsonObject args)
    {
        if(disposed||parentDisconnected)return;
        var task=RunCommandAsync(name,args);
        Track(task);
        _=ObserveAsync(task);
    }
    private async Task ObserveAsync(Task task)
    {
        try {await task;}
        catch(Exception error){if(!disposed&&!parentDisconnected)dispatcher.TryEnqueue(()=>CommandFailed?.Invoke(error));}
        finally {Untrack(task);}
    }
    private async Task<JsonObject?> RunCommandAsync(string name, JsonObject args)
    {
        await commands.WaitAsync().ConfigureAwait(false);
        try
        {
            if(parentDisconnected)throw new EndOfStreamException("The tray parent disconnected.");
            var response=await peer.CallAsync("runtime-command",new(){["name"]=name,["args"]=args}).ConfigureAwait(false);
            if(response?["snapshot"] is {} value)
            {
                var next=RuntimeWire.ReadSnapshot(value);
                await dispatcher.InvokeAsync(()=>ApplySnapshot(next)).ConfigureAwait(false);
            }
            return response;
        }
        finally {commands.Release();}
    }
    public async Task FlushAsync()
    {
        // A command acknowledgement includes the saved config and fresh state.
        while(true)
        {
            Task[] accepted;lock(pendingGate)accepted=pending.ToArray();
            if(accepted.Length==0)return;
            try {await Task.WhenAll(accepted);}
            catch(Exception)when(parentDisconnected){ }
            finally {lock(pendingGate)foreach(var completed in accepted)if(completed.IsCompleted)pending.Remove(completed);}
        }
    }
    internal void MarkParentDisconnected()=>parentDisconnected=true;
    private void Track(Task task)
    {
        lock(pendingGate)pending.Add(task);
        dispatcher.TryEnqueue(()=>ActivityChanged?.Invoke());
    }
    private void Untrack(Task task)
    {
        lock(pendingGate)pending.Remove(task);
        dispatcher.TryEnqueue(()=>ActivityChanged?.Invoke());
    }
    private static JsonObject SettingArgs(string key,JsonNode? value)=>new(){["key"]=key,["value"]=value?.DeepClone()};
    public void SetSetting(string key,JsonNode? value)=>Queue("SetSetting",SettingArgs(key,value));
    public Task SetSettingAsync(string key,JsonNode? value)=>RunTrackedCommandAsync("SetSetting",SettingArgs(key,value));
    public void SetDeviceSetting(string map,string key,JsonNode? value)=>Queue("SetDeviceSetting",new(){["map"]=map,["key"]=key,["value"]=value?.DeepClone()});
    public void SetDevicePreference(string key,string field,JsonNode? value)=>Queue("SetDevicePreference",new(){["key"]=key,["field"]=field,["value"]=value?.DeepClone()});
    public void SetProviderEnabled(string name,bool enabled)=>Queue("SetProviderEnabled",new(){["name"]=name,["enabled"]=enabled});
    public void SetIconContent(string mode)=>Queue("SetIconContent",new(){["mode"]=mode});
    public void SetAutostart(bool enabled)=>Queue("SetAutostart",new(){["enabled"]=enabled});
    public void RenameDevice(string key,string name)=>Queue("RenameDevice",new(){["key"]=key,["name"]=name});
    public void RequestRefresh()=>Queue("RequestRefresh",new());
    public void WriteDiagnostics()=>Queue("WriteDiagnostics",new(){["open"]=!FeatureVerificationGuard.Allowed});
    public void ReplayCallbackForSmoke(string key,uint message)=>Queue("ReplayCallbackForSmoke",new(){["key"]=key,["action"]=message});
    public void ConsumeCachedWhatsNewNotes()=>Queue("ConsumeCachedWhatsNewNotes",new());
    public void ReportUpdateNotCompleted(string target)=>Queue("ReportUpdateNotCompleted",new(){["target"]=target});
    public Task CheckUpdateAsync()=>RunTrackedCommandAsync("CheckUpdateAsync",new());
    public Task StartUpdateAsync()=>RunTrackedCommandAsync("StartUpdateAsync",new());
    public async Task<long> BeginCustomIconSelectionAsync(string key)
    {
        var result=await RunTrackedCommandAsync("BeginCustomIconSelection",new(){["key"]=key});
        return result?["revision"]?.GetValue<long>() ?? throw new InvalidDataException("Missing icon selection revision.");
    }
    public async Task<bool> SetCustomIconAsync(string key,string? assetId,long revision)
    {
        var result=await RunTrackedCommandAsync("SetCustomIcon",new(){["key"]=key,["assetId"]=assetId,["revision"]=revision});
        return result?["applied"]?.GetValue<bool>()==true;
    }
    private async Task<JsonObject?> RunTrackedCommandAsync(string name,JsonObject args)
    {
        var task=RunCommandAsync(name,args);Track(task);
        try {return await task;}
        finally {Untrack(task);}
    }
    public void Dispose(){disposed=true;SnapshotChanged=null;SettingsPreviewInvalidated=null;CommandFailed=null;ActivityChanged=null;}
}
