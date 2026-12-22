using System.Diagnostics;
using System.Text;
using System.Text.Json.Nodes;
using HaloBattery.Tray.Diagnostics;
using HaloBattery.Tray.Notifications;

namespace HaloBattery.Host;

internal sealed partial class NativeApplication
{
    private ToastChannel? capsules;
    private Task systemNotifications = Task.CompletedTask;

    // Keep an update and a following removal in order, even during cold UI startup.
    private async Task DeliverSystemNotificationAsync(Task previous, JsonObject payload)
    {
        await previous;
        await DeliverOpenAsync(payload, 0, null, false, false);
    }

    public void ClearBatteryWarning(string deviceKey)
    {
        if (disposed || exiting) return;
        capsules?.CancelWarning(deviceKey);
        systemNotifications = RemoveWarningAfterAsync(systemNotifications, deviceKey, NativeNotificationState.RemoveWarning);
    }

    // Stay on the same ordered chain as history writes and shutdown. Shell calls
    // run off the dispatcher, even when the previous operation already completed.
    internal static Task RemoveWarningAfterAsync(Task previous, string key, Action<BatteryWarningId> remove) =>
        Task.Run(async () =>
        {
            await previous.ConfigureAwait(false);
            try { remove(BatteryWarningId.ForDevice(key)); }
            catch (Exception error)
            {
                // A failed cleanup must not prevent later deliveries or start WinUI.
                TrayTrace.Log($"Toast history removal failed: 0x{error.HResult:X8}");
            }
        });

    public void PreviewCapsule(string label)
    {
        if (disposed || exiting) return;
        capsules ??= new(this);
        capsules.Preview(label);
    }

    public void Notify(BatteryNotification notification)
    {
        if(disposed||exiting)return;
        var fullscreen=runtime.ToastSetting("notification_fullscreen","overlay");
        if(notification.Toast is null || notification.SuppressPopup ||
            runtime.ToastSetting("notification_style","capsule")=="windows" ||
            (fullscreen=="windows" && NativeNotificationState.QueryGame()))
        {
            SystemNotification(notification);
            return;
        }
        bool history=notification.IsWarning && runtime.ToastFlag("notification_history",true);
        if(runtime.ToastFlag("notification_focus_assist",true)&&NativeNotificationState.DoNotDisturb(fullscreen=="overlay"))
        {
            if(history)SystemNotification(notification with {SuppressPopup=true});
            return;
        }
        capsules??=new(this);
        capsules.Send(notification,"show",history);
    }

    private void SystemNotification(BatteryNotification n) => Show("notification", extra:new()
    {
        ["notification"]=new JsonObject {["deviceKey"]=n.DeviceKey,["kind"]=n.Kind,["title"]=n.Title,
            ["text"]=n.Text,["toast"]=n.Toast?.ToJson(),["suppressPopup"]=n.SuppressPopup}
    });

    // Only the owner thread mutates visible or selects a delivery channel. The inherited
    // stdio handles avoid a named listener and keep device data off the command line.
    private sealed class ToastChannel(NativeApplication owner) : IDisposable
    {
        private record Active(long Id,BatteryNotification Notification,bool History,bool Acknowledged);
        private readonly Dictionary<string,Active> visible=new(StringComparer.Ordinal);
        private Process? process;
        internal int? RendererPid=>process?.Id;
        private long sequence;
        private Task writes=Task.CompletedTask;
        private bool disposed;

        internal void CancelWarning(string key)
        {
            // A late "shown" or a renderer disconnect must not recreate a cleared warning.
            // Keep the visible capsule available for the live charging transition.
            if (visible.TryGetValue(key, out var active) && active.Notification.IsWarning)
                visible[key] = active with { History = false, Acknowledged = true };
        }

        internal void Refresh()
        {
            if(visible.Count==0||owner.options.Demo)return;
            foreach(var (key,active) in visible.ToArray())
            {
                var old=active.Notification.Toast!;
                var item=owner.runtime.ToastFor(key);
                if(item==null || owner.runtime.ToastSetting("notification_style","capsule")!="capsule")
                {
                    visible.Remove(key);
                    Send(active.Notification,"close",false);
                }
                else if(item with {Timestamp=old.Timestamp}!=old)
                    Send(active.Notification with {Toast=item},"update",false);
            }
        }

        internal void Send(BatteryNotification n,string action,bool history)
        {
            if(disposed)return;
            var id=++sequence;
            if(action!="close")
            {
                visible.TryGetValue(n.DeviceKey,out var last);

                visible[n.DeviceKey]=new(id,n,history || (action=="update"&&last?.History==true),
                    action=="update"&&last?.Acknowledged==true);
            }
            Write(id, n.Toast!, action);
        }

        internal void Preview(string label)
        {
            if (disposed) return;
            // Deliberately omit the sample from visible. It has no device state,
            // history entry or Windows notification fallback if the renderer fails.
            var sample = new BatteryToastEvent("halobattery:position-preview", "Preview", "HaloBattery",
                "mouse", 76, true, false, false, null, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), label);
            Write(++sequence, sample, "preview");
        }

        private void Write(long id, BatteryToastEvent item, string action)
        {
            var msg=new JsonObject{
                ["id"]=id,["action"]=action,["toast"]=item.ToJson(),
                ["corner"]=owner.runtime.ToastSetting("notification_corner","top_right"),
                ["active"]=owner.runtime.ToastSetting("notification_monitor","primary")=="active",
                ["solid"]=owner.runtime.ToastFlag("notification_game_solid")
            };
            try
            {
                if(process==null)
                {
                    var p=Process.Start(new ProcessStartInfo(Environment.ProcessPath!,"--toast-overlay")
                    {
                        UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true,
                        RedirectStandardOutput=true,StandardInputEncoding=new UTF8Encoding(false),
                        StandardOutputEncoding=Encoding.UTF8,WorkingDirectory=AppContext.BaseDirectory
                    })??throw new InvalidOperationException("Overlay did not start");
                    process=p;
                    owner.memory.SurfaceOpened("capsule");
                    _=Task.Run(()=>ReadReplies(p));
                }
                var target=process;
                var previous=writes;
                string line=msg.ToJsonString();
                writes=Task.Run(async ()=>{
                    await previous.ConfigureAwait(false);
                    try{await target.StandardInput.WriteLineAsync(line).ConfigureAwait(false);}
                    catch(Exception ex){owner.Dispatch(()=>Disconnected(target,ex.Message));}
                });
            }
            catch(Exception ex){Disconnected(process,ex.Message);}
        }

        private async Task ReadReplies(Process target)
        {
            string? error=null;
            try
            {
                while(await target.StandardOutput.ReadLineAsync().ConfigureAwait(false) is {} line)
                {
                    var response=JsonNode.Parse(line)!.AsObject();
                    owner.Dispatch(()=>{if(target==process)Reply(response);});
                }
            }
            catch(Exception ex){error=ex.Message;}
            finally{owner.Dispatch(()=>Disconnected(target,error));}
        }
        private void Reply(JsonObject msg)
        {
            var key=msg["key"]!.GetValue<string>();
            if(!visible.TryGetValue(key,out var active)||active.Id!=msg["id"]!.GetValue<long>())return;
            if(msg["action"]!.GetValue<string>()=="shown")
            {
                visible[key]=active with {Acknowledged=true,History=false};
                if(active.History)owner.SystemNotification(active.Notification with {SuppressPopup=true});
                return;
            }
            visible.Remove(key);
            if(msg["error"]!=null){
                TrayTrace.Log("Capsule: "+msg["error"]);
                if(!active.Acknowledged)owner.SystemNotification(active.Notification);
            }
        }
        private void Disconnected(Process? target,string? reason)
        {
            if(disposed||process!=target)return;
            if(reason!=null)TrayTrace.Log("Capsule pipe: "+reason);
            process=null;
            target?.Dispose();
            owner.memory.SurfaceClosed("capsule");
            foreach(var current in visible.Values)
                if(!current.Acknowledged)owner.SystemNotification(current.Notification);
            visible.Clear();
        }
        public void Dispose()
        {
            disposed=true;
            visible.Clear();
            try{process?.StandardInput.Close();}catch(IOException){}
            process?.Dispose();process=null;
        }
    }
}
