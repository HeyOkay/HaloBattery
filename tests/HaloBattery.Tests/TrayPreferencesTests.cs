using System.Text.Json.Nodes;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Config;
using HaloBattery.Host.Surfaces;
using HaloBattery.Tray.Shell;

namespace HaloBattery.Tests;

public sealed class TrayPreferencesTests
{
    [Fact]
    public void MalformedLegacyExtensionMapsNeverCrashTheLiveHost()
    {
        var config = JsonNode.Parse("""{"names":{"a":42},"icons":{"a":[]},"lows":{"a":"oops"},"hidden":{"a":false},"disabled_providers":[7,{},"xinput"]}""")!.AsObject();
        var prefs = new TrayPreferences(config); var status = new DeviceStatus("a", "Mouse", Kind: "mouse");
        Assert.Equal("Mouse", prefs.Name(status)); Assert.Equal("mouse", prefs.Kind(status));
        Assert.Equal(20, prefs.Low(status)); Assert.True(prefs.Hidden("a"));
        Assert.False(prefs.Hidden("absent")); // Python uses membership, even for hand-edited false/null values.
        Assert.Equal(new[] { "airpods", "fastpair", "huawei_buds", "xinput" }, prefs.Disabled.Order(StringComparer.Ordinal));   // opt-in types: off (#40, #663)
        config["lows"] = new JsonObject { ["a"] = 101 }; Assert.Equal(20, prefs.Low(status));
        config["lows"] = new JsonObject { ["a"] = 0 }; Assert.Equal(0, prefs.Low(status));
        config["names"] = new JsonObject { ["a"] = "Custom" }; Assert.Equal("Custom", prefs.Name(status));
        config["hidden"] = new JsonObject { ["a"] = true }; Assert.True(prefs.Hidden("a"));
        config["hidden"] = new JsonObject { ["a"] = "Saved device display name" }; Assert.True(prefs.Hidden("a"));
    }
    [Fact]
    public void ExplicitHideWinsOverKeepDisconnected()
    {
        var prefs=new TrayPreferences(new JsonObject { ["keep_disconnected"]=true,["hidden"]=new JsonObject{["a"]="Mouse"} });
        Assert.False(prefs.RetainMissing("a"));Assert.True(prefs.RetainMissing("other"));
    }
    [Fact]
    public void HideDisconnectedDropsUnreachableDevicesOnlyWhenTurnedOn()
    {
        DeviceStatus[] gone =
        [
            new("off", "Headset", 45, Online: false),
            new("asleep", "Keyboard", 95, Online: false, ChargingKnown: false, Asleep: true),
            new("dock", "Headset behind its dock", ChargingKnown: false),
        ];
        DeviceStatus[] here =
        [
            new("empty", "Mouse", 0), new("full", "Mouse", 100, true, Full: true), new("cable", "Mouse", Charging: true),
            new("pad", "Sony DualSense Edge", Approx: "level shown over Bluetooth only while Steam or a game uses it", UiMessage: "state.playstation_basic"),
            new("paused", "Mouse", 50, Online: false, PollingPaused: true), new("stale", "Mouse", PollingStale: true),
            new("phone", "Phone", 80, Online: false, Source: "phone_link", UiMessage: "state.phone_link_last_reported"),
        ];
        DeviceStatus[] all = [.. gone, .. here];
        Assert.Equal(here, new TrayPreferences(new JsonObject { ["hide_disconnected"] = true }).Shown(all));
        Assert.Equal(all, new TrayPreferences(new JsonObject()).Shown(all));
        Assert.Equal(all, new TrayPreferences(new JsonObject { ["hide_disconnected"] = "yes" }).Shown(all));
        // Turned on together, hiding wins: a kept device is a disconnected one.
        Assert.Empty(new TrayPreferences(new JsonObject { ["hide_disconnected"] = true, ["keep_disconnected"] = true }).Shown(gone));
    }
    [Fact]
    public void HideDisconnectedPromotesTheNextWidgetDeviceAndRestoresTheOrder()
    {
        var prefs = new TrayPreferences(new JsonObject { ["hide_disconnected"] = true });
        DeviceStatus low = new("low", "Headset", 15), middle = new("middle", "Mouse", 40), high = new("high", "Keyboard", 90);
        string[] Keys(DeviceStatus first, string[]? saved) =>
            WidgetLayout.Order(prefs.Shown([high, first, middle]), saved).Select(status => status.Key).ToArray();
        DeviceStatus off = low with { Online = false }, silentDock = low with { Level = null };
        // 1 Ring: the lowest charge is first.
        Assert.Equal(["low", "middle", "high"], Keys(low, null));
        Assert.Equal(["middle", "high"], Keys(off, null));
        Assert.Equal(["middle", "high"], Keys(silentDock, null));
        Assert.Equal(["low", "middle", "high"], Keys(low, null));
        // All devices: the saved slots survive, also when the others are dragged meanwhile.
        string[] saved = ["high", "low", "middle"];
        Assert.Equal(saved, Keys(low, saved));
        Assert.Equal(["high", "middle"], Keys(off, saved));
        Assert.Equal(saved, Keys(low, saved));
        string[] dragged = WidgetOrder.Merge(saved, ["middle", "high"]).Select(key => key!.GetValue<string>()).ToArray();
        Assert.Equal(["middle", "low", "high"], Keys(low, dragged));
    }
    // #923 review: Draw's own row choice (TrayApplication.DrawnRows): the tray icons and the widget both drop the
    // disconnected rows, and the tray keeps its placeholder icon when every device is hidden.
    [Fact]
    public void DrawHidesDisconnectedRowsAndKeepsThePlaceholderIconWhenEveryDeviceIsHidden()
    {
        DeviceStatus off = new("off", "Headset", 45, Online: false), dock = new("dock", "Headset behind its dock", ChargingKnown: false),
            mouse = new("mouse", "Mouse", 60), placeholder = new("app", "No devices found", Online: false);
        var hide = new TrayPreferences(new JsonObject { ["hide_disconnected"] = true });
        var show = new TrayPreferences(new JsonObject());
        Assert.Equal([mouse], TrayApplication.DrawnRows(hide, new(), [off, mouse, dock], () => placeholder));
        Assert.Equal([mouse], TrayApplication.DrawnRows(hide, new(), [off, mouse, dock], placeholder: null));
        Assert.Equal([placeholder], TrayApplication.DrawnRows(hide, new(), [off, dock], () => placeholder));
        Assert.Empty(TrayApplication.DrawnRows(hide, new(), [off, dock], placeholder: null));
        Assert.Equal([off, mouse, dock], TrayApplication.DrawnRows(show, new(), [off, mouse, dock], () => placeholder));
        Assert.Equal([placeholder], TrayApplication.DrawnRows(show, new(), [], () => placeholder));
    }
    [Theory]
    [InlineData("--run-for", "0")]
    [InlineData("--run-for", "86401")]
    [InlineData("--run-for", "1.5")]
    [InlineData("--profile-dir", "--demo-tray")]
    [InlineData("--demo-tray", "--demo-tray")]
    public void TrayArgumentsRejectInvalidAndDuplicateValues(string first, string second) =>
        Assert.ThrowsAny<Exception>(() => TrayOptions.Parse([first, second]));
    [Fact]
    public async Task DemoIsSyntheticAndCancellable()
    {
        var provider = new DemoProvider();
        var statuses = await provider.PollAsync();
        Assert.Equal(3, statuses.Count);
        Assert.Contains(statuses, s => s.Level == 8 && !s.Charging);
        Assert.Contains(statuses, s => s.Charging);
        Assert.All(statuses, s => Assert.StartsWith("demo:", s.Key));
        using var cts = new CancellationTokenSource(); cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => provider.PollAsync(cts.Token));
    }
    [Fact]
    public void RenderContractPreservesPercentagePriorityPausedAndControllerBrandRules()
    {
        var config = new JsonObject { ["badges"] = false, ["percent_in_icon"] = true,
            ["controller_brands"] = new JsonObject { ["a"] = "xbox" },
            ["controller_colors"] = new JsonObject { ["a"] = true } };
        var preferences = new TrayPreferences(config);
        var status = new DeviceStatus("a", "Pad", 55, Kind: "gamepad", Approx: "about 55%");
        var options = preferences.RenderOptions(status, 20, true, .5);
        Assert.True(options.Percentage); Assert.False(options.RingOnly);
        Assert.Equal("xbox", options.Brand); Assert.True(options.BrandColor);
        options = preferences.RenderOptions(status with { Approx = "wired (last known)" }, 20, false, 0);
        Assert.False(options.Percentage); Assert.True(options.RingOnly);
        options = preferences.RenderOptions(status with { Level = null, Online = false, PollingPaused = true }, 24, false, 0);
        Assert.True(options.ForceActive); Assert.True(options.Online);
        options = preferences.RenderOptions(status with { Kind = "mouse" }, 16, false, 0);
        Assert.Equal("default", options.Brand); Assert.False(options.BrandColor);
    }
}
