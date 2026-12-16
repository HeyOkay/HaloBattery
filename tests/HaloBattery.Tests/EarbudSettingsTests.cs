using System.Text.Json.Nodes;
using HaloBattery.Core.Config;
using HaloBattery.Core.Localization;

namespace HaloBattery.Tests;

/// <summary>#40: Settings > Advanced > Compatibility gives each opt-in reader its own
/// "Experimental" warning, whose text is "settings.&lt;name&gt;_hint".</summary>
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
        Assert.Contains("Warning(T(\"settings.experimental\"), T(\"settings.\" + name + \"_hint\"))", page);
        Assert.Contains("if (HaloBattery.Core.Config.ProviderPolicy.IsOptIn(providerName)) continue;", page);
    }
}
