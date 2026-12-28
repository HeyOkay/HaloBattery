using System.Text.Json.Nodes;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Config;
using HaloBattery.Core.Presentation;
using HaloBattery.Core.Rendering;

namespace HaloBattery.Tray.Shell;

/// <summary>Legacy extension maps are untyped JSON; never trust a persisted per-device value.</summary>
internal sealed class TrayPreferences(JsonObject config)
{
    public bool Flag(string key, bool fallback = false) => Boolean(config[key], fallback);
    public int Integer(string key, int fallback) => config[key] is JsonValue value && value.TryGetValue<int>(out int integer) ? integer : fallback;
    public string Text(string key, string fallback = "") => String(config[key], fallback);
    public string Name(DeviceStatus status) => String(Map("names", status.Key), status.Name);
    public string Kind(DeviceStatus status)
    {
        string choice = String(Map("icons", status.Key), "");
        return choice.Length > 0 && DevicePreferenceEditor.IsPictogram(choice) ? choice : DevicePresentationKind.Automatic(status);
    }
    public int Low(DeviceStatus status)
    {
        int fallback = Math.Clamp(Integer("low", 20), 0, 100);
        return Map("lows", status.Key) is JsonValue value && value.TryGetValue<int>(out int low) && low is >= 0 and <= 100 ? low : fallback;
    }
    // Python stores the display name as the map value; admission is by key membership, not truthiness.
    public bool RetainMissing(string key) => !Hidden(key) && Flag("keep_disconnected");
    /// <summary>Devices that get a tray icon or a widget row. "Hide disconnected devices" drops the unreachable ones; Settings still lists them.</summary>
    public DeviceStatus[] Shown(IEnumerable<DeviceStatus> statuses) =>
        Flag("hide_disconnected") ? statuses.Where(status => !Disconnected(status)).ToArray() : statuses.ToArray();
    /// <summary>
    /// Reported as off, asleep or out of range. A receiver or dock that stays plugged in reports an online device without a level: the
    /// "no link" state of Localizer.DeviceState. That state can also be an ambiguous answer from a connected device, which
    /// is then hidden too; a wrong state needs a fix in its provider, not here. A provider that explains a missing level in Approx (a PlayStation pad in
    /// basic Bluetooth mode, a pending first reading) means a connected device.
    /// </summary>
    public static bool Disconnected(DeviceStatus status) =>
        !status.PollingPaused && !status.PollingStale && !RetainedPhone(status) &&
        (!status.Online || status.Level is null && !status.Charging && !status.Full && status.Approx.Length == 0);
    private static bool RetainedPhone(DeviceStatus status) =>
        status.Source == "phone_link" && status.UiMessage == "state.phone_link_last_reported" && status.Level is >= 0 and <= 100;
    public bool Hidden(string key) => (config["hidden"] as JsonObject)?.ContainsKey(key) == true;
    /// <summary>"Show only when battery is low" (#898): the device stays monitored and has an icon only while low.</summary>
    public bool IconShown(DeviceStatus status) => LowBatteryVisibility.Shown(config, status, Low(status));
    /// <summary>The same rule with the hysteresis (#903 review): an icon already shown stays until the level is above low + 5.</summary>
    public bool IconShown(DeviceStatus status, LowBatteryIcons showing) => showing.Shown(config, status, Low(status));
    public void RetainLowIcons(LowBatteryIcons showing, IEnumerable<string> keys) => showing.Retain(config, keys);
    /// <summary>Windows accent colour (0xRRGGBB); the tray reads it only while "Ring colour" is the accent (#590).</summary>
    public uint? WindowsAccent { get; set; }
    public RingColor Ring => RingColorSettings.Resolve(config, WindowsAccent);
    public IconRenderOptions RenderOptions(DeviceStatus status, int pixels, bool light, double phase)
    {
        bool percentage = Flag("percent_in_icon") && status.Level.HasValue && (status.Approx.Length == 0 || status.IsCoarseReading);
        string kind = Kind(status);
        string brand = kind is "gamepad" or "xbox" or "dualshock" or "dualsense" or "ps4" or "ps5" or "G"
            ? String(Map("controller_brands", status.Key), "default") : "default";
        if (brand is not ("xbox" or "playstation" or "nintendo")) brand = "default";
        return new(status.Level, status.Charging, status.Online || status.PollingPaused || RetainedPhone(status), pixels, kind, light,
            Low(status), Flag("filled_icons"), percentage, !percentage && (!Flag("badges", true) || kind == "none"),
            Text("ring_style") == "classic", ForceActive: status.PollingPaused,
            // A fully charged device keeps its green ring but stops breathing (#569).
            AnimationPhase: Flag("animation", true) && status.Charging && status.Online && !status.Full ? phase : 0,
            Brand: brand, BrandColor: brand != "default" && Boolean(Map("controller_colors", status.Key)),
            FullyCharged: status.Full, Ring: Ring);
    }
    /// <summary>Device types turned off, including opt-in types not turned on (ProviderPolicy).</summary>
    public IReadOnlySet<string> Disabled => ProviderPolicy.Disabled(config);
    private JsonNode? Map(string name, string key) => (config[name] as JsonObject)?[key];
    private static string String(JsonNode? node, string fallback) => node is JsonValue value && value.TryGetValue<string>(out string? text) && !string.IsNullOrWhiteSpace(text) ? text : fallback;
    private static bool Boolean(JsonNode? node, bool fallback = false) => node is JsonValue value && value.TryGetValue<bool>(out bool flag) ? flag : fallback;
}
