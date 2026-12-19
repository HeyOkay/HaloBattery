using System.Text.Json.Nodes;
using HaloBattery.Core.Iconify;
using HaloBattery.Core.Updates;
using HaloBattery.Tray.Shell;

namespace HaloBattery.Settings;

internal sealed partial class UnifiedTrayHost
{
    private SettingsPreviewSession? previewSession;
    private WhatsNewWindow? whatsNewWindow;
    private string? whatsNewFromVersion;
    private readonly SettingsSelectionRevisions iconSelectionRevisions=new();
    private async Task<JsonObject> RequestCatalogAsync(IconifyCatalogService service,CatalogRequest request,CancellationToken cancel)
    {
        using var durable=request.Action is "apply" or "restore" ? BeginDurableUiWork() : null;
        // These values belong to the UI/runtime writer. Capture before the worker awaits.
        long revision=0;
        long serverRevision=0;
        if(request.Action is "apply" or "restore" && request.DeviceKey is { } selectionKey)
        {
            revision=iconSelectionRevisions.Advance(selectionKey);
            serverRevision=await runtime.BeginCustomIconSelectionAsync(selectionKey);
        }
        var preview=runtime.SettingsPreviewOptions(request.DeviceKey,out _);
        int actualPixels=runtime.ActualIconPixels;
        var cfg=runtime.Config;
        service.SetSelectedAssets((cfg["custom_icons"] as JsonObject)?.Select(pair=>pair.Value is JsonValue value && value.TryGetValue<string>(out string? text)?text:null).Where(value=>value is not null).Select(value=>value!) ?? []);
        var ownerBridge = bridge;
        Action<JsonObject>? progress = request.Action == "search" && ownerBridge is not null
            ? ownerBridge.ReportCatalogProgress : null;
        var result=await service.RequestAsync(request,preview,actualPixels,cancel,progress).ConfigureAwait(false);
        if(request.Action is "apply" or "restore" && result["applied"] is JsonValue applied && applied.TryGetValue<bool>(out bool ok) && ok)
        {
            try
            {
                cancel.ThrowIfCancellationRequested();
                string? asset=result["assetId"]?.GetValue<string>();
                bool committed=await uiDispatcher.InvokeAsync(async ()=>
                {
                    cancel.ThrowIfCancellationRequested();
                    // Exit drains already accepted Apply/Restore before disposing runtime.
                    // New catalogue requests are frozen by the bridge during shutdown.
                    if(disposed)throw new OperationCanceledException(cancel);
                    if(string.IsNullOrEmpty(request.DeviceKey))throw new InvalidDataException("A device is required.");
                    if(!iconSelectionRevisions.IsCurrent(request.DeviceKey,revision))return false;
                    return await runtime.SetCustomIconAsync(request.DeviceKey,asset,serverRevision);
                },cancel).ConfigureAwait(false);
                result["applied"]=committed;
            }
            catch(OperationCanceledException) {throw;}
            catch(Exception error)
            {
                Log("Iconify config apply failed "+error);
                result["applied"]=false;result["errorCode"]="save_error";
            }
        }
        return result;
    }
    private Task OnFeatureUiAsync(Action operation,CancellationToken cancel)=>uiDispatcher.InvokeAsync(operation,cancel);
    private bool widgetOfferShown;
    private bool WidgetMode => runtime.Config["display_mode"]?.GetValue<string>() == "widget";
    private bool WidgetAll => runtime.Config["widget_display"]?.GetValue<string>() == "all";
    private async Task SetWhatsNewWidgetAsync(string key, string value)
    {
        if (disposed || exiting) throw new InvalidOperationException("Settings are closing.");
        using var durable = BeginDurableUiWork();
        await runtime.SetSettingAsync(key, value);
    }

    private void ShowWhatsNew(string? fromVersion=null, bool? offerWidget=null)
    {
        if(disposed||exiting)return;
        CancelUiIdle();
        // Python show_whats_new consumes the cached notes before display. Preview
        // builds then use bundled release notes, after startup classified target.
        runtime.ConsumeCachedWhatsNewNotes();
        string language=runtime.Config["language"]?.GetValue<string>()??"en";
        bool enabled = WidgetMode;
        bool offer = offerWidget ?? (widgetOfferShown || !enabled);
        widgetOfferShown |= offer;
        if(whatsNewWindow is {IsClosed:false} existing && existing.Payload.Language==language && existing.HasWidgetOffer==offer)
        {existing.Present();return;}
        CloseWhatsNewWindow();
        var payload=WhatsNewContent.Build(HaloBattery.Core.Metadata.ApplicationVersion.Current,language,fromVersion??whatsNewFromVersion??"");
        string surfaceId="whatsnew-"+Guid.NewGuid().ToString("N");
        memory.SurfaceOpened(surfaceId);
        WhatsNewWindow.WidgetOffer? widget = offer ? new(T("whatsnew.widget_title"), T("whatsnew.widget_hint"),
            T("whatsnew.widget_error"), T("settings.widget_one_ring"), T("settings.widget_all"),
            T("settings.widget_one_ring_hint"), T("settings.widget_all_hint"),
            enabled, WidgetAll, WidgetPreviewStyle.FromConfig(runtime.Config), SetWhatsNewWidgetAsync) : null;
        WhatsNewWindow? created=null;
        created=new(payload,()=>
        {
            if(ReferenceEquals(whatsNewWindow,created))whatsNewWindow=null;
            if(!disposed)memory.SurfaceClosed(surfaceId);
            Log("What's New closed");
            ReconsiderUiIdle();
        },widget);
        whatsNewWindow=created;created.Present();Log("What's New shown "+payload.Version+" "+payload.Language);
    }
    private void CloseWhatsNewWindow() {var current=whatsNewWindow;whatsNewWindow=null;current?.CloseWindow();}
    private async Task RetireWhatsNewWindowAsync()
    {var current=whatsNewWindow;whatsNewWindow=null;if(current is null)return;current.CloseWindow();await current.Retirement;}
}
