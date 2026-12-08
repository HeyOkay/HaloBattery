using System.Runtime.CompilerServices;
using System.Text.Json.Nodes;
using HaloBattery.Tray.Shell;

namespace HaloBattery.Tray.Interprocess;

/// <summary>Called on the native state owner, never directly from a pipe reader.</summary>
public static class RuntimeCommandRouter
{
    private sealed class SelectionRevisions
    {
        private readonly Dictionary<string,long> values=new(StringComparer.Ordinal);
        public long Advance(string key) {long value=values.GetValueOrDefault(key)+1;values[key]=value;return value;}
        public bool IsCurrent(string key,long revision)=>values.GetValueOrDefault(key)==revision;
    }
    private static readonly ConditionalWeakTable<TrayApplication,SelectionRevisions> selections=new();
    public static async Task<JsonObject?> ExecuteAsync(TrayApplication runtime,string name,JsonObject args,CancellationToken cancel=default)
    {
        cancel.ThrowIfCancellationRequested();
        string Text(string key)=>args[key]?.GetValue<string>()??"";
        bool Boolean(string key)=>args[key]?.GetValue<bool>()??throw new ArgumentException("Boolean required: "+key);
        var revisions=selections.GetValue(runtime,static _=>new SelectionRevisions());
        JsonObject extra=new();
        switch(name)
        {
            case "SetSetting":runtime.SetSetting(Text("key"),args["value"]?.DeepClone());break;
            case "SetDevicePreference":
                if(Text("field")=="pictogram")revisions.Advance(Text("key"));
                runtime.SetDevicePreference(Text("key"),Text("field"),args["value"]?.DeepClone());break;
            case "SetDeviceSetting":
                if(Text("map")=="icons")revisions.Advance(Text("key"));
                runtime.SetDeviceSetting(Text("map"),Text("key"),args["value"]?.DeepClone());break;
            case "SetProviderEnabled":runtime.SetProviderEnabled(Text("name"),Boolean("enabled"));break;
            case "SetIconContent":runtime.SetIconContent(Text("mode"));break;
            case "SetAutostart":runtime.SetAutostart(Boolean("enabled"));break;
            case "BeginCustomIconSelection":extra["revision"]=revisions.Advance(Text("key"));break;
            case "SetCustomIcon":
                string key=Text("key");
                if(args["revision"] is not JsonValue v || !v.TryGetValue<long>(out var revision) || revision<=0)
                    throw new ArgumentException("A positive icon selection revision is required.");
                if(!revisions.IsCurrent(key,revision)) {extra["applied"]=false;break;}
                runtime.SetCustomIcon(key,args["assetId"]?.GetValue<string>());extra["applied"]=true;break;
            case "RenameDevice":runtime.RenameDevice(Text("key"),Text("name"));break;
            case "RequestRefresh":runtime.RequestRefresh();break;
            case "WriteDiagnostics":extra["text"]=await runtime.GenerateDiagnosticsAsync(args["open"]?.GetValue<bool>()==true,cancel);break;
            case "CheckUpdateAsync":await runtime.CheckUpdateAsync().WaitAsync(cancel);break;
            case "StartUpdateAsync":extra["started"]=await runtime.StartUpdateAsync().WaitAsync(cancel);break;
            case "ConsumeCachedWhatsNewNotes":runtime.ConsumeCachedWhatsNewNotes();break;
            case "ReportUpdateNotCompleted":runtime.ReportUpdateNotCompleted(Text("target"));break;
            case "PrepareWhatsNewStartup":throw new InvalidOperationException("Startup version state is owned by the native host.");
            case "ReplayCallbackForSmoke":
                if(!runtime.Demo)throw new InvalidOperationException("Synthetic callbacks require demo mode.");
                runtime.ReplayCallbackForSmoke(Text("key"),args["action"]!.GetValue<uint>());break;
            default:throw new ArgumentException("Unknown runtime command: "+name);
        }
        cancel.ThrowIfCancellationRequested();
        extra["snapshot"]=RuntimeSnapshotBuilder.CaptureJson(runtime);
        return extra;
    }
}
