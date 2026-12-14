using System.Text.Json.Nodes;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Config;
using HaloBattery.Core.Rendering;

namespace HaloBattery.Tray.Shell;

public sealed partial class TrayApplication
{
    public bool WidgetEnabled => preferences.Text("display_mode") == "widget";
    public bool ShowAllDevices => preferences.Text("widget_display") == "all";
    public bool WidgetCaption => preferences.Flag("widget_caption");
    public bool WidgetPercentSign => preferences.Flag("widget_percent_sign", true);
    public int WidgetSizeDip => preferences.Text("widget_size") switch
    {
        "standard" => 16, "large" => 24, _ => 20
    };
    public string WidgetAnimation => preferences.Text("widget_animation", "focus");
    public string[] WidgetDeviceOrder => WidgetOrder.Read(config);

    public (IconRenderOptions Options, VerifiedPreviewGlyphData? Custom, bool Animate) WidgetIcon(DeviceStatus device)
    {
        var (icon, asset, animate) = ResolveIcon(device, WidgetSizeDip);
        return (icon, asset is null ? null : selectedIcons.Glyph(asset), animate);
    }

    public void SaveWidgetOrder(string[] visibleKeys)
    {
        if (!WidgetEnabled || !ShowAllDevices) return;
        var next = (JsonObject)config.DeepClone();
        next["widget_order"] = WidgetOrder.Merge(WidgetDeviceOrder, visibleKeys);
        CommitSettings(next);
        SnapshotChanged?.Invoke();
    }

    // Only the explicit synthetic widget can opt into a separate test profile.
    // Never load or update a normal user's config.json from a demo.
    private readonly ConfigStore? demoWidgetStore;
    private static readonly string[] DemoWidgetFields =
        ["widget_display", "widget_size", "widget_animation", "widget_order", "widget_caption", "widget_percent_sign"];

    private bool SaveSettings(JsonObject candidate)
    {
        if (!options.Demo) return configStore.Save(candidate);
        if (demoWidgetStore is null || DemoWidgetFields.All(key => JsonNode.DeepEquals(config[key], candidate[key])))
            return true;
        var data = new JsonObject();
        foreach (string field in DemoWidgetFields) data[field] = candidate[field]?.DeepClone();
        Directory.CreateDirectory(paths.DataDirectory);
        return demoWidgetStore.Save(data);
    }
}
