using System.Collections.Concurrent;
using System.Globalization;
using System.Runtime.InteropServices;
using HaloBattery.Core.Localization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace HaloBattery.Core.Config;

/// <summary>
/// Python-compatible settings. The unified application service is the sole writer.
/// Supply a live ownership check for ALL mutations,
/// including recovery/language initialization. Read-only clients use () => false.
/// </summary>
public sealed partial class ConfigStore
{
    public const int DefaultPollIntervalSeconds = 15;
    public const string DefaultWidgetAnimation = "trace";
    private const string LegacyAutoUpdateKey = "auto_install_updates";
    private static readonly ConcurrentDictionary<string, object> Gates = new(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
    private readonly object gate;
    private readonly Func<bool> canWrite;
    private static readonly UTF8Encoding Utf8 = new(false, true);
    private static readonly HashSet<string> BooleanSettings = [
        "full_alert",
        "low_sound",
        "notify",
        "notify_connected",
        "notify_charging",
        "notify_critical",
        "notification_game_solid",
        "notification_focus_assist",
        "notification_history",
        "bluetooth",
        "badges",
        "animation",
        "update_check",
        "update_auto",
        "fluent_menu",
        "playstation_full_mode",
        "time_left",
        "percent_in_icon",
        "widget_caption",
        "filled_icons",
        "quiet_fullscreen",
        "keep_disconnected",
        "separate_tray_icons",
        "hide_disconnected",
        "status_file"
    ];
    private static readonly HashSet<string> Languages = [
        "en",
        "fr",
        "de",
        "es",
        "pt",
        "pl",
        "zh-TW",
        "zh-CN",
        "ja",
        "kk",
        "uk",
        "ru"
    ];
    public string Path { get; }

    public ConfigStore(string path, Func<bool>? canWrite = null)
    {
        Path = System.IO.Path.GetFullPath(path);
        gate = Gates.GetOrAdd(Path, _ => new object());
        this.canWrite = canWrite ?? (() => true); // Standalone owner; host supplies Tray policy.
    }

    public static JsonObject CreateDefaults() => new()
    {
        ["language"] = "en",
        ["interval"] = DefaultPollIntervalSeconds,
        ["low"] = 20,
        ["full_alert"] = true,
        ["low_sound"] = false,
        ["notify"] = true,
        ["notify_connected"] = false,
        ["notify_charging"] = true,
        ["notify_critical"] = true,
        ["critical_alert_at"] = 5,
        ["notification_style"] = "capsule",
        ["notification_fullscreen"] = "overlay",
        ["notification_game_solid"] = false,
        ["notification_corner"] = "top_right",
        ["notification_monitor"] = "primary",
        ["notification_focus_assist"] = true,
        ["notification_history"] = true,
        ["bluetooth"] = true,
        ["badges"] = true,
        ["animation"] = true,
        ["icon_theme"] = "auto",
        ["update_check"] = true,
        ["update_auto"] = false,
        ["fluent_menu"] = true,
        ["playstation_full_mode"] = false,
        ["disabled_providers"] = new JsonArray(),
        // device types that stay off until turned on (ProviderPolicy.OptIn, #40)
        ["enabled_providers"] = new JsonArray(),
        ["time_left"] = true,
        ["percent_in_icon"] = false,
        ["custom_icons"] = new JsonObject(),
        ["ring_style"] = "thin",
        ["display_mode"] = "widget",
        ["widget_display"] = "one_ring",
        ["widget_size"] = "medium",
        ["widget_caption"] = false,
        ["widget_animation"] = DefaultWidgetAnimation,
        ["widget_order"] = new JsonArray(),
        ["filled_icons"] = false,
        ["quiet_fullscreen"] = true,
        ["keep_disconnected"] = false,
        // #447: one Windows tray preference per device instead of one for the application.
        ["separate_tray_icons"] = false,
        ["hide_disconnected"] = false,
        ["status_file"] = false
    };
    public JsonObject Load(bool initializeLanguage = false, Func<string>? detectLanguage = null)
    {
        lock (gate)
        {
            var config = CreateDefaults();
            JsonNode? data;
            try
            {
                data = TolerantJson.Parse(Utf8.GetString(File.ReadAllBytes(Path)));
                // A valid older profile without a saved choice keeps the tray.
                // New or recovered profiles use the current defaults.
                if (data is JsonObject) config["display_mode"] = "tray";
            }
            catch (Exception error) when (error is FileNotFoundException or DirectoryNotFoundException)
            {
                data = new JsonObject();
            }
            catch (Exception error) when (error is JsonException or DecoderFallbackException)
            {
                data = null;
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                return config;
            }

            if (data is not JsonObject saved)
            {
                if (!canWrite())
                {
                    return config;
                }

                try
                {
                    File.Move(Path, Path + ".bad", overwrite: true);
                }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException)
                {
                    return config;
                }

                saved = new JsonObject();
            }

            foreach (var (key, value) in saved)
            {
                if (key == "widget_percent_sign") continue; // Retired test-build option.
                if (!config.ContainsKey(key))
                {
                    config[key] = value?.DeepClone();
                }
                else if (TryNormalizeSetting(key, value, out var normalized))
                {
                    config[key] = normalized;
                }
            }

            // Unreleased C# builds stored the opt-in as "auto_install_updates"; Python #631 (and
            // every Python profile) names it "update_auto". Adopt a typed legacy value once.
            if (config.TryGetPropertyValue(LegacyAutoUpdateKey, out var legacy) && config.Remove(LegacyAutoUpdateKey)
                && !saved.ContainsKey("update_auto")
                && legacy is JsonValue flag && flag.GetValueKind() is JsonValueKind.True or JsonValueKind.False)
            {
                config["update_auto"] = flag.GetValueKind() == JsonValueKind.True;
            }

            if (initializeLanguage && !saved.ContainsKey("language"))
            {
                var detected = detectLanguage?.Invoke() ?? DetectSystemLanguage();
                config["language"] = Languages.Contains(detected) ? detected : "en";
                Save(config);
            }

            return config;
        }
    }

    public bool Save(JsonObject config)
    {
        ArgumentNullException.ThrowIfNull(config);
        lock (gate)
        {
            if (!canWrite())
            {
                return false;
            }

            var temporary = Path + ".tmp";
            try
            {
                var bytes = Utf8.GetBytes(TolerantJson.Serialize(config));
                using (var stream = new FileStream(temporary, FileMode.Create, FileAccess.Write, FileShare.None))
                {
                    stream.Write(bytes);
                    stream.Flush(flushToDisk: true);
                }

                File.Move(temporary, Path, overwrite: true);
                return true;
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException or ArgumentException or InvalidOperationException or NotSupportedException)
            {
                try
                {
                    File.Delete(temporary);
                }
                catch (Exception cleanup) when (cleanup is IOException or UnauthorizedAccessException)
                {
                }

                return false;
            }
        }
    }

    /// <summary>Copy BatteryTray once, byte-for-byte, never overwriting a raced target.</summary>
    public bool MigrateLegacyConfig(string appDataDirectory)
    {
        lock (gate)
        {
            if (!canWrite() || File.Exists(Path) || Directory.Exists(Path))
            {
                return false;
            }

            var source = System.IO.Path.Combine(appDataDirectory, "BatteryTray", "config.json");
            var temporary = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(Path)!, $".config-migration-{Guid.NewGuid():N}.tmp");
            try
            {
                using (var input = File.OpenRead(source))
                using (var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    input.CopyTo(output);
                    output.Flush(flushToDisk: true);
                }

                File.Move(temporary, Path, overwrite: false);
                return true;
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                return false;
            }
            finally
            {
                try
                {
                    File.Delete(temporary);
                }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException)
                {
                }
            }
        }
    }

    /// <summary>Windows UI language, not keyboard/regional format; injectable LANGID for offline tests.</summary>
    public static string DetectSystemLanguage(Func<int?>? readLanguageId = null)
    {
        try
        {
            var id = readLanguageId is not null ? readLanguageId() : OperatingSystem.IsWindows() ? (int? )GetUserDefaultUILanguage() : null;
            return new Localizer().DetectLanguage(id);
        }
        catch (Exception error) when (error is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
        {
            return "en";
        }
    }

    [LibraryImport("kernel32.dll")]
    private static partial ushort GetUserDefaultUILanguage();
    public static bool IsValidSetting(string key, JsonNode? value) => TryNormalizeSetting(key, value, out _);
    private static bool TryNormalizeSetting(string key, JsonNode? value, out JsonNode? normalized)
    {
        normalized = null;
        if (key == "custom_icons")
        {
            if (value is not JsonObject map || map.Count > 1024 || map.Any(item => item.Key.EnumerateRunes().Count() is < 1 or > 512 || !TryString(item.Value, out var id) || id.Length != 64 || id.Any(c => c is not (>= '0' and <= '9') and not (>= 'a' and <= 'f'))))
            {
                return false;
            }
        }
        else if (key == "critical_alert_at")
        {
            if (value is not JsonValue threshold || !threshold.TryGetValue<int>(out int level) || level is < 1 or > 100)
                return false;
        }
        else if (key is "interval" or "low")
        {
            if (value is not JsonValue number)
            {
                return false;
            }

            // Approved string-number ingestion; decimal/exponent tokens remain non-integers.
            var valid = number.TryGetValue<int>(out var integer) || (TryString(value, out var text) && int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out integer));
            if (!valid || integer < (key == "interval" ? 5 : 0) || integer > (key == "interval" ? 3600 : 100))
            {
                return false;
            }

            normalized = JsonValue.Create(integer);
            return true;
        }
        else if (key == "language")
        {
            if (!TryString(value, out var language) || !Languages.Contains(language))
            {
                return false;
            }
        }
        else if (key == "widget_order")
        {
            if (!WidgetOrder.Valid(value)) return false;
        }
        else if (key is "display_mode" or "widget_display" or "widget_size" or "widget_animation"
                 or "notification_style" or "notification_fullscreen" or "notification_corner" or "notification_monitor")
        {
            if (!TryString(value, out var choice)) return false;
            bool valid = key switch
            {
                "display_mode" => choice is "tray" or "widget",
                "widget_display" => choice is "one_ring" or "all",
                "widget_size" => choice is "standard" or "medium" or "large",
                "widget_animation" => choice is "trace" or "rise" or "slide" or "focus",
                "notification_style" => choice is "capsule" or "windows",
                "notification_fullscreen" => choice is "overlay" or "windows" or "defer",
                "notification_corner" => choice is "top_left" or "top_center" or "top_right"
                    or "bottom_left" or "bottom_center" or "bottom_right",
                "notification_monitor" => choice is "primary" or "active",
                _ => false
            };
            if (!valid) return false;
        }
        else if (key == "ring_style")
        {
            if (!TryString(value, out var style) || style is not ("thin" or "classic"))
            {
                return false;
            }
        }
        else if (key == HaloBattery.Core.Rendering.RingColorSettings.ModeKey)
        {
            // Unknown names are tolerated like icon_theme and render with the default rule (#590).
            if (!TryString(value, out _))
            {
                return false;
            }
        }
        else if (key == HaloBattery.Core.Rendering.RingColorSettings.CustomKey)
        {
            if (!TryString(value, out var hex) || !HaloBattery.Core.Rendering.RingColorSettings.TryParseHex(hex, out _))
            {
                return false;
            }
        }
        else if (key == "icon_theme")
        {
            if (!TryString(value, out _))
            {
                return false;
            }
        }
        else if (key is "disabled_providers" or "enabled_providers")
        {
            if (value is not JsonArray)
            {
                return false;
            }
        }
        else
        {
            if (!BooleanSettings.Contains(key) || value is not JsonValue boolean || !boolean.TryGetValue<bool>(out _))
            {
                return false;
            }
        }

        normalized = value?.DeepClone();
        return true;
    }

    private static bool TryString(JsonNode? node, out string value)
    {
        value = "";
        return node is JsonValue json && json.TryGetValue(out value!) && value is not null;
    }
}

