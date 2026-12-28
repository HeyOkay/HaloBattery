using System.Text.Json.Nodes;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Diagnostics;
using Xunit;

namespace HaloBattery.Tests;

public sealed class DiagnosticsTests
{
    [Fact]
    public void EmptyFallbackSnapshotRetainsExactSectionsAndTechnicalEnglish()
    {
        // #590 adds the "ring colour:" line to the Icon colour section on purpose; #447 the "tray icons:" line.
        var report = DiagnosticsReport.Generate(new DiagnosticsContext
        {
            Version = "2.0.0",
            Timestamp = "2026-12-02 12:00:00",
            DotNetVersion = "10.0.0",
            DataFolder = "D:/profile",
            Settings = new JsonObject { ["language"] = "fr" }
        });
        var expected = """
Halo Battery v2.0.0  2026-12-02 12:00:00
Runtime: .NET 10 (C#)
.NET 10.0.0  win32
Processes: Single NativeAOT executable; native CPU tray process + on-demand WinUI 3 --settings child
data folder: D:/profile

=== Poll result ===
(nothing)
quiet while gaming: on, full-screen app in front now: False, 0 notification(s) held
status file: off

=== Battery history (time left) ===
(no history yet)

=== Icon colour ===
mode: auto, icons drawn for a dark bar
ring colour: default
tray icons: shared Windows preference (UID 0x4D10)
window events: not used

=== Protocol details ===
PlayStation full mode over Bluetooth: off (listen only)

=== All HID devices ===

=== Recent log entries ===
(log is empty)
""";
        Assert.Equal(expected.Replace("\r\n", "\n"), report);
    }

    [Fact]
    public void NativeContextMapsAndThemeFailureHaveStableOrder()
    {
        var settings = JsonNode.Parse("""{"hidden":{"h":"Hidden"},"names":{"a":"Alias"},"icons":{"a":"mouse"},"lows":{"a":15},"icon_theme":"light","quiet_fullscreen":false,"status_file":true,"playstation_full_mode":true}""")!.AsObject();
        var report = DiagnosticsReport.Generate(new DiagnosticsContext
        {
            Results = [new DeviceStatus("a", "Original", 50)],
            Settings = settings,
            Portable = true,
            StatusPath = "D:/profile/status.json",
            FullScreenAppRunning = true,
            HeldNotifications = 2,
            DisabledProviders = new HashSet<string> { "z", "a" },
            LightTaskbar = true,
            WindowEvents = new(true, 7),
            HistoryLines = ["[a] no estimate yet"],
            ThemeReport = () => throw new IOException("theme failed"),
            NativeRuntime = new(["[Provider: native]", "protocol"], ["Native active calls: 0"]),
            RecentLogLines = []
        });
        Assert.Contains("Original: 50%   [a]\nhidden by the user: Hidden   [h]\nrenamed by the user: Alias   [a]\nicon picked by the user: mouse   [a]\nlow battery alert set by the user: 15%   [a]", report);
        Assert.Contains("device types turned off: a, z", report);
        Assert.Contains("(failed: theme failed)", report);
        Assert.Contains("=== Cached HID inventory ===\nNative active calls: 0", report);
        Assert.DoesNotContain("=== All HID devices ===", report);
        Assert.EndsWith("=== Recent log entries ===", report);
        Assert.Contains("window events: on, 7 received", report);
    }

    [Fact]
    public void FallbackInventorySortsAndSkipsDisabledProviders()
    {
        var report = DiagnosticsReport.Generate(new DiagnosticsContext
        {
            Providers = [new("off", ["excluded"]), new("on", ["included"])],
            DisabledProviders = new HashSet<string> { "off" },
            Bluetooth = new("bluetooth", ["bt"]),
            HidInventory = [new(0x1532, 1, 2), new(0x046d, 0xc539, 0, 1, 2, "Maker", "Product")],
            RecentLogLines = Enumerable.Range(0, 125).Select(i => "line" + i + "\n").ToArray()
        });
        Assert.DoesNotContain("excluded", report);
        Assert.Contains("included\nbt\n\n=== All HID devices ===\nVID=046d PID=c539 if=0 usage=0001:0002 'Maker' 'Product'\nVID=1532", report);
        Assert.Contains("=== Recent log entries ===\nline5\n", report);
        Assert.EndsWith("line124", report);
    }

    [Fact]
    public void BackendAndEnumerationFailuresRemainDistinct()
    {
        Assert.Equal(["hidapi is not installed"], DiagnosticsReport.DumpHid(new DiagnosticsContext { HidAvailable = false }));
        Assert.Equal(["HID support unavailable: unavailable"], DiagnosticsReport.DumpHid(new DiagnosticsContext
        {
            HidAvailable = false,
            HidBackendError = "unavailable"
        }));
        Assert.Equal(["hid.enumerate: gone"], DiagnosticsReport.DumpHid(new DiagnosticsContext { HidEnumerationError = "gone" }));
    }

    // #923 review: the setting is named next to "device types turned off", with the tray's own rule (only a real true).
    [Fact]
    public void HideDisconnectedDevicesIsNamedOnlyWhileItIsOn()
    {
        string Report(JsonObject settings) => DiagnosticsReport.Generate(new DiagnosticsContext
        {
            Settings = settings, DisabledProviders = new HashSet<string> { "a" }, Results = [new("off", "Headset", 45, Online: false)]
        });
        Assert.Contains("device types turned off: a\nhide disconnected devices: on (off, asleep and no-link devices get no tray icon or widget row)\nquiet while gaming:",
            Report(new JsonObject { ["hide_disconnected"] = true }));
        foreach (var settings in new[] { new JsonObject(), new JsonObject { ["hide_disconnected"] = false }, new JsonObject { ["hide_disconnected"] = "yes" }, new JsonObject { ["hide_disconnected"] = null } })
            Assert.DoesNotContain("hide disconnected devices", Report(settings));
    }

    [Fact]
    public void SeparateTrayIconsNameEachDevicesWindowsPreferenceUid()
    {
        string Report(JsonObject settings) => DiagnosticsReport.Generate(new DiagnosticsContext
        {
            Settings = settings,
            Results = [new("demo:mouse", "Demo mouse", 72), new("demo:keyboard", "Demo keyboard", 46)]
        });
        string separate = Report(new JsonObject { ["separate_tray_icons"] = true });
        Assert.Contains("ring colour: default\ntray icons: separate Windows preference per device\n  [demo:mouse] UID 0xBBBA\n  [demo:keyboard] UID 0xBE97\nwindow events:", separate);
        Assert.Contains("tray icons: separate Windows preference per device\n  [demo:mouse] UID 0xBBBA", Report(new JsonObject { ["separate_tray_icons"] = true, ["display_mode"] = "tray" }));
        // Widget mode registers only the application icon: say so, and list no UID that no icon uses.
        string widget = Report(new JsonObject { ["separate_tray_icons"] = true, ["display_mode"] = "widget" });
        Assert.Contains("tray icons: separate Windows preference per device (not used in widget mode)\nwindow events:", widget);
        Assert.DoesNotContain("] UID 0x", widget);
        foreach (var settings in new[] { new JsonObject(), new JsonObject { ["separate_tray_icons"] = false }, new JsonObject { ["separate_tray_icons"] = null } })
        {
            string shared = Report(settings);
            Assert.Contains("tray icons: shared Windows preference (UID 0x4D10)\nwindow events:", shared);
            Assert.DoesNotContain("] UID 0x", shared);
        }
    }

    [Fact]
    public void ExplicitNullSettingsDoNotUseMissingKeyDefaults()
    {
        var report = DiagnosticsReport.Generate(new DiagnosticsContext
        {
            Settings = new JsonObject
            {
                ["quiet_fullscreen"] = null,
                ["bluetooth"] = null
            },
            Bluetooth = new ProviderDiagnostics("bluetooth", ["bluetooth payload"])
        });
        Assert.Contains("quiet while gaming: off", report);
        Assert.DoesNotContain("bluetooth payload", report);
    }
}
