using System.Text.Json.Nodes;
using HaloBattery.Core.Config;
using HaloBattery.Core.Localization;
using HaloBattery.Core.Presentation;
using HaloBattery.Core.Providers.Vendors.Earbuds;
using HaloBattery.Core.Scheduling;
using HaloBattery.Core.Transport;
using HaloBattery.Tray.Shell;

namespace HaloBattery.Tests;

/// <summary>#40: the experimental earbud readers are opt-in device types - off until turned on in
/// enabled_providers, the setting Python #699 uses - and turning them on or off never disturbs the
/// ordinary disabled_providers list.</summary>
public sealed class ProviderPolicyTests
{
    private static JsonObject Config(string? disabled = null, string? enabled = null)
    {
        var config = ConfigStore.CreateDefaults();
        if (disabled is not null) config["disabled_providers"] = JsonNode.Parse(disabled);
        if (enabled is not null) config["enabled_providers"] = JsonNode.Parse(enabled);
        return config;
    }

    private static string[] Names(JsonNode? list) =>
        ((JsonArray)list!).Select(node => node!.GetValue<string>()).ToArray();

    [Fact]
    public void TheEarbudReadersAreOffUntilTurnedOn()
    {
        Assert.Equal(["airpods", "fastpair", "huawei_buds"], ProviderPolicy.OptIn);
        Assert.Empty((JsonArray)ConfigStore.CreateDefaults()["enabled_providers"]!);
        Assert.Equal(["airpods", "fastpair", "huawei_buds"], ProviderPolicy.Disabled(Config()).Order(StringComparer.Ordinal));
        Assert.Equal(["fastpair", "huawei_buds"], ProviderPolicy.Disabled(Config(enabled: """["airpods"]""")).Order(StringComparer.Ordinal));
        Assert.Empty(ProviderPolicy.Disabled(Config(enabled: """["fastpair","airpods","huawei_buds","future"]""")));
        // a type also listed as turned off stays off
        Assert.Contains("airpods", ProviderPolicy.Disabled(Config(disabled: """["airpods"]""", enabled: """["airpods"]""")));
    }

    [Fact]
    public void MalformedListsCountAsNothing()
    {
        Assert.Equal(["airpods", "fastpair", "huawei_buds", "xinput"], ProviderPolicy.Disabled(Config(disabled: """[7,{},"xinput"]""", enabled: "\"airpods\"")).Order(StringComparer.Ordinal));
        Assert.Equal(["fastpair", "huawei_buds"], ProviderPolicy.Disabled(Config(disabled: "{}", enabled: """[null,"airpods",1]""")).Order(StringComparer.Ordinal));
        Assert.True(ConfigStore.IsValidSetting("enabled_providers", JsonNode.Parse("""[1,null,"future-provider"]""")));
        Assert.False(ConfigStore.IsValidSetting("enabled_providers", JsonValue.Create("airpods")));
    }

    [Fact]
    public void TurningAReaderOnAndOffTouchesOnlyEnabledProviders()
    {
        var config = Config(disabled: """["lamzu_sw","future-provider"]""");
        var on = ProviderPolicy.WithProvider(config, "airpods", true);
        Assert.Equal(["airpods"], Names(on["enabled_providers"]));
        Assert.Equal(["future-provider", "lamzu_sw"], Names(on["disabled_providers"]));
        Assert.True(ProviderPolicy.Enabled(on, "airpods"));
        Assert.False(ProviderPolicy.Enabled(on, "fastpair"));
        Assert.Empty((JsonArray)config["enabled_providers"]!);                          // a copy; the original is untouched

        var razerOff = ProviderPolicy.WithProvider(on, "razer", false);
        Assert.Equal(["future-provider", "lamzu_sw", "razer"], Names(razerOff["disabled_providers"]));
        Assert.Equal(["airpods"], Names(razerOff["enabled_providers"]));                // the opt-in never leaks into disabled_providers
        Assert.True(ProviderPolicy.Enabled(razerOff, "airpods"));

        var off = ProviderPolicy.WithProvider(razerOff, "airpods", false);
        Assert.Empty(Names(off["enabled_providers"]));
        Assert.Equal(["future-provider", "lamzu_sw", "razer"], Names(off["disabled_providers"]));
        Assert.False(ProviderPolicy.Enabled(off, "airpods"));
        Assert.True(ProviderPolicy.Enabled(ProviderPolicy.WithProvider(off, "razer", true), "razer"));
    }

    [Fact]
    public void TurningAReaderOnClearsAStrayDisabledEntry()
    {
        var on = ProviderPolicy.WithProvider(Config(disabled: """["airpods"]"""), "airpods", true);
        Assert.Empty(Names(on["disabled_providers"]));
        Assert.True(ProviderPolicy.Enabled(on, "airpods"));
    }

    [Fact]
    public void SettingsAndTheFallbackMenuShowTheReadersOffAndTurnThemOn()
    {
        var localizer = new Localizer();
        var config = Config();
        var families = SettingsParityCatalog.Families(localizer, "en", ProviderPolicy.Disabled(config));
        Assert.Equal(("AirPods (experimental)", false), families.Where(f => f.Name == "airpods").Select(f => (f.Label, f.Enabled)).Single());
        Assert.Equal(("Fast Pair earbuds (experimental)", false), families.Where(f => f.Name == "fastpair").Select(f => (f.Label, f.Enabled)).Single());
        var calls = new List<(string, bool)>();
        var menu = TrayPreferencesFallback.Build(localizer, "en", config, [], families, false,
            new((_, _) => { }, (name, enabled) => calls.Add((name, enabled)), _ => { }, () => { }));
        var airpods = menu.Single(entry => entry.Id == "fallback:providers").Children.Single(entry => entry.Id == "fallback:provider:airpods");
        Assert.False(airpods.IsChecked);
        airpods.Invoke!();
        Assert.Equal(("airpods", true), calls.Single());
    }

    [Fact]
    public async Task WithTheDefaultSettingsTheStartupPreferencesLeaveTheWatcherStopped()
    {
        // TrayApplication.ApplyInitialProviderPreferences: every type in TrayPreferences.Disabled is
        // disabled in the coordinator before the first poll.
        var api = new FakeBleWatcherApi();
        var hub = new BleAdvertisementHub(api);
        using var polling = new PollingCoordinator([new(new AirPodsProvider(hub)), new(new FastPairProvider(hub))]);
        foreach (string name in new TrayPreferences(ConfigStore.CreateDefaults()).Disabled) polling.SetProviderEnabled(name, false);
        await polling.PollOnceAsync(force: true);
        await polling.PollOnceAsync(force: true);
        Assert.Equal(0, api.Runs);
        Assert.False(polling.IsProviderEnabled("airpods"));
        Assert.False(polling.IsProviderEnabled("fastpair"));
    }
}
