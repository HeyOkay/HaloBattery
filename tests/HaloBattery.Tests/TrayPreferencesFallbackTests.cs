using System.Text.Json.Nodes;
using HaloBattery.Core.Localization;
using HaloBattery.Core.Presentation;

namespace HaloBattery.Tests;

public sealed class TrayPreferencesFallbackTests
{
    private readonly Localizer localizer = new();
    [Theory]
    [InlineData("en")] [InlineData("ru")]
    public void FallbackMatchesSourcePreferenceOrderAndEveryLeafHasARealCallback(string language)
    {
        var config = new JsonObject { ["language"] = language, ["disabled_providers"] = new JsonArray("jbl") };
        var calls = new List<string>();
        var actions = new TrayPreferencesFallbackActions((key, value) => calls.Add(key + "=" + value?.ToJsonString()),
            (name, enabled) => calls.Add(name + "=" + enabled), enabled => calls.Add("autostart=" + enabled), () => calls.Add("check"));
        var menu = Build(config, language, actions);
        Assert.Equal(new[] { "language", "interval", "low", "full_alert", "time_left", "quiet_fullscreen", "low_sound", "hide_disconnected", "keep_disconnected",
            "bluetooth", "playstation_full_mode", "providers", "badges", "percent_in_icon", "filled_icons", "animation", "separate_tray_icons", "icon_theme", "ring_color", "status_file", "autostart", "update_check", "update_auto", "checkUpdate" },
            menu.Select(entry => entry.Id["fallback:".Length..]));
        Assert.All(menu, entry => Assert.False(entry.Label.StartsWith("preferences.", StringComparison.Ordinal)));
        foreach (var leaf in menu.SelectMany(entry => entry.Children.Count > 0 ? entry.Children : new[] { entry }))
        { Assert.NotNull(leaf.Invoke); int before = calls.Count; leaf.Invoke(); Assert.Equal(before + 1, calls.Count); }
        // #590: "Ring colour" follows "Icon colour" (a C#-only setting) and now ends that group.
        Assert.Equal(new[] { "fallback:keep_disconnected", "fallback:ring_color" }, menu.Where(entry => entry.DividerAfter).Select(entry => entry.Id));
    }
    [Fact]
    public void SelectionsKeepTypedValuesAndCurrentStateWhileTogglesReadLatestConfig()
    {
        var config = new JsonObject { ["interval"] = 60, ["low"] = 0, ["badges"] = false, ["filled_icons"] = true, ["icon_theme"] = "black" };
        var values = new List<(string Key, JsonNode? Value)>();
        var menu = Build(config, "en", new((key, value) => values.Add((key, value)), (_, _) => { }, _ => { }, () => { }));
        TrayMenuEntry Entry(string id) => menu.Single(entry => entry.Id == "fallback:" + id);
        Assert.Equal("fallback:interval:60", Entry("interval").Children.Single(entry => entry.IsChecked).Id);
        Entry("interval").Children.Single(entry => entry.Id == "fallback:interval:120").Invoke!();
        Assert.Equal(120, values.Last().Value!.GetValue<int>());
        Entry("filled_icons").Children.First().Invoke!(); Assert.False(values.Last().Value!.GetValue<bool>());
        Entry("icon_theme").Children.Single(entry => entry.Id.EndsWith(":white", StringComparison.Ordinal)).Invoke!();
        Assert.Equal("white", values.Last().Value!.GetValue<string>());
        config["badges"] = true; Entry("badges").Invoke!(); Assert.False(values.Last().Value!.GetValue<bool>());
        Assert.True(Entry("low").Children.First().IsChecked); Assert.Equal("Off", Entry("low").Children.First().Label);
    }
    [Fact]
    public void ProviderToggleUsesLatestDisabledMapAndKeepsSortedLocalizedLabels()
    {
        var config = new JsonObject { ["disabled_providers"] = new JsonArray() };
        var calls = new List<(string, bool)>();
        var menu = Build(config, "en", new((_, _) => { }, (name, enabled) => calls.Add((name, enabled)), _ => { }, () => { }));
        var families = menu.Single(entry => entry.Id == "fallback:providers").Children;
        Assert.Equal(new[] { "Alpha", "Zebra" }, families.Select(entry => entry.Label));
        config["disabled_providers"] = new JsonArray("jbl"); families.Single(entry => entry.Id.EndsWith(":jbl", StringComparison.Ordinal)).Invoke!();
        Assert.Equal(("jbl", true), calls.Single());
    }
    [Fact]
    public void FallbackEntriesCannotAlterNormalTrayMenuAndAppearOnlyOnExplicitFailureFlag()
    {
        var preferences = Build(new(), "en", new((_, _) => { }, (_, _) => { }, _ => { }, () => { }));
        var actions = new TrayMenuActions((_, _) => { }, () => { }, () => { }, () => { }, (_, _) => { }, _ => { }, (_, _) => { }) { Preferences = preferences };
        var normal = TrayMenuModel.Build(localizer, "en", new(), "2.0.0", () => null, "", actions);
        Assert.DoesNotContain(normal, entry => entry.Id == "preferences");
        var failed = TrayMenuModel.Build(localizer, "en", new(), "2.0.0", () => null, "", actions with { SettingsFallback = true });
        Assert.Same(preferences, failed.Single(entry => entry.Id == "preferences").Children);
        Assert.Equal(normal.Select(entry => entry.Id), failed.Where(entry => entry.Id != "preferences").Select(entry => entry.Id));
    }
    private IReadOnlyList<TrayMenuEntry> Build(JsonObject config, string language, TrayPreferencesFallbackActions actions) =>
        TrayPreferencesFallback.Build(localizer, language, config,
            [new("en", "English"), new("ru", "Русский")],
            [new("jbl", "Zebra", true), new("lamzu", "Alpha", false)], false, actions);
}
