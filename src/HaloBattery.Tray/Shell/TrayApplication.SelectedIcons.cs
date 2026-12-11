using System.Text.Json.Nodes;
using HaloBattery.Core.Rendering;
using HaloBattery.Core.Updates;

namespace HaloBattery.Tray.Shell;

public sealed partial class TrayApplication
{
    private readonly SelectedIconRuntime selectedIcons;
    private readonly bool profileConfigExisted;
    private readonly Dictionary<string,string> renderedSelections=new(StringComparer.Ordinal);
    public int ActualIconPixels=>pixels;
    private static bool AssetId(string? value)=>value is {Length:64} && value.All(c=>c is >= '0' and <= '9' or >= 'a' and <= 'f');
    public CustomIconSelection? CustomSelection(string key)
    {
        if(config["custom_icons"] is not JsonObject map || map[key] is not JsonValue value || !value.TryGetValue<string>(out string? id) || !AssetId(id))return null;
        return selectedIcons.Selection(id!);
    }
    private string? SelectedAsset(string key,IconRenderOptions options)
    {
        if(!preferences.Flag("badges",true) || options.Percentage && options.Level.HasValue)return null;
        return CustomSelection(key) is {Available:true} selection?selection.AssetId:null;
    }
    public void SetCustomIcon(string key,string? assetId)
    {
        var next=DevicePreferenceEditor.CustomIcon(config,SettingsDevices,key,assetId);
        var map=next["custom_icons"]!.AsObject();
        selectedIcons.Invalidate();
        if(assetId is not null && !selectedIcons.Available(assetId))throw new InvalidDataException("The selected icon could not be verified.");
        if(!options.Demo && !configStore.Save(next))throw new IOException("Config save failed.");
        config["custom_icons"]=map.DeepClone();
        animation.Clear();selectedIcons.Invalidate();rendered.Clear();renderedSelections.Clear();
        Draw(true);SettingsPreviewInvalidated?.Invoke();SnapshotChanged?.Invoke();
    }
    public JsonObject CustomIconDiagnostics(string key)=>new()
    {
        ["ConfiguredAssetId"]=(config["custom_icons"] as JsonObject)?[key]?.DeepClone(),
        ["PublishedAssetId"]=renderedSelections.GetValueOrDefault(key),
        ["Pixels"]=pixels,["RegisteredIcons"]=icons.RegisteredCount,["SuccessfulNativeUpdates"]=icons.SuccessfulUpdates
    };
    public WhatsNewStartupPlan PrepareWhatsNewStartup(string channel=HaloBattery.Core.Metadata.ApplicationVersion.Channel)
    {
        var plan=WhatsNewContent.Plan(profileConfigExisted,config,HaloBattery.Core.Metadata.ApplicationVersion.Current,channel);
        if(plan.ShouldSave && !options.Demo)
        {
            if(!configStore.Save(plan.Settings))throw new IOException("Could not save version state.");
            foreach(var pair in plan.Settings.ToArray())config[pair.Key]=pair.Value?.DeepClone();
            foreach(var key in config.Select(pair=>pair.Key).Where(key=>!plan.Settings.ContainsKey(key)).ToArray())config.Remove(key);
            // #631: the scheduler must see a startup block/clear of "update_auto_failure" at once.
            updateService?.SetAutoFailure(config.ContainsKey(AutoUpdatePolicy.FailureKey),config[AutoUpdatePolicy.FailureKey]);
        }
        return plan;
    }
}
