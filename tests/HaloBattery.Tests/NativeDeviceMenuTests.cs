using System.Text.Json.Nodes;
using HaloBattery.Core.Localization;
using HaloBattery.Core.Presentation;
using HaloBattery.Host;

namespace HaloBattery.Tests;

public sealed class NativeDeviceMenuTests
{
    [Theory]
    [InlineData("en")]
    [InlineData("ru")]
    public void AddsLocalizedIconAndResetWithoutReplacingExistingDeviceCallbacks(string language)
    {
        int invoked = 0;
        var original = new TrayMenuEntry("device-settings", "device") { Invoke = () => invoked++ };
        IReadOnlyList<TrayMenuEntry> input = [new("header", "test"), new("this-device", "This device")
        { Children = [new("hide", "hide"), new("low", "low"), original] }];
        string? field = null; JsonNode? saved = null;
        var result = NativeDeviceMenu.Complete(input, new Localizer(), language,
            new() { ["icons"] = new JsonObject { ["test"] = "headset" } }, "test", (f, v) => { field = f; saved = v; });
        Assert.Same(input[0], result[0]);
        var children = result[1].Children;
        Assert.Equal(new[] { "hide", "low", "icon", "reset-name", "device-settings" }, children.Select(c => c.Id));
        Assert.Same(original, children[^1]); children[^1].Invoke!(); Assert.Equal(1, invoked);
        Assert.Equal(SettingsParityCatalog.PictogramIds.Count, children[2].Children.Count);
        Assert.Equal("icon:headset", Assert.Single(children[2].Children, c => c.IsChecked).Id);
        Assert.All(children[2].Children, item => { Assert.True(item.IsRadio); Assert.False(string.IsNullOrEmpty(item.Label)); });
        children[2].Children.First(c => c.Id == "icon:mouse").Invoke!();
        Assert.Equal("pictogram", field); Assert.Equal("mouse", saved!.GetValue<string>());
        children[3].Invoke!(); Assert.Equal("reset_name", field); Assert.Null(saved);
    }
    [Fact]
    public void AMenuWithoutLiveDeviceGainsNoDeviceActions()
    {
        IReadOnlyList<TrayMenuEntry> entries = [new("settings", "Settings")];
        Assert.Same(entries[0], Assert.Single(NativeDeviceMenu.Complete(entries, new(), "en", new(), "", (_, _) => throw new Exception())));
    }
    [Theory]
    [InlineData("en")]
    [InlineData("ru")]
    public void HiddenDevicesCanBeRestoredEvenWithoutLiveDevice(string language)
    {
        string? restored = null;
        IReadOnlyList<TrayMenuEntry> entries = [new("header", "HaloBattery"), new("settings", "Settings"), new("exit", "Exit")];
        var result = NativeDeviceMenu.WithHiddenDevices(entries, new(), language,
            new() { ["hidden"] = new JsonObject { ["hid:missing"] = "Saved headset" } }, value => restored = value);
        Assert.Equal(new[] { "header", "hidden", "settings", "exit" }, result.Select(item => item.Id));
        var show = Assert.Single(result[1].Children);
        Assert.Contains("Saved headset", show.Label); show.Invoke!(); Assert.Equal("hid:missing", restored);
        Assert.Same(entries[1], result[2]);
    }
}
