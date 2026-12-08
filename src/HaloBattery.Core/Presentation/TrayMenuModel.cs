using System.Text;
using System.Text.Json.Nodes;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Localization;

namespace HaloBattery.Core.Presentation;

public sealed record TrayMenuEntry(string Id, string Label)
{
    public string Detail { get; init; } = "";
    public IReadOnlyList<TrayMenuEntry> Children { get; init; } = [];
    public bool IsChecked { get; init; }
    public bool IsRadio { get; init; }
    public bool IsHeader { get; init; }
    public bool IsDefault { get; init; }
    public string RenameHint { get; init; } = "";
    public bool DividerAfter { get; init; }
    public Action? Invoke { get; init; }
    public Func<string, bool>? Rename { get; init; }
}

public sealed record TrayMenuActions(
    Action<string?, string> Settings,
    Action Refresh,
    Action Diagnostics,
    Action Exit,
    Action<string, int?> SetLow,
    Action<string> Hide,
    Action<string, string> Rename)
{
    public string? UpdateLabel { get; init; }
    public Action? Update { get; init; }
    public bool SettingsFallback { get; init; }
    public IReadOnlyList<TrayMenuEntry> Preferences { get; init; } = [];
}

/// <summary>Stable Python build_tray_menu parity, independent of any UI framework.</summary>
public static class TrayMenuModel
{
    public static IReadOnlyList<TrayMenuEntry> Build(Localizer localizer, string language,
        JsonObject config, string version, Func<DeviceStatus?> resolveDevice, string detail,
        TrayMenuActions actions)
    {
        string T(string key, string? parameter = null, object? value = null) => CleanLabel(localizer.Translate(
            key, language, parameters: parameter is null ? null : new Dictionary<string, object?> { [parameter] = value }));
        var device = resolveDevice();
        string? savedName = Text((config["names"] as JsonObject)?[device?.Key ?? ""]);
        var entries = new List<TrayMenuEntry>
        {
            new("header", device is null ? T("settings.header_app") : string.IsNullOrEmpty(savedName) ? device.Name : savedName)
            {
                Detail = device is null ? "" : detail, IsHeader = true, DividerAfter = true, RenameHint = T("menu.rename_hint"),
                Rename = device is null ? null : name =>
                {
                    var current = resolveDevice();
                    if (current is null || current.Key != device.Key || !TryNormalizeName(name, out string normalized)) return false;
                    actions.Rename(current.Key, normalized);
                    return true;
                },
            },
        };
        // resolveDevice must return null for a retired/replaced icon. Never act on a captured stale status.
        void WithDevice(Action<DeviceStatus> action) { if (resolveDevice() is { } current) action(current); }
        if (device is not null)
        {
            int globalLow = Integer(config["low"], 20);
            int? selected = (config["lows"] as JsonObject)?[device.Key] is JsonValue low && low.TryGetValue<int>(out int threshold) && threshold is >= 0 and <= 100 ? threshold : null;
            var choices = new List<TrayMenuEntry>();
            void AddLow(int? value, string label) => choices.Add(new("low:" + (value?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "default"), label)
            {
                IsRadio = true, IsChecked = selected == value,
                Invoke = () => WithDevice(current => actions.SetLow(current.Key, value)),
            });
            AddLow(null, globalLow == 0 ? T("menu.default_off") : T("menu.default_low", "level", globalLow));
            AddLow(0, T("choice.off"));
            foreach (int value in new[] { 5, 10, 15, 20, 25, 30 }) AddLow(value, T("state.level", "level", value));
            entries.Add(new("this-device", T("menu.this_device")) { Children = [
                new("hide", T("menu.hide")) { Invoke = () => WithDevice(current => actions.Hide(current.Key)) },
                new("low", T("menu.low_battery")) { Children = choices },
                new("device-settings", T("settings.open_device")) { Invoke = () => WithDevice(current => actions.Settings(current.Key, "devices")) },
            ] });
        }
        entries.Add(new("settings", T("settings.open_app")) { IsDefault = true, Invoke = () => actions.Settings(null, "general") });
        entries.Add(new("refresh", T("menu.refresh")) { Invoke = actions.Refresh });
        if (actions.Update is not null && !string.IsNullOrWhiteSpace(actions.UpdateLabel))
            entries.Add(new("update", CleanLabel(actions.UpdateLabel)) { Invoke = actions.Update });
        if (actions.SettingsFallback && actions.Preferences.Count > 0)
            entries.Add(new("preferences", T("menu.preferences")) { Children = actions.Preferences });
        entries.Add(new("diagnostics", T("menu.diagnostics")) { Invoke = actions.Diagnostics });
        entries.Add(new("exit", T("menu.exit", "version", version)) { Invoke = actions.Exit });
        return entries;
    }

    public static string CleanLabel(string label)
    {
        label = label.Trim();
        while (label.EndsWith('…') || label.EndsWith("...", StringComparison.Ordinal))
            label = label[..^(label.EndsWith('…') ? 1 : 3)].TrimEnd();
        return label;
    }

    public static bool TryNormalizeName(string? name, out string normalized)
    {
        normalized = "";
        if (name is null || name.Any(c => c < 32 || c is >= (char)127 and <= (char)159 || c is '\u2028' or '\u2029')) return false;
        // Python slices Unicode code points, not UTF-16 code units.
        normalized = string.Concat(name.Trim().EnumerateRunes().Take(60).Select(r => r.ToString()));
        return normalized.Length > 0;
    }
    private static string? Text(JsonNode? value) => value is JsonValue text && text.TryGetValue<string>(out string? result) ? result : null;
    private static int Integer(JsonNode? value, int fallback) => value is JsonValue number && number.TryGetValue<int>(out int result) ? result : fallback;
}

