using System.Text.Json.Nodes;
using HaloBattery.Core.Localization;

namespace HaloBattery.Core.Presentation;

public sealed record TrayPreferencesFallbackActions(Action<string, JsonNode?> SetGlobal,
    Action<string, bool> SetProvider, Action<bool> SetAutostart, Action CheckUpdates);

/// <summary>Source: halo_battery.pyw1939-2154, preferences_only=True. The host enables this only after Settings fails.</summary>
public static class TrayPreferencesFallback
{
    public static IReadOnlyList<TrayMenuEntry> Build(Localizer loc, string language, JsonObject config,
        IReadOnlyList<SettingsCatalogChoice> languages, IReadOnlyList<SettingsCatalogFamily> families,
        bool autostart, TrayPreferencesFallbackActions actions)
    {
        ArgumentNullException.ThrowIfNull(loc); ArgumentNullException.ThrowIfNull(config); ArgumentNullException.ThrowIfNull(actions);
        string T(string key) => TrayMenuModel.CleanLabel(loc.Translate(key, language));
        bool Flag(string key, bool fallback) => config[key] is JsonValue value && value.TryGetValue<bool>(out bool enabled) ? enabled : fallback;
        string Text(string key, string fallback) => config[key] is JsonValue value && value.TryGetValue<string>(out string? text) && text is not null ? text : fallback;
        int Number(string key, int fallback) => config[key] is JsonValue value && value.TryGetValue<int>(out int number) ? number : fallback;
        bool ProviderEnabled(string name) => HaloBattery.Core.Config.ProviderPolicy.Enabled(config, name);
        TrayMenuEntry Toggle(string key, string label, bool fallback) => new("fallback:" + key, T(label))
        {
            IsChecked = Flag(key, fallback),
            Invoke = () => actions.SetGlobal(key, JsonValue.Create(!Flag(key, fallback)))
        };
        TrayMenuEntry Choices(string key, string label, IEnumerable<SettingsCatalogChoice> choices, object current)
        {
            var children = choices.Select(choice =>
            {
                object? value = choice.Value;
                return new TrayMenuEntry("fallback:" + key + ":" + value, choice.Label)
                {
                    IsRadio = true, IsChecked = Equals(current, value),
                    Invoke = () => actions.SetGlobal(key, ChoiceValue(value))
                };
            }).ToArray();
            return new("fallback:" + key, T(label)) { Children = children };
        }
        int interval = Number("interval", HaloBattery.Core.Config.ConfigStore.DefaultPollIntervalSeconds), low = Number("low", 20);
        var result = new List<TrayMenuEntry>
        {
            Choices("language", "preferences.language", languages, Text("language", language)),
            Choices("interval", "preferences.interval", SettingsParityCatalog.Intervals(loc, language, interval).Take(5), interval),
            Choices("low", "preferences.low", SettingsParityCatalog.Thresholds(loc, language, low).Take(7), low),
            Toggle("full_alert", "preferences.full", true),
            Toggle("time_left", "preferences.time_left", true),
            Toggle("quiet_fullscreen", "preferences.quiet", true),
            Toggle("low_sound", "preferences.low_sound", false),
            Toggle("hide_disconnected", "preferences.hide_disconnected", false),
            Toggle("keep_disconnected", "preferences.keep_disconnected", false) with { DividerAfter = true },
            Toggle("bluetooth", "preferences.bluetooth", true),
            Toggle("playstation_full_mode", "preferences.playstation", false),
            new("fallback:providers", T("preferences.providers"))
            {
                Children = families.OrderBy(family => family.Label, StringComparer.OrdinalIgnoreCase).Select(family => new TrayMenuEntry("fallback:provider:" + family.Name, family.Label)
                {
                    IsChecked = family.Enabled, Invoke = () => actions.SetProvider(family.Name, !ProviderEnabled(family.Name))
                }).ToArray()
            },
            Toggle("badges", "preferences.badges", true),
            Toggle("percent_in_icon", "preferences.percent", false),
            Choices("filled_icons", "preferences.icon_style", [new(false, T("icon_style.outline")), new(true, T("icon_style.filled"))], Flag("filled_icons", false)),
            Toggle("animation", "preferences.animation", true),
            Toggle("separate_tray_icons", "preferences.separate_tray_icons", false),
            Choices("icon_theme", "preferences.theme", SettingsParityCatalog.IconThemes(loc, language, Text("icon_theme", "auto")).Take(3), Text("icon_theme", "auto")),
            // No colour picker in the native menu: "Custom" uses the saved colour (or the starting colour).
            Choices(Rendering.RingColorSettings.ModeKey, "preferences.ring_color", SettingsParityCatalog.RingColors(loc, language), Rendering.RingColorSettings.Mode(config)) with { DividerAfter = true },
            Toggle("status_file", "preferences.status_file", false),
            new("fallback:autostart", T("preferences.autostart")) { IsChecked = autostart, Invoke = () => actions.SetAutostart(!autostart) },
            Toggle("update_check", "preferences.updates", true),
            // Python App.build_menu (#631): the opt-in sits between update checks and "Check now".
            Toggle(HaloBattery.Core.Updates.AutoUpdatePolicy.AutoKey, "preferences.auto_updates", false),
            new("fallback:checkUpdate", T("preferences.check_now")) { Invoke = actions.CheckUpdates }
        };
        return result;
    }
    private static JsonNode? ChoiceValue(object? value) => value switch
    {
        string text => JsonValue.Create(text), int number => JsonValue.Create(number),
        bool flag => JsonValue.Create(flag), null => null,
        _ => throw new ArgumentException("Unsupported preference choice.", nameof(value))
    };
}
