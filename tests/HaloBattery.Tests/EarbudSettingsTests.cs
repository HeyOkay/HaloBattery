using System.Text.Json.Nodes;
using HaloBattery.Core.Config;
using HaloBattery.Core.Localization;

namespace HaloBattery.Tests;

/// <summary>One experimental banner, with the localized risks on each card.</summary>
public sealed class EarbudSettingsTests
{
    [Fact]
    public void EveryOptInTypeHasItsExperimentalHintInEveryLanguage()
    {
        var localizer = new Localizer();
        foreach (var language in localizer.Languages.Values)
            foreach (string name in ProviderPolicy.OptIn)
                Assert.True(language.Messages["settings." + name + "_hint"] is JsonValue value && value.TryGetValue<string>(out string? hint) && hint.Length > 40,
                    language.Code + " is missing settings." + name + "_hint");
    }

    [Fact]
    public void TheAdvancedPageGivesTheOptInTypesTheirOwnCardsAndLeavesThemOutOfTheFamilyList()
    {
        string page = File.ReadAllText(Path.Combine(ProviderContractTests.FindRepository(), "ui", "HaloBattery.Settings", "MainWindow.Pages.cs"));
        Assert.Contains("foreach (var name in HaloBattery.Core.Config.ProviderPolicy.OptIn)", page);
        Assert.Single(page.Split('\n'), line => line.Contains("p.Children.Add(Warning(", StringComparison.Ordinal));
        Assert.Contains("Warning(T(\"settings.experimental\"), \"\")", page);
        Assert.Contains("\"preferences.playstation\", \"settings.playstation_hint\"", page);
        Assert.Contains("Card(provider.Label, T(\"settings.\" + name + \"_hint\"), ToggleControl", page);
        Assert.Contains("if (HaloBattery.Core.Config.ProviderPolicy.IsOptIn(providerName)) continue;", page);
    }
}
