using System.Text.Json.Nodes;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Config;
using HaloBattery.Core.Diagnostics;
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
        Assert.Equal([placeholder], TrayApplication.DrawnRows(preferences, [above], () => placeholder));
        Assert.Empty(TrayApplication.DrawnRows(preferences, [above], placeholder: null));
        Assert.Equal([mouse], TrayApplication.DrawnRows(preferences, [above, mouse], () => placeholder));
        Assert.Equal([at], TrayApplication.DrawnRows(preferences, [at], () => placeholder));
        Assert.Equal([at, mouse], TrayApplication.DrawnRows(preferences, [at, mouse], placeholder: null));
        // A kept disconnected device that ran out: the low-only rule keeps it, "Hide disconnected" still drops it.
        DeviceStatus ranOut = new("d", "Keyboard", 3, Online: false);
        Assert.Equal(hideDisconnected ? [] : [ranOut], TrayApplication.DrawnRows(preferences, [ranOut], placeholder: null));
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
