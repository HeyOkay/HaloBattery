using System.Text.Json.Nodes;
using HaloBattery.Core.Config;
using HaloBattery.Core.Updates;
using HaloBattery.Tray.Shell;

namespace HaloBattery.Tests;

public sealed class WidgetSettingsTests
{
    [Theory]
    [InlineData("display_mode", "widget", "tray")]
    [InlineData("widget_size", "medium", "large")]
    [InlineData("widget_display", "one_ring", "all")]
    [InlineData("widget_animation", "trace", "focus")]
    public void AppearanceSettingsHaveTypedDefaults(string key, string expected, string choice)
    {
        Assert.Equal(expected, ConfigStore.CreateDefaults()[key]!.GetValue<string>());
        Assert.True(ConfigStore.IsValidSetting(key, JsonValue.Create(choice)));
        Assert.False(ConfigStore.IsValidSetting(key, JsonValue.Create("unsupported")));
        Assert.False(ConfigStore.IsValidSetting(key, JsonValue.Create(true)));
        Assert.False(ConfigStore.IsValidSetting(key, JsonValue.Create(20)));
        Assert.False(ConfigStore.IsValidSetting(key, new JsonArray()));
        Assert.False(ConfigStore.IsValidSetting(key, null));
    }

    [Theory]
    [InlineData("{}", "trace")]
    [InlineData("{\"widget_animation\":false}", "trace")]
    [InlineData("{\"widget_animation\":\"focus\"}", "focus")]
    [InlineData("{\"widget_animation\":\"slide\"}", "slide")]
    [InlineData("{\"widget_animation\":\"rise\"}", "rise")]
    [InlineData("{\"widget_animation\":\"trace\"}", "trace")]
    public void WidgetAnimationPersistsWithoutOverridingSavedChoices(string json, string expected)
    {
        Assert.Equal("trace", WidgetPreviewStyle.FromConfig(new()).Animation);
        string directory = Directory.CreateTempSubdirectory("halo-widget-effect-").FullName;
        try
        {
            string path = Path.Combine(directory, "config.json");
            File.WriteAllText(path, json);
            var store = new ConfigStore(path);
            var settings = store.Load();
            Assert.Equal(expected, settings["widget_animation"]!.GetValue<string>());
            Assert.True(store.Save(settings));
            Assert.Equal(expected, WidgetPreviewStyle.FromConfig(store.Load()).Animation);
        }
        finally { Directory.Delete(directory, true); }
    }

    [Theory]
    [InlineData(null, "widget", false, false)]
    [InlineData("{}", "tray", true, true)]
    [InlineData("{\"last_version\":\"1.18.0\"}", "tray", true, true)]
    [InlineData("{\"last_version\":\"2.0.0\"}", "tray", true, true)]
    [InlineData("{\"display_mode\":\"tray\",\"last_version\":\"2.0.0\",\"last_channel\":\"pre-release\"}", "tray", true, true)]
    [InlineData("{\"display_mode\":\"widget\",\"last_version\":\"2.0.0\"}", "widget", false, false)]
    [InlineData("{\"display_mode\":\"widget\",\"last_version\":\"1.18.0\"}", "widget", true, false)]
    [InlineData("{\"whats_new\":false}", "tray", false, false)]
    [InlineData("{\"last_version\":\"2.1.0\"}", "tray", false, false)]
    public void OnlyNewProfilesStartInWidgetAndExistingUsersGetOneOffer(
        string? saved, string mode, bool show, bool offer)
    {
        string directory = Directory.CreateTempSubdirectory("halo-offer-").FullName;
        try
        {
            string path = Path.Combine(directory, "config.json");
            if (saved is not null) File.WriteAllText(path, saved);
            var store = new ConfigStore(path);
            bool existed = File.Exists(path);
            var config = store.Load(true, () => "en");
            Assert.Equal(mode, config["display_mode"]!.GetValue<string>());
            var plan = WhatsNewContent.Plan(existed, config, "2.0.0", "pre-release");
            Assert.Equal(show, plan.ShouldShow);
            Assert.Equal(offer, plan.OfferWidget);
            Assert.Equal(mode, plan.Settings["display_mode"]!.GetValue<string>());
            Assert.True(plan.ShouldSave);
            Assert.True(store.Save(plan.Settings));
            var again = WhatsNewContent.Plan(true, store.Load(), "2.0.0", "pre-release");
            Assert.False(again.ShouldShow);
            Assert.False(again.OfferWidget);
            Assert.False(again.ShouldSave);
            // Explicitly choosing the tray later must not trigger another prompt.
            plan.Settings["display_mode"] = "tray";
            Assert.True(store.Save(plan.Settings));
            Assert.False(WhatsNewContent.Plan(true, store.Load(), "2.0.0", "pre-release").OfferWidget);
        }
        finally { Directory.Delete(directory, recursive: true); }
    }

    [Fact]
    public void DragReordersOnlyPresentDevicesAndKeepsDisconnectedSlots()
    {
        var config = ConfigStore.CreateDefaults();
        config["widget_order"] = WidgetOrder.Merge(["a", "missing", "b"], ["b", "c", "a"]);
        Assert.Equal(["b", "missing", "c", "a"], WidgetOrder.Read(config));
        Assert.Empty(WidgetOrder.Read(ConfigStore.CreateDefaults()));
        Assert.Throws<ArgumentException>(() => WidgetOrder.Merge([], ["a", "a"]));
    }

    [Theory]
    [InlineData("null")]
    [InlineData("{}")]
    [InlineData("[null]")]
    [InlineData("[false]")]
    [InlineData("[1]")]
    [InlineData("[\" \"]")]
    [InlineData("[\"mouse\",\"mouse\"]")]
    public void RejectsMalformedDeviceOrder(string json) =>
        Assert.False(ConfigStore.IsValidSetting("widget_order", JsonNode.Parse(json)));

    [Fact]
    public void MigratingDeviceKeysPreservesExistingPositionsAndRemovesDuplicates()
    {
        var config = ConfigStore.CreateDefaults();
        config["widget_order"] = WidgetOrder.Merge([], ["old", "headphones", "new", "kb"]);
        var aliases = new Dictionary<string, string> { ["old"] = "new", ["kb"] = "keyboard" };
        Assert.True(DeviceKeyMigration.Apply(config, aliases));
        Assert.Equal(["headphones", "new", "keyboard"], WidgetOrder.Read(config));
        Assert.False(DeviceKeyMigration.Apply(config, aliases));
    }

    [Fact]
    public void WidgetCaptionIsAnOptInBoolean()
    {
        const string key = "widget_caption";
        Assert.False(ConfigStore.CreateDefaults()[key]!.GetValue<bool>());
        Assert.True(ConfigStore.IsValidSetting(key, JsonValue.Create(true)));
        Assert.False(ConfigStore.IsValidSetting(key, JsonValue.Create("true")));
        Assert.False(ConfigStore.IsValidSetting(key, JsonValue.Create(1)));
        Assert.False(ConfigStore.IsValidSetting(key, null));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void LegacySignPreferenceIsDroppedWithoutDisablingCaptions(bool sign)
    {
        string directory = Directory.CreateTempSubdirectory("halo-widget-").FullName;
        try
        {
            string path = Path.Combine(directory, "config.json");
            var old = new JsonObject { ["widget_caption"] = true, ["widget_percent_sign"] = sign };
            File.WriteAllText(path, old.ToJsonString());
            var loaded = new ConfigStore(path).Load();
            Assert.True(loaded["widget_caption"]!.GetValue<bool>());
            Assert.False(loaded.ContainsKey("widget_percent_sign"));
        }
        finally { Directory.Delete(directory, recursive: true); }
    }

    [Fact]
    public void AppearanceAndDeviceOrderSurviveProfileRestart()
    {
        string directory = Directory.CreateTempSubdirectory("halo-widget-").FullName;
        string path = Path.Combine(directory, "config.json");
        try
        {
            var next = ConfigStore.CreateDefaults();
            next["display_mode"] = "widget";
            next["widget_display"] = "all";
            next["widget_size"] = "standard";
            next["widget_caption"] = true;
            next["widget_animation"] = "slide";
            next["widget_order"] = WidgetOrder.Merge([], ["bt:мышь", "usb:keyboard", "gamepad"]);
            Assert.True(new ConfigStore(path).Save(next));
            Assert.True(JsonNode.DeepEquals(next, new ConfigStore(path).Load()));
        }
        finally { Directory.Delete(directory, recursive: true); }
    }
}
