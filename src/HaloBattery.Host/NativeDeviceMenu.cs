using System.Text.Json.Nodes;
using HaloBattery.Core.Localization;
using HaloBattery.Core.Presentation;

namespace HaloBattery.Host;

/// <summary>Device actions omitted by the historical generic menu model. All
/// writes still use the existing validated authoritative preference editor.</summary>
internal static class NativeDeviceMenu
{
    internal static IReadOnlyList<TrayMenuEntry> WithHiddenDevices(IReadOnlyList<TrayMenuEntry> entries,
        Localizer localizer, string language, JsonObject config, Action<string> show)
    {
        if (config["hidden"] is not JsonObject hidden || hidden.Count == 0) return entries;
        var choices = hidden.Select(pair =>
        {
            string key = pair.Key;
            string name = pair.Value is JsonValue saved && saved.TryGetValue<string>(out string? text) ? text ?? key : key;
            return new TrayMenuEntry("show:" + key, TrayMenuModel.CleanLabel(localizer.Translate("menu.show", language,
                parameters: new Dictionary<string, object?> { ["name"] = name }))) { Invoke = () => show(key) };
        }).ToArray();
        var result = entries.ToList();
        int index = result.FindIndex(item => item.Id == "settings");
        result.Insert(index < 0 ? result.Count : index,
            new("hidden", TrayMenuModel.CleanLabel(localizer.Translate("menu.hidden", language))) { Children = choices });
        return result;
    }
    internal static IReadOnlyList<TrayMenuEntry> Complete(IReadOnlyList<TrayMenuEntry> entries,
        Localizer localizer, string language, JsonObject config, string key, Action<string, JsonNode?> set)
    {
        string T(string id) => TrayMenuModel.CleanLabel(localizer.Translate(id, language));
        string selected = (config["icons"] as JsonObject)?[key] is JsonValue value && value.TryGetValue<string>(out string? icon) ? icon ?? "" : "";
        var icons = SettingsParityCatalog.Pictograms(localizer, language).Select(choice =>
        {
            string id = (string)choice.Value!;
            return new TrayMenuEntry("icon:" + id, choice.Label)
            {
                IsRadio = true, IsChecked = selected == id,
                Invoke = () => set("pictogram", JsonValue.Create(id))
            };
        }).ToArray();
        return entries.Select(entry => entry.Id != "this-device" ? entry : entry with
        {
            Children = entry.Children.SelectMany(child => child.Id == "device-settings" ? new TrayMenuEntry[]
            {
                new("icon", T("menu.icon")) { Children = icons },
                new("reset-name", T("menu.reset_name")) { Invoke = () => set("reset_name", null) },
                child
            } : [child]).ToArray()
        }).ToArray();
    }
}
