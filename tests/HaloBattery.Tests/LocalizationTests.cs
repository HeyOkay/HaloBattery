using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Localization;
using Xunit;

namespace HaloBattery.Tests;

public sealed class LocalizationTests
{
    private readonly Localizer text = new();
    [Fact]
    public void AllCatalogsRetainKeysFormsAndNamedPlaceholders()
    {
        Assert.Equal(12, text.Languages.Count);
        var english = text.Languages["en"].Messages;
        HashSet<string> Fields(string s) => Regex.Matches(s, @"\{([A-Za-z_][A-Za-z0-9_]*)\}").Select(m => m.Groups[1].Value).ToHashSet();
        foreach (var language in text.Languages.Values)
        {
            Assert.Equal(english.Select(p => p.Key).Order(), language.Messages.Select(p => p.Key).Order());
            foreach (var (key, message) in language.Messages)
            {
                var reference = english[key] is JsonObject referenceForms ? referenceForms["other"]!.GetValue<string>() : english[key]!.GetValue<string>();
                var forms = message is JsonObject plural ? plural.Select(p => p.Value!.GetValue<string>()) : [message!.GetValue<string>()];
                if (message is JsonObject formMap)
                {
                    Assert.Equal(language.PluralForms.Order(), formMap.Select(p => p.Key).Order());
                }

                foreach (var form in forms)
                {
                    Assert.False(string.IsNullOrWhiteSpace(form));
                    Assert.True(Fields(reference).SetEquals(Fields(form)));
                }
            }
        }
    }

    [Theory]
    [InlineData("en", 1, "one")]
    [InlineData("fr", 0, "one")]
    [InlineData("fr", 2, "other")]
    [InlineData("ru", 21, "one")]
    [InlineData("ru", 12, "many")]
    [InlineData("uk", -22, "few")]
    [InlineData("pl", 21, "many")]
    [InlineData("pl", -1, "one")]
    [InlineData("pl", 22, "few")]
    [InlineData("ja", 1, "other")]
    [InlineData("zh-TW", 2, "other")]
    public void PluralRulesMatchPython(string code, int count, string form) => Assert.Equal(form, Localizer.PluralForm(text.Languages[code].PluralRule, count));
    [Fact]
    public void SignedFractionalAndBooleanPluralCounts()
    {
        foreach (var rule in new[]
        {
            "_east_slavic_plural",
            "_polish_plural"
        }

        )
        {
            Assert.Equal("other", Localizer.PluralForm(rule, true));
            Assert.Equal("other", Localizer.PluralForm(rule, 1d));
            Assert.Equal("other", Localizer.PluralForm(rule, "2"));
        }

        Assert.Equal("one", Localizer.PluralForm("one_other", true));
        Assert.Equal("one", Localizer.PluralForm("_french_plural", false));
    }

    [Fact]
    public void FallbackAndMissingArgumentsStayVisible()
    {
        Assert.Equal("Preferences", text.Translate("menu.preferences", "FR"));
        Assert.Throws<KeyNotFoundException>(() => text.Translate("does.not.exist"));
        Assert.Throws<KeyNotFoundException>(() => text.Translate("device.description", parameters: new Dictionary<string, object?> { ["name"] = "a" }));
        Assert.Throws<ArgumentException>(() => text.Translate("duration.hours"));
        Assert.Equal("{state}: 100%", text.Translate("device.description", parameters: new Dictionary<string, object?>
        {
            ["name"] = "{state}",
            ["state"] = "100%",
            ["unused"] = "yes"
        }));
        var languages = text.Languages.ToDictionary(p => p.Key, p => p.Value with { Messages = p.Value.Messages.DeepClone().AsObject() });
        languages["fr"].Messages.Remove("duration.days");
        languages["fr"].Messages["duration.hours"]!["one"] = null;
        var custom = new Localizer(languages);
        Assert.Equal("about 0 days of use left", custom.Translate("duration.days", "fr", 0));
        Assert.Equal("about 0 h of use left", custom.Translate("duration.hours", "fr", 0));
    }

    [Fact]
    public void EveryLanguageRendersCountsAndDurationsWithoutUnfilledFields()
    {
        foreach (var code in text.Languages.Keys)
        {
            foreach (var count in new[]
            {
                -1,
                0,
                1,
                2,
                5,
                11,
                1000000
            }

            )
            {
                var value = text.Translate("duration.days", code, count);
                Assert.Contains(count.ToString(), value);
                Assert.DoesNotContain("{", value);
            }

            foreach (var seconds in new[]
            {
                -1d,
                0,
                0.1,
                3599,
                3600,
                5400,
                47.6 * 3600,
                48 * 3600,
                5e9
            }

            )
            {
                Assert.DoesNotContain("{", text.FormatLeft(seconds, code));
            }
        }

        Assert.Equal("about 2 h of use left", text.FormatLeft(5400));
        Assert.Equal("about 2 h of use left", text.FormatLeft(9000)); // ties to even
        Assert.Equal("no use left", text.FormatLeft(0));
        Assert.Equal("about 2 days of use left", text.FormatLeft(48 * 3600));
    }

    [Theory]
    [InlineData(0x080c, "fr")]
    [InlineData(0x0c07, "de")]
    [InlineData(0x7c15, "pl")]
    [InlineData(0x0404, "zh-TW")]
    [InlineData(0x0804, "zh-CN")]
    [InlineData(0x0411, "ja")]
    [InlineData(0, "en")]
    [InlineData(0x10000, "en")]
    public void DetectsWindowsUiLanguageWithoutNativeCall(int id, string code) => Assert.Equal(code, text.DetectLanguage(id));
    [Fact]
    public void TooltipPreservesUtf16BoundaryAndDropsMalformedSurrogates()
    {
        Assert.Equal(new string ('x', 126), Localizer.Tooltip(new string ('x', 126) + "🎧"));
        Assert.Equal(new string ('x', 125) + "🎧", Localizer.Tooltip(new string ('x', 125) + "🎧"));
        Assert.Equal(string.Concat(Enumerable.Repeat("🎧", 63)), Localizer.Tooltip(string.Concat(Enumerable.Repeat("🎧", 100))));
        Assert.Equal("ab", Localizer.Tooltip("a\ud800b"));
        Assert.Equal(new string ('電', 127), Localizer.Tooltip(new string ('電', 200)));
    }

    [Fact]
    public void DeviceStatePrecedenceAndEnglishDiagnostics()
    {
        var s = new DeviceStatus("a", "Headset", 50, Charging: true, Online: false);
        Assert.Equal("Headset: 50%, charging (last known value, device asleep)", text.Describe(s));
        Assert.Equal(text.Translate("state.poll_stale", parameters: new Dictionary<string, object?> { ["level"] = 50 }), text.DeviceState(s with { PollingStale = true, PollingPaused = true }));
        Assert.Equal("50%", text.DeviceState(s with { PollingPaused = true }));
        Assert.Equal("about half", text.DeviceState(s with { Approx = "about half" }));
        Assert.Equal("Phone: 50% (last reported by Phone Link)", text.Describe(s with { Name = "Phone", Source = "phone_link", UiMessage = "state.phone_link_last_reported", PollingStale = true }));
    }
}
