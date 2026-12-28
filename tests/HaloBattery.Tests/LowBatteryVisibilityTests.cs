using System.Text.Json.Nodes;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Config;
using HaloBattery.Core.Diagnostics;
using HaloBattery.Core.Localization;
using HaloBattery.Core.Presentation;
using HaloBattery.Settings;
using HaloBattery.Tray.Shell;

namespace HaloBattery.Tests;

// "Show only when battery is low" (#898).
public sealed class LowBatteryVisibilityTests
{
    private static JsonObject LowOnly(string key = "d") => Stored(JsonValue.Create(true), key);
    private static JsonObject Stored(JsonNode? value, string key = "d") =>
        new() { [LowBatteryVisibility.MapKey] = new JsonObject { [key] = value } };

    [Theory]
    [InlineData(15, 15, true)]
    [InlineData(16, 15, false)]
    [InlineData(0, 15, true)]
    [InlineData(100, 100, true)]
    [InlineData(100, 99, false)]
    // The alert is off for the device: the icon follows the level at which its ring is red.
    [InlineData(10, 0, true)]
    [InlineData(11, 0, false)]
    // A wrong-range threshold is not a level to compare against.
    [InlineData(10, -5, true)]
    [InlineData(11, 101, false)]
    // An out-of-range reading is not a level.
    [InlineData(-1, 20, false)]
    [InlineData(101, 100, false)]
    public void LowIsAKnownLevelAtOrBelowTheThreshold(int level, int low, bool expected) =>
        Assert.Equal(expected, LowBatteryVisibility.IsLow(level, low));

    [Fact]
    public void AnUnknownLevelIsNotLow() => Assert.False(LowBatteryVisibility.IsLow(null, 100));

    [Theory]
    [InlineData("true", true)]
    [InlineData("false", false)]
    [InlineData("\"true\"", false)]
    [InlineData("1", false)]
    [InlineData("null", false)]
    [InlineData("{}", false)]
    [InlineData("[true]", false)]
    public void OnlyABooleanTrueOptsADeviceIn(string json, bool expected)
    {
        var config = Stored(JsonNode.Parse(json));
        Assert.Equal(expected, LowBatteryVisibility.Enabled(config, "d"));
        Assert.False(LowBatteryVisibility.Enabled(config, "other"));
    }

    [Theory]
    [InlineData("true")]
    [InlineData("\"d\"")]
    [InlineData("[\"d\"]")]
    [InlineData("null")]
    public void AMapOfTheWrongTypeOptsNoDeviceIn(string json)
    {
        var config = new JsonObject { [LowBatteryVisibility.MapKey] = JsonNode.Parse(json) };
        Assert.False(LowBatteryVisibility.Enabled(config, "d"));
        Assert.True(new TrayPreferences(config).IconShown(new("d", "Keyboard", 90)));
    }

    [Fact]
    public void ADeviceWithoutTheOptionAlwaysHasItsIcon()
    {
        var preferences = new TrayPreferences(LowOnly("other"));
        Assert.True(preferences.IconShown(new("d", "Keyboard", 90)));
        Assert.True(preferences.IconShown(new("d", "Keyboard")));
        Assert.True(preferences.IconShown(new("d", "Keyboard", 90, Online: false)));
    }

    [Fact]
    public void TheIconFollowsTheDevicesOwnThresholdThenTheDefault()
    {
        var config = LowOnly();
        config["low"] = 20;
        var preferences = new TrayPreferences(config);
        Assert.False(preferences.IconShown(new("d", "Keyboard", 21)));
        Assert.True(preferences.IconShown(new("d", "Keyboard", 20)));
        config["lows"] = new JsonObject { ["d"] = 5 };
        Assert.False(preferences.IconShown(new("d", "Keyboard", 20)));
        Assert.True(preferences.IconShown(new("d", "Keyboard", 5)));
        config["lows"] = new JsonObject { ["d"] = 0 };
        Assert.True(preferences.IconShown(new("d", "Keyboard", LowBatteryVisibility.LevelWithoutAlert)));
        Assert.False(preferences.IconShown(new("d", "Keyboard", LowBatteryVisibility.LevelWithoutAlert + 1)));
        // A stored threshold of the wrong type falls back to the default, as it does for the alert.
        config["lows"] = new JsonObject { ["d"] = "5" };
        Assert.True(preferences.IconShown(new("d", "Keyboard", 20)));
    }

    [Fact]
    public void ChargingAndDisconnectedDevicesAreJudgedByLevelAlone()
    {
        var preferences = new TrayPreferences(LowOnly());
        // Plugged in while low: visible until the charge is above the threshold.
        Assert.True(preferences.IconShown(new("d", "Keyboard", 12, Charging: true)));
        Assert.False(preferences.IconShown(new("d", "Keyboard", 21, Charging: true)));
        // A kept disconnected device keeps its last level: one that ran out stays visible.
        Assert.True(preferences.IconShown(new("d", "Keyboard", 3, Online: false)));
        Assert.False(preferences.IconShown(new("d", "Keyboard", 80, Online: false)));
        Assert.False(preferences.IconShown(new("d", "Keyboard", null, Online: false)));
    }

    // #903 review: the rule is wired through Draw's own row choice (TrayApplication.DrawnRows), which gives the tray
    // icons (with the placeholder) and the widget list (no placeholder), with and without #923's "Hide disconnected".
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void DrawShowsALowOnlyDeviceOnlyAtItsLevel(bool hideDisconnected)
    {
        var config = LowOnly();
        config["low"] = 20;
        config["hide_disconnected"] = hideDisconnected;
        var preferences = new TrayPreferences(config);
        DeviceStatus above = new("d", "Keyboard", 21), at = new("d", "Keyboard", 20), mouse = new("m", "Mouse", 80),
            placeholder = new("app", "No devices found", Online: false);
        Assert.Equal([placeholder], TrayApplication.DrawnRows(preferences, new(), [above], _ => placeholder));
        Assert.Empty(TrayApplication.DrawnRows(preferences, new(), [above], placeholder: null));
        Assert.Equal([mouse], TrayApplication.DrawnRows(preferences, new(), [above, mouse], _ => placeholder));
        Assert.Equal([at], TrayApplication.DrawnRows(preferences, new(), [at], _ => placeholder));
        Assert.Equal([at, mouse], TrayApplication.DrawnRows(preferences, new(), [at, mouse], placeholder: null));
        // A kept disconnected device that ran out: the low-only rule keeps it, "Hide disconnected" still drops it.
        DeviceStatus ranOut = new("d", "Keyboard", 3, Online: false);
        Assert.Equal(hideDisconnected ? [] : [ranOut], TrayApplication.DrawnRows(preferences, new(), [ranOut], placeholder: null));
    }

    // #903 review: a reading that hovers on the threshold doesn't make the icon blink. Once shown it stays until the
    // level is above low + 5 (the low alert's re-arm margin); once hidden it comes back only at the low level.
    [Fact]
    public void OnceShownTheIconStaysUntilTheLevelIsFiveAboveLow()
    {
        var config = LowOnly();
        config["low"] = 20;
        config["hide_disconnected"] = true;
        var preferences = new TrayPreferences(config);
        var showing = new LowBatteryIcons();
        DeviceStatus placeholder = new("app", "No devices found", Online: false);
        DeviceStatus[] Drawn(int level) => TrayApplication.DrawnRows(preferences, showing, [new("d", "Keyboard", level)], _ => placeholder);
        bool Shown(int level) => Drawn(level) is [{ Key: "d" }];
        Assert.Equal([true, true, true, true, false, false, false, true], new[] { 20, 21, 20, 25, 26, 21, 21, 20 }.Select(Shown));
        // The alert-off level (10%) gets the same margin.
        config["lows"] = new JsonObject { ["d"] = 0 };
        Assert.Equal([false, false, true, true, false], new[] { 16, 11, 10, 15, 16 }.Select(Shown));
        // An unknown level (charging with no level) hides it at once and forgets it.
        Assert.True(Shown(10));
        Assert.Empty(TrayApplication.DrawnRows(preferences, showing, [new("d", "Keyboard", null, Charging: true, UiMessage: "state.charging_level_unknown")], placeholder: null));
        Assert.False(Shown(15));
    }

    // #958 review: with "Hide disconnected devices" on too, a row that filter drops is still judged by the low-only rule.
    // A no-link row (online, no level, no reason) or an offline row without a level clears the latch, so the device at
    // 23% afterwards stays hidden until it is back at its low level.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AnUnknownLevelHiddenByHideDisconnectedStillClearsTheShownIcon(bool online)
    {
        var config = LowOnly();
        config["low"] = 20;
        config["hide_disconnected"] = true;
        var preferences = new TrayPreferences(config);
        var showing = new LowBatteryIcons();
        DeviceStatus mouse = new("m", "Mouse", 80);
        DeviceStatus[] Drawn(DeviceStatus keyboard) => TrayApplication.DrawnRows(preferences, showing, [keyboard, mouse], placeholder: null);
        Assert.Equal(["d", "m"], Drawn(new("d", "Keyboard", 20)).Select(row => row.Key));
        Assert.Equal(["m"], Drawn(new("d", "Keyboard", null, Online: online)).Select(row => row.Key));
        Assert.Equal(["m"], Drawn(new("d", "Keyboard", 23)).Select(row => row.Key));
        Assert.Equal(["d", "m"], Drawn(new("d", "Keyboard", 20)).Select(row => row.Key));
    }

    [Fact]
    public void AShownIconIsForgottenWhenTheDeviceLeavesTheRowsOrTheOptionIsTurnedOff()
    {
        var config = LowOnly();
        config["low"] = 20;
        var preferences = new TrayPreferences(config);
        var showing = new LowBatteryIcons();
        DeviceStatus mouse = new("m", "Mouse", 80);
        bool Shown(int level) => TrayApplication.DrawnRows(preferences, showing, [new("d", "Keyboard", level), mouse], placeholder: null) is [{ Key: "d" }, _];
        Assert.True(Shown(20));
        Assert.True(Shown(23));
        // Removed from the tray's rows (forgotten, hidden, type turned off): back at 23 it starts from the plain threshold.
        Assert.Equal([mouse], TrayApplication.DrawnRows(preferences, showing, [mouse], placeholder: null));
        Assert.False(Shown(23));
        Assert.True(Shown(20));
        // The option turned off and on again: the same.
        config[LowBatteryVisibility.MapKey] = new JsonObject();
        Assert.True(Shown(23));
        config[LowBatteryVisibility.MapKey] = new JsonObject { ["d"] = true };
        Assert.False(Shown(23));
        // A row #923's "Hide disconnected" leaves out is still one of the tray's rows: the device keeps its place.
        Assert.True(Shown(20));
        config["hide_disconnected"] = true;
        Assert.Equal([mouse], TrayApplication.DrawnRows(preferences, showing, [new("d", "Keyboard", 23, Online: false), mouse], placeholder: null));
        config["hide_disconnected"] = false;
        Assert.True(Shown(23));
    }

    // #903 review: with devices monitored but none drawn, the placeholder icon and the widget's idle text don't say
    // "No devices found", which people quote when they report a device Halo can't find.
    [Fact]
    public void ThePlaceholderSaysNoDeviceIsShownWhileDevicesAreMonitored()
    {
        var config = LowOnly();
        config["low"] = 20;
        config["hide_disconnected"] = true;
        var preferences = new TrayPreferences(config);
        static DeviceStatus Placeholder(string message) => new("app", message, Online: false);
        DeviceStatus above = new("d", "Keyboard", 80), off = new("m", "Mouse", 60, Online: false);
        Assert.Equal("menu.nothing_to_show", Assert.Single(TrayApplication.DrawnRows(preferences, new(), [above], Placeholder)).Name);
        Assert.Equal("menu.nothing_to_show", Assert.Single(TrayApplication.DrawnRows(preferences, new(), [off], Placeholder)).Name);
        Assert.Equal("menu.nothing_to_show", Assert.Single(TrayApplication.DrawnRows(preferences, new(), [above, off], Placeholder)).Name);
        Assert.Equal("menu.no_devices", Assert.Single(TrayApplication.DrawnRows(preferences, new(), [], Placeholder)).Name);
        // The widget's idle text (TooltipFor(null)) uses the same choice over the tray's rows.
        Assert.Equal("menu.nothing_to_show", TrayApplication.EmptyMessage([above]));
        Assert.Equal("menu.no_devices", TrayApplication.EmptyMessage([]));
        var text = new Localizer();
        Assert.Equal("No devices to show right now", text.Translate("menu.nothing_to_show", "en"));
        foreach (string language in text.Languages.Keys)
            Assert.NotEqual(text.Translate("menu.no_devices", language), text.Translate("menu.nothing_to_show", language));
    }

    [Theory]
    [InlineData(25, 20, true, true)]
    [InlineData(26, 20, true, false)]
    [InlineData(21, 20, false, false)]
    [InlineData(15, 0, true, true)]
    [InlineData(16, 0, true, false)]
    [InlineData(100, 99, true, true)]
    public void AShownIconKeepsTheAlertsReArmMargin(int level, int low, bool wasShown, bool expected) =>
        Assert.Equal(expected, LowBatteryVisibility.IsLow(level, low, wasShown));

    // #903 review: the card sits next to the alert card, so its hint names the level used when the alert is off.
    [Fact]
    public void TheHintNamesTheLevelUsedWhenTheAlertIsOff()
    {
        var text = new Localizer();
        Assert.Equal("The device stays monitored. Its icon appears at or below its low battery alert level (10% if the alert is off).",
            text.Translate("settings.show_when_low_hint", "en"));
        foreach (string language in text.Languages.Keys)
            Assert.Matches(@"\(.*10\s?%.*\)|\uFF08.*10\s?%.*\uFF09", text.Translate("settings.show_when_low_hint", language));
    }

    [Fact]
    public void TheEditorStoresTrueAndRemovesTheEntryWhenTurnedOff()
    {
        DeviceStatus device = new("d", "Keyboard", 50);
        var config = new JsonObject { ["hidden"] = new JsonObject { ["other"] = "Mouse" }, [LowBatteryVisibility.MapKey] = new JsonObject { ["other"] = true } };
        var on = DevicePreferenceEditor.Apply(config, [device], "d", "low_only", JsonValue.Create(true));
        Assert.True(on.Changed); Assert.False(on.ResetLow); Assert.False(on.ClearCustom);
        Assert.True(LowBatteryVisibility.Enabled(on.Settings, "d"));
        Assert.True(LowBatteryVisibility.Enabled(on.Settings, "other"));
        Assert.True(JsonNode.DeepEquals(config["hidden"], on.Settings["hidden"]));
        Assert.False(LowBatteryVisibility.Enabled(config, "d")); // The source object is never edited.
        var off = DevicePreferenceEditor.Apply(on.Settings, [device], "d", "low_only", JsonValue.Create(false));
        Assert.False(off.Settings[LowBatteryVisibility.MapKey]!.AsObject().ContainsKey("d"));
        Assert.True(LowBatteryVisibility.Enabled(off.Settings, "other"));
    }

    [Theory]
    [InlineData("\"true\"")]
    [InlineData("1")]
    [InlineData("null")]
    public void TheEditorRejectsAValueThatIsNotABoolean(string json)
    {
        var config = new JsonObject { ["sentinel"] = "keep" };
        Assert.Throws<ArgumentException>(() => DevicePreferenceEditor.Apply(config, [new("d", "Keyboard", 50)], "d", "low_only", JsonNode.Parse(json)));
        Assert.Single(config);
    }

    [Fact]
    public void TheChoiceFollowsADeviceToItsNewKey()
    {
        var config = LowOnly("old");
        Assert.True(DeviceKeyMigration.Apply(config, new Dictionary<string, string> { ["old"] = "new" }));
        Assert.False(LowBatteryVisibility.Enabled(config, "old"));
        Assert.True(LowBatteryVisibility.Enabled(config, "new"));
    }

    [Fact]
    public void SettingsReadsTheChoiceSeparatelyFromHidden()
    {
        DeviceStatus device = new("d", "Keyboard", 50);
        Assert.False(SettingsDevicePreferences.Read(new JsonObject(), device).LowOnly);
        var chosen = SettingsDevicePreferences.Read(LowOnly(), device);
        Assert.True(chosen.LowOnly); Assert.False(chosen.Hidden);
        Assert.False(SettingsDevicePreferences.Read(Stored(JsonValue.Create("true")), device).LowOnly);
        var both = LowOnly(); both["hidden"] = new JsonObject { ["d"] = "Keyboard" };
        var hidden = SettingsDevicePreferences.Read(both, device);
        Assert.True(hidden.Hidden); Assert.True(hidden.LowOnly);
    }

    [Fact]
    public void DiagnosticsNamesDevicesShownOnlyWhenLow()
    {
        var report = DiagnosticsReport.Generate(new DiagnosticsContext
        {
            Results = [new DeviceStatus("d", "Keyboard", 90)],
            Settings = JsonNode.Parse("""{"hidden":{"h":"Hidden"},"low_only":{"d":true},"names":{"d":"Alias"}}""")!.AsObject(),
            HistoryLines = [], RecentLogLines = []
        });
        Assert.Contains("hidden by the user: Hidden   [h]\nshown only when battery is low: True   [d]\nrenamed by the user: Alias   [d]", report);
    }
}
