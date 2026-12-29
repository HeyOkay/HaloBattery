using System.Globalization;
using System.Text.Json.Nodes;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Localization;

namespace HaloBattery.Core.Diagnostics;

public sealed record ProviderDiagnostics(string Name, IReadOnlyList<string> Lines);
public sealed record NativeDiagnosticsContext(IReadOnlyList<string> ProtocolLines, IReadOnlyList<string> TransportLines);
public sealed record HidInventoryEntry(int VendorId, int ProductId, int InterfaceNumber = 0, int UsagePage = 0, int Usage = 0, string Manufacturer = "", string Product = "");
public sealed record WindowEventsContext(bool Running, int Count);
/// <summary>All volatile/native inputs are supplied by the host. Rendering performs no I/O.</summary>
public sealed class DiagnosticsContext
{
    public string AppTitle { get; init; } = "Halo Battery";
    public string Version { get; init; } = "";
    public string Timestamp { get; init; } = "";
    public string DotNetVersion { get; init; } = Environment.Version.ToString();
    public string Platform { get; init; } = "win32";
    public string DataFolder { get; init; } = "";
    public bool Portable { get; init; }
    public string? HidBackendError { get; init; }
    public IReadOnlyList<DeviceStatus> Results { get; init; } = [];
    public JsonObject Settings { get; init; } = new();
    public IReadOnlySet<string> DisabledProviders { get; init; } = new HashSet<string>();
    public bool FullScreenAppRunning { get; init; }
    public int HeldNotifications { get; init; }
    public string StatusPath { get; init; } = "";
    public IReadOnlyList<string> HistoryLines { get; init; } = ["(no history yet)"];
    public bool LightTaskbar { get; init; }
    /// <summary>The Windows accent colour (0xRRGGBB) the tray uses for "Ring colour", or null when not read.</summary>
    public uint? WindowsAccent { get; init; }
    public WindowEventsContext? WindowEvents { get; init; }
    public Func<IReadOnlyList<string>> ThemeReport { get; init; } = () => [];
    /// <summary>#962: the taskbar widget's own lines, printed only in widget display mode.</summary>
    public IReadOnlyList<string> WidgetLines { get; init; } = [];
    public NativeDiagnosticsContext? NativeRuntime { get; init; }
    public IReadOnlyList<ProviderDiagnostics> Providers { get; init; } = [];
    public ProviderDiagnostics? Bluetooth { get; init; }
    public bool HidAvailable { get; init; } = true;
    public string? HidEnumerationError { get; init; }
    public IReadOnlyList<HidInventoryEntry> HidInventory { get; init; } = [];
    // null means unreadable. An empty readable log contributes zero lines.
    public IReadOnlyList<string>? RecentLogLines { get; init; }
}

public static partial class DiagnosticsReport
{
    // Device keys can also occur in settings, history and recent log lines.
    [System.Text.RegularExpressions.GeneratedRegex(@"huawei:[0-9a-fA-F]{8}([0-9a-fA-F]{2})([0-9a-fA-F]{2})")]
    private static partial System.Text.RegularExpressions.Regex HuaweiKey();

    public static string Generate(DiagnosticsContext c)
    {
        var localizer = new Localizer();
        var lines = new List<string>
        {
            $"{c.AppTitle} v{c.Version}  {c.Timestamp}",
            "Runtime: .NET 10 (C#)",
            $".NET {c.DotNetVersion}  {c.Platform}",
            "Processes: Single NativeAOT executable; native CPU tray process + on-demand WinUI 3 --settings child",
            "data folder: " + c.DataFolder + (c.Portable ? "  (portable)" : ""),
            "",
        };
        if (!string.IsNullOrEmpty(c.HidBackendError))
        {
            lines.Add("HID support unavailable: " + c.HidBackendError);
            lines.Add("");
        }

        lines.Add("=== Poll result ===");
        if (c.Results.Count == 0)
        {
            lines.Add("(nothing)");
        }
        else
        {
            lines.AddRange(c.Results.Select(s => localizer.Describe(s) + $"   [{s.Key}]"));
        }

        foreach (var (key, prefix, suffix) in new[]
        {
            ("hidden", "hidden by the user: ", ""),
            ("low_only", "shown only when battery is low: ", ""),
            ("names", "renamed by the user: ", ""),
            ("icons", "icon picked by the user: ", ""),
            ("lows", "low battery alert set by the user: ", "%"),
        }

        )
        {
            if (c.Settings[key] is JsonObject map)
            {
                foreach (var (deviceKey, value) in map)
                {
                    lines.Add(prefix + PythonValue(value) + suffix + $"   [{deviceKey}]");
                }
            }
        }

        if (c.DisabledProviders.Count > 0)
        {
            lines.Add("device types turned off: " + string.Join(", ", c.DisabledProviders.Order(StringComparer.Ordinal)));
        }
        // #923: a device that vanished from the tray and widget may only be hidden as disconnected. Only a real true turns
        // it on (TrayPreferences.Flag), so the line uses the same rule; the poll result above shows each row's state.
        if (c.Settings["hide_disconnected"] is JsonValue hide && hide.TryGetValue<bool>(out bool hiding) && hiding)
        {
            lines.Add("hide disconnected devices: on (off, asleep and no-link devices get no tray icon or widget row)");
        }

        lines.Add($"quiet while gaming: {(Truthy(c.Settings["quiet_fullscreen"], !c.Settings.ContainsKey("quiet_fullscreen")) ? "on" : "off")}, full-screen app in front now: {c.FullScreenAppRunning}, {c.HeldNotifications} notification(s) held");
        lines.Add("status file: " + (Truthy(c.Settings["status_file"]) ? c.StatusPath : "off"));
        lines.Add("");
        lines.Add("=== Battery history (time left) ===");
        lines.AddRange(c.HistoryLines);
        lines.Add("");
        lines.Add("=== Icon colour ===");
        lines.Add($"mode: {(c.Settings.ContainsKey("icon_theme") ? PythonValue(c.Settings["icon_theme"]) : "auto")}, icons drawn for a {(c.LightTaskbar ? "light" : "dark")} bar");
        lines.Add("ring colour: " + HaloBattery.Core.Rendering.RingColorSettings.Describe(c.Settings, c.WindowsAccent));
        // #447: which Windows tray preference each icon is stored under ("they all went to the hidden
        // area", "they still move together"). The UID is the one in HKCU\Control Panel\NotifyIconSettings.
        bool separateIcons = Truthy(c.Settings["separate_tray_icons"]);
        // Widget mode registers only the application icon, under the shared UID, whatever the setting says.
        bool widgetMode = c.Settings["display_mode"] is JsonValue display && display.TryGetValue<string>(out string? mode) && mode == "widget";
        lines.Add("tray icons: " + (separateIcons ? "separate Windows preference per device" + (widgetMode ? " (not used in widget mode)" : "")
            : $"shared Windows preference (UID 0x{HaloBattery.Core.Presentation.TrayIconIdentity.SharedUid:X4})"));
        if (separateIcons && !widgetMode)
            lines.AddRange(c.Results.Select(s => $"  [{s.Key}] UID 0x{HaloBattery.Core.Presentation.TrayIconIdentity.DeviceUid(s.Key):X4}"));
        lines.Add("window events: " + (c.WindowEvents is null ? "not used" : $"{(c.WindowEvents.Running ? "on" : "unavailable")}, {c.WindowEvents.Count} received"));
        try
        {
            lines.AddRange(c.ThemeReport());
        }
        catch (Exception e)
        {
            lines.Add($"(failed: {e.Message})");
        }

        // #962: why the widget is (not) on the taskbar, as the widget host last saw it.
        if (widgetMode)
        {
            lines.Add("");
            lines.Add("=== Taskbar widget ===");
            lines.AddRange(c.WidgetLines.Count > 0 ? c.WidgetLines : ["(no report from the widget yet)"]);
        }

        lines.Add("");
        lines.Add("=== Protocol details ===");
        lines.Add("PlayStation full mode over Bluetooth: " + (Truthy(c.Settings["playstation_full_mode"]) ? "on (the app switches the controller)" : "off (listen only)"));
        if (c.NativeRuntime is not null)
        {
            lines.AddRange(c.NativeRuntime.ProtocolLines);
            lines.Add("");
            lines.Add("=== Cached HID inventory ===");
            lines.AddRange(c.NativeRuntime.TransportLines);
        }
        else
        {
            foreach (var provider in c.Providers.Concat(Truthy(c.Settings["bluetooth"], !c.Settings.ContainsKey("bluetooth")) && c.Bluetooth is not null ? [c.Bluetooth] : Array.Empty<ProviderDiagnostics>()))
            {
                if (!c.DisabledProviders.Contains(provider.Name))
                {
                    lines.AddRange(provider.Lines);
                }
            }

            lines.Add("");
            lines.Add("=== All HID devices ===");
            lines.AddRange(DumpHid(c));
        }

        lines.Add("");
        lines.Add("=== Recent log entries ===");
        if (c.RecentLogLines is null)
        {
            lines.Add("(log is empty)");
        }
        else
        {
            lines.AddRange(c.RecentLogLines.TakeLast(120).Select(l => l.TrimEnd('\n')));
        }

        return HuaweiKey().Replace(string.Join("\n", lines), "huawei:xx:xx:xx:xx:$1:$2");
    }

    public static IReadOnlyList<string> DumpHid(DiagnosticsContext c)
    {
        if (!c.HidAvailable)
        {
            return[string.IsNullOrEmpty(c.HidBackendError) ? "hidapi is not installed" : "HID support unavailable: " + c.HidBackendError];
        }

        if (c.HidEnumerationError is not null)
        {
            return["hid.enumerate: " + c.HidEnumerationError];
        }

        return c.HidInventory.OrderBy(d => d.VendorId).ThenBy(d => d.ProductId).ThenBy(d => d.InterfaceNumber).Select(d => $"VID={d.VendorId:x4} PID={d.ProductId:x4} if={d.InterfaceNumber} usage={d.UsagePage:x4}:{d.Usage:x4} '{d.Manufacturer}' '{d.Product}'").ToArray();
    }

    private static bool Truthy(JsonNode? n, bool missing = false) => n switch
    {
        null => missing,
        JsonArray a => a.Count > 0,
        JsonObject o => o.Count > 0,
        JsonValue v when v.TryGetValue<bool>(out var b) => b,
        JsonValue v when v.TryGetValue<string>(out var s) => s.Length > 0,
        JsonValue v when v.TryGetValue<double>(out var d) => d != 0,
        _ => true,
    };
    private static string PythonValue(JsonNode? value, bool nested = false)
    {
        if (value is null)
        {
            return "None";
        }

        if (value is JsonArray a)
        {
            return "[" + string.Join(", ", a.Select(v => PythonValue(v, true))) + "]";
        }

        if (value is JsonObject o)
        {
            return "{" + string.Join(", ", o.Select(p => Quote(p.Key) + ": " + PythonValue(p.Value, true))) + "}";
        }

        var v = value.AsValue();
        if (v.TryGetValue<string>(out var s))
        {
            return nested ? Quote(s) : s;
        }

        if (v.TryGetValue<bool>(out var b))
        {
            return b ? "True" : "False";
        }

        return value.ToJsonString();
    }

    private static string Quote(string s)
    {
        var quote = s.Contains('\'') && !s.Contains('"') ? '"' : '\'';
        var result = new System.Text.StringBuilder().Append(quote);
        foreach (var ch in s)
        {
            if (ch == quote || ch == '\\')
            {
                result.Append('\\').Append(ch);
            }
            else if (ch == '\n')
            {
                result.Append("\\n");
            }
            else if (ch == '\r')
            {
                result.Append("\\r");
            }
            else if (ch == '\t')
            {
                result.Append("\\t");
            }
            else if (char.IsControl(ch))
            {
                result.Append(ch <= 255 ? "\\x" + ((int)ch).ToString("x2") : "\\u" + ((int)ch).ToString("x4"));
            }
            else
            {
                result.Append(ch);
            }
        }

        return result.Append(quote).ToString();
    }
}
