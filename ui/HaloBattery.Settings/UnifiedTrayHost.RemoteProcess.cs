using System.Text.Json.Nodes;
using HaloBattery.Core.Interprocess;
using HaloBattery.Tray.Interprocess;
using HaloBattery.Tray.Notifications;
using HaloBattery.Tray.Shell;

namespace HaloBattery.Settings;

internal sealed partial class UnifiedTrayHost
{
    private CancellationTokenSource? uiIdle;
    private readonly UiIdleLifetime uiIdlePolicy=new();
    private bool preparingUiIdle;
    private readonly UiIdleRetryGate uiIdleRetry=new();
    private int durableUiWork;
    private long lastRemoteOpen;
    private bool shutdownAcknowledgementPending;
    private void OnRemoteCommandFailed(Exception error)
    {
        Log("Remote runtime command failed "+error);
        if(!disposed&&!exiting)settings?.ShowError(error.Message);
    }
    internal Task<JsonObject?> HandleRemoteRequestAsync(string operation,JsonObject? payload,CancellationToken cancel) =>
        uiDispatcher.InvokeAsync(()=>HandleRemoteOnUiAsync(operation,payload??new(),cancel),cancel);
    private async Task<JsonObject?> HandleRemoteOnUiAsync(string operation,JsonObject payload,CancellationToken cancel)
    {
        if(disposed||exiting||shutdownAcknowledgementPending)throw new IOException("UI process is retiring.");
        if(payload["snapshot"] is {} snapshot)runtime.ApplySnapshot(RuntimeWire.ReadSnapshot(snapshot));
        switch(operation)
        {
            case "snapshot":return new(){["accepted"]=true};
            case "open":
                long generation=payload["requestGeneration"]?.GetValue<long>()??0;
                if(generation>0&&generation<lastRemoteOpen)return new(){["accepted"]=false,["superseded"]=true};
                if(generation>0)lastRemoteOpen=generation;
                string kind=payload["kind"]?.GetValue<string>()??"none";
                string key=payload["key"]?.GetValue<string>()??runtime.Devices.FirstOrDefault()?.Key??"halobattery:idle";
                if(kind!="none")CancelUiIdle();
                switch(kind)
                {
                    case "none":break;
                    case "flyout":
                        ShowFlyout(RemoteDevice(key),RemoteAnchor(payload,key));
                        if(showingDay is {} day)await day;
                        break;
                    case "menu":
                        ShowContextMenu(RemoteDevice(key),RemoteAnchor(payload,key));
                        if(showingMenu is {} menu)await menu;
                        break;
                    case "settings":
                        if(payload["page"] is JsonValue page)await ShowSettings(key,page.GetValue<string>());
                        else {ShowSettings(RemoteDevice(key));if(showingSettings is {} opening)await opening;}
                        break;
                    case "whatsnew":
                        whatsNewFromVersion=payload["fromVersion"]?.GetValue<string>();
                        ShowWhatsNew(whatsNewFromVersion,payload["offerWidget"]?.GetValue<bool>()==true);break;
                    case "notification":
                        var notification=payload["notification"]?.AsObject()??throw new InvalidDataException("Notification required.");
                        Notify(new BatteryNotification(notification["deviceKey"]?.GetValue<string>()??"",notification["kind"]?.GetValue<string>()??"",
                            notification["title"]?.GetValue<string>()??"",notification["text"]?.GetValue<string>()??"",
                            BatteryToastEvent.FromJson(notification),notification["suppressPopup"]?.GetValue<bool>()??false));
                        break;
                    case "open-release":await LaunchSettingsUriAsync("startUpdate",new Uri(payload["uri"]!.GetValue<string>()));break;
                    case "ui-smoke":StartShellVerificationWindow();break;
                    default:throw new InvalidDataException("Unknown UI open operation.");
                }
                ReconsiderUiIdle();
                return new(){["accepted"]=true,["uiPid"]=Environment.ProcessId};
            case "qa":
                if(!FeatureVerificationGuard.Allowed)throw new UnauthorizedAccessException("UI QA requires an isolated, authenticated parent.");
                JsonNode? result;
                if (runtime.Demo && payload["command"]?.GetValue<string>() == "toast-history")
                {
                    using var lease = BeginDurableUiWork();
                    var id = BatteryWarningId.ForDevice("toast-qa:" + Guid.Parse(payload["sample"]!.GetValue<string>()).ToString("N"));
                    var entries = await Microsoft.Windows.AppNotifications.AppNotificationManager.Default.GetAllAsync();
                    var matches = entries.Where(n => n.Tag == id.Tag && n.Group == id.Group).ToArray();
                    result = new JsonObject { ["Count"] = matches.Length,
                        ["Critical"] = matches.Any(n => n.Payload.Contains(">critical<", StringComparison.Ordinal)) };
                }
                else if(FeatureVerificationGuard.ProfileEnabled&&!runtime.Demo)result=await HandleProfileFeatureCheck(payload);
                else result=await HandleDemoShellRequest(payload);
                await runtime.FlushAsync();
                ReconsiderUiIdle();
                return result?.AsObject()??new JsonObject();
            case "shutdown":
                CancelUiIdle();quitRequested=true;
                // Parent keeps the duplex channel alive while these accepted
                // writes receive their durable runtime acknowledgements.
                if(bridge is {} closingBridge)await closingBridge.CompleteCatalogWritesAsync();
                await runtime.FlushAsync();
                shutdownAcknowledgementPending=true;
                return new(){["accepted"]=true};
            default:throw new InvalidDataException("Unknown UI IPC operation.");
        }
    }
    internal void ParentResponseWritten(string operation)
    {
        // The exact successful protocol flush is the barrier, not elapsed time.
        if(operation=="shutdown")TryEnqueueUi(()=>
        {
            if(shutdownAcknowledgementPending)_=ShutdownUiAsync();
        });
    }
    private TrayDeviceView RemoteDevice(string key)
    {
        var device=runtime.FindTrayDevice(key);
        return device is null?new(key,"","",null,false,false,""):
            new(key,runtime.DeviceName(device),runtime.SettingsDescription(device),device.Level,device.Charging,device.Online,device.Kind);
    }
    private TrayAnchor RemoteAnchor(JsonObject payload,string key)
    {
        if(payload["anchor"] is JsonObject a)return new(a["left"]!.GetValue<int>(),a["top"]!.GetValue<int>(),a["right"]!.GetValue<int>(),a["bottom"]!.GetValue<int>());
        return runtime.AnchorFor(key)??throw new InvalidDataException("Tray anchor required.");
    }
    internal void ParentDisconnected()=>TryEnqueueUi(()=>
    {
        runtime.MarkParentDisconnected();CancelUiIdle();_=ShutdownUiAsync();
    });
    private void CancelUiIdle()
    {
        uiIdlePolicy.CancelDeadline();
        var previous=uiIdle;uiIdle=null;
        if(previous is null)return;
        previous.Cancel();previous.Dispose();
    }
    private bool HasVisibleUi => trayMenu.IsOpen || ownedDays.Count!=0 ||
        showingDay is {IsCompleted:false} || showingMenu is {IsCompleted:false} ||
        showingSettings is {IsCompleted:false} || openingSettings is {IsCompleted:false} ||
        settings is {IsSettingsWindowHidden:false,IsClosingSettings:false} ||
        whatsNewWindow is {IsClosed:false} || shellVerificationWindow is not null;
    private void ReconsiderUiIdle()
    {
        uiIdlePolicy.SetVisibleSurfaces(HasVisibleUi?1:0);
        // A retry queued after a failure can find the UI reopened and never run its pass. The user
        // opening something starts a new episode; this cannot spin, since it needs that action.
        if(HasVisibleUi)uiIdleRetry.Reset();
        if(disposed||exiting||quitRequested||HasVisibleUi||durableUiWork!=0||runtime.WorkPending)
        {CancelUiIdle();return;}
        if(uiIdle is not null||preparingUiIdle)return;
        preparingUiIdle=true;_=PrepareUiIdleAsync();
    }
    private async Task PrepareUiIdleAsync()
    {
        try
        {
            // A hide callback runs before its asynchronous save task is assigned.
            await Task.Yield();
            Func<Task<bool>>? windowWrites=settings is {IsSettingsWindowHidden:true} hidden?hidden.DrainRemoteWindowWritesAsync:null;
            if(!await UiIdlePreparation.DrainAsync(windowWrites,trayMenu.DrainRemoteRetirementsAsync,
                ()=>!(disposed||exiting||quitRequested||HasVisibleUi||durableUiWork!=0||runtime.WorkPending||settings is {RemoteWorkPending:true}),
                message=>{Log(message);ReportHost("ui-idle-window-state-unsaved");}))return;
            uiIdleRetry.Reset();
            if(uiIdlePolicy.Refresh() is not {} ticket)return;
            var deadline=new CancellationTokenSource();uiIdle=deadline;
            _=WaitForUiIdleAsync(deadline,ticket);
        }
        catch(Exception error)
        {
            Log("UI idle preparation failed "+error);ReportHost("ui-idle-save-error",error.ToString());
            // The failed command was already reported to the user and has left the pending set, so
            // staying resident recovers nothing. Ask once more after this pass has unwound.
            if(uiIdleRetry.TryTake())TryEnqueueUi(()=>{if(!disposed&&!exiting)ReconsiderUiIdle();});
        }
        finally {preparingUiIdle=false;}
    }
    private async Task WaitForUiIdleAsync(CancellationTokenSource deadline,UiIdleTicket ticket)
    {
        try
        {
            Log("UI idle deadline armed seconds=45");
            if(!await uiIdlePolicy.WaitForDeadlineAsync(ticket,deadline.Token))return;
            if(!ReferenceEquals(uiIdle,deadline)||disposed||exiting||HasVisibleUi||durableUiWork!=0||runtime.WorkPending||settings is {RemoteWorkPending:true})return;
            if(!uiIdlePolicy.TryBeginShutdown(ticket))return;
            Log("UI idle deadline elapsed; retiring WinUI process without quitting tray");
            await ShutdownUiAsync();
        }
        catch(OperationCanceledException){ }
        finally
        {
            if(ReferenceEquals(uiIdle,deadline))
            {
                uiIdle=null;deadline.Dispose();
                if(!disposed&&!exiting)ReconsiderUiIdle();
            }
        }
    }
    private IDisposable BeginDurableUiWork()
    {
        ++durableUiWork;CancelUiIdle();return new DurableUiLease(this,uiIdlePolicy.BeginDurableWork());
    }
    private sealed partial class DurableUiLease(UnifiedTrayHost owner,IDisposable lease):IDisposable
    {
        private int released;
        public void Dispose()
        {
            if(Interlocked.Exchange(ref released,1)!=0)return;
            owner.TryEnqueueUi(()=>{lease.Dispose();--owner.durableUiWork;owner.ReconsiderUiIdle();});
        }
    }
}
