using System.Text.Json.Nodes;
using HaloBattery.Core.Localization;
using HaloBattery.Core.Metadata;
using HaloBattery.Core.Updates;

namespace HaloBattery.Tests;

public sealed class WhatsNewTests
{
    [Theory]
    [InlineData("en")]
    [InlineData("ru")]
    public void BundledPayloadHasCurrentVersionLocalizedChromeAndActualCurrentFeatures(string language)
    {
        var payload = WhatsNewContent.Build(ApplicationVersion.Current, language);
        var localizer = new Localizer();
        Assert.Equal("2.1.2", payload.Version); Assert.Equal(language, payload.Language);
        Assert.Empty(payload.Subtitle); // Version is already displayed beside the wordmark.
        Assert.Contains($"Halo Battery v{ApplicationVersion.Current}", payload.Title);
        Assert.Contains(localizer.Translate("whatsnew.title", language), payload.Title);
        Assert.Equal(localizer.Translate("whatsnew.title", language), payload.Heading);
        Assert.Equal(localizer.Translate("settings.close", language), payload.CloseLabel);
        Assert.Equal(localizer.Translate("whatsnew.got_it", language), payload.GotItLabel);
        Assert.Equal(localizer.Translate("whatsnew.full_notes", language), payload.FullNotesLabel);
        Assert.Equal(new[] { localizer.Translate("whatsnew.changed", language), localizer.Translate("whatsnew.fixed", language) }, payload.Sections.Select(section => section.Heading));
        Assert.All(payload.Sections, section => Assert.All(section.Items, item => Assert.False(string.IsNullOrWhiteSpace(item))));
        Assert.Contains(language == "ru" ? "Отдельные значки в трее" : "separate tray icons", payload.Sections[0].Items[0], StringComparison.OrdinalIgnoreCase);
        Assert.Contains(language == "ru" ? "при низком заряде" : "battery is low", payload.Sections[0].Items[1]);
        Assert.Contains("ROCCAT Kone XP Air", payload.Sections[0].Items[2]);
        Assert.Contains("StartAllBack", payload.Sections[1].Items[0]);
        Assert.Contains(language == "ru" ? "окно настроек" : "Settings window", payload.Sections[1].Items[1]);
        Assert.DoesNotContain("1.18.0", string.Join(" ", payload.Sections.SelectMany(section => section.Items)));
        Assert.Equal(new Uri(WhatsNewContent.NotesUrl), payload.NotesUri);
        Assert.Equal("https", payload.NotesUri.Scheme);
        Assert.Contains("/HeyOkay/HaloBattery/", payload.NotesUri.AbsoluteUri);
        Assert.Equal(ApplicationVersion.Channel == "pre-release"
            ? "https://github.com/HeyOkay/HaloBattery/blob/pre-release/CHANGELOG.md#212---unreleased"
            : "https://github.com/HeyOkay/HaloBattery/releases/tag/v" + ApplicationVersion.Current,
            payload.NotesUri.AbsoluteUri);
    }

    [Fact]
    public void LocaleFallbackAndPriorVersionSubtitleDoNotChangeTheBundledReleaseIdentity()
    {
        var fallback = WhatsNewContent.Build(ApplicationVersion.Current, "unsupported-language");
        Assert.Equal("en", fallback.Language);
        var ru = WhatsNewContent.Build(ApplicationVersion.Current, "ru", "1.18.0");
        Assert.Contains("1.18.0", ru.Subtitle); Assert.Equal(ApplicationVersion.Current, ru.Version);
        Assert.StartsWith("Обновлено", ru.Subtitle);
        var invalidFrom = WhatsNewContent.Build(ApplicationVersion.Current, "ru", "<old>\n");
        Assert.DoesNotContain("<old>", invalidFrom.Subtitle);
        Assert.Empty(invalidFrom.Subtitle);
    }

    [Fact]
    public void ManualOpeningOfTheSameVersionDoesNotClaimAnUpgradeInEnglishOrRussian()
    {
        var en = WhatsNewContent.Build(ApplicationVersion.Current, "en", ApplicationVersion.Current);
        var ru = WhatsNewContent.Build(ApplicationVersion.Current, "ru", ApplicationVersion.Current);
        Assert.Empty(en.Subtitle);
        Assert.Empty(ru.Subtitle);
        Assert.Equal(ApplicationVersion.Current, en.Version);
        Assert.Equal(ApplicationVersion.Current, ru.Version);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("1.18.0")]
    [InlineData("2.0.0")]
    [InlineData("2.0.1")]
    [InlineData("2.1.0")]
    [InlineData("2.1.1")]
    [InlineData("2.1.3")]
    public void ContentNeverRelabelsTheCurrentNotesAsAnUnbundledVersion(string? version) =>
        Assert.Throws<ArgumentException>(() => WhatsNewContent.Build(version!, "en"));

    [Fact]
    public void OversizedVersionCannotBeUsedAsTitleContent() =>
        Assert.Throws<ArgumentException>(() => WhatsNewContent.Build(new string('9', 4096), "en"));

    [Fact]
    public void PayloadCollectionsCannotBeMutatedByAnotherWindowRequest()
    {
        var first = WhatsNewContent.Build(ApplicationVersion.Current, "en");
        var sections = Assert.IsAssignableFrom<IList<WhatsNewSection>>(first.Sections);
        var items = Assert.IsAssignableFrom<IList<string>>(first.Sections[0].Items);
        string original = items[0];
        Assert.Throws<NotSupportedException>(() => { items[0] = "mutated"; });
        Assert.Throws<NotSupportedException>(() => { sections[0] = new("mutated", []); });
        _ = WhatsNewContent.Build(ApplicationVersion.Current, "ru");
        Assert.Equal(original, first.Sections[0].Items[0]);
    }

    [Theory]
    [InlineData(false, null, "stable", "stable", false, true)]
    [InlineData(true, null, "stable", "stable", true, true)]
    [InlineData(true, ApplicationVersion.Current, "stable", "stable", false, false)]
    [InlineData(true, "2.0.0", "stable", "stable", true, true)]
    [InlineData(true, "2.0.0", "stable", "pre-release", true, true)]
    [InlineData(true, "1.18.0", "stable", "stable", true, true)]
    [InlineData(true, "2.2.0", "stable", "stable", false, true)]
    [InlineData(true, ApplicationVersion.Current, "pre-release", "stable", true, true)]
    [InlineData(true, ApplicationVersion.Current, "stable", "pre-release", false, true)]
    [InlineData(true, "1.18.0", "pre-release", "pre-release", true, true)]
    [InlineData(true, "malformed", "stable", "stable", false, true)]
    public void StartupMatchesFreshLegacyUpgradeRepeatDowngradeAndChannelSemantics(bool existed, string? previous,
        string previousChannel, string channel, bool show, bool save)
    {
        var config = new JsonObject { ["last_channel"] = previousChannel };
        if (previous is not null) config["last_version"] = previous;
        var plan = WhatsNewContent.Plan(existed, config, ApplicationVersion.Current, channel);
        Assert.Equal(show, plan.ShouldShow); Assert.Equal(save, plan.ShouldSave);
        Assert.Null(plan.FailedUpdateTarget);
        if (save)
        {
            Assert.Equal(ApplicationVersion.Current, plan.Settings["last_version"]!.GetValue<string>());
            Assert.Equal(channel, plan.Settings["last_channel"]!.GetValue<string>());
        }
        Assert.Equal(previous, config["last_version"]?.GetValue<string>());
    }

    [Fact]
    public void DisabledPromptStillRecordsTheRunningVersionAndPreservesUnknownSettings()
    {
        var config = JsonNode.Parse("""{"last_version":"1.18.0","whats_new":false,"custom_icons":{"one":"asset"},"future":{"keep":[1,2,3]}}""")!.AsObject();
        string before = config.ToJsonString();
        var plan = WhatsNewContent.Plan(true, config, ApplicationVersion.Current);
        Assert.False(plan.ShouldShow); Assert.True(plan.ShouldSave);
        Assert.False(plan.Settings["whats_new"]!.GetValue<bool>());
        Assert.Equal(ApplicationVersion.Current, plan.Settings["last_version"]!.GetValue<string>());
        Assert.Equal(config["future"]!.ToJsonString(), plan.Settings["future"]!.ToJsonString());
        plan.Settings["custom_icons"]!["one"] = "different";
        Assert.Equal(before, config.ToJsonString());
    }

    [Theory]
    [InlineData("2.2.0", "stable", true)]
    [InlineData(ApplicationVersion.Current, "pre-release", true)]
    [InlineData(ApplicationVersion.Current, "stable", false)]
    [InlineData("2.0.0", "pre-release", false)]
    [InlineData("2.0.0", "stable", false)]
    public void UpdateAttemptsAreConsumedAndUncompletedTargetsCannotShowSuccessNotes(string target, string channel, bool failed)
    {
        var config = new JsonObject
        {
            ["last_version"] = "1.18.0", ["update_from"] = "1.18.0", ["update_target"] = target,
            ["whats_new_notes"] = new JsonObject { ["version"] = target, ["notes"] = "cached source release notes" }
        };
        var plan = WhatsNewContent.Plan(true, config, ApplicationVersion.Current, channel);
        Assert.True(plan.ShouldSave); Assert.Equal(!failed, plan.ShouldShow);
        Assert.Equal(failed ? target : null, plan.FailedUpdateTarget);
        Assert.False(plan.Settings.ContainsKey("update_from")); Assert.False(plan.Settings.ContainsKey("update_target"));
        Assert.Equal(!failed, plan.Settings.ContainsKey("whats_new_notes"));
        Assert.True(config.ContainsKey("update_from")); Assert.Equal("1.18.0", plan.FromVersion);
    }

    [Fact]
    public void HistoricalCachedTargetParticipatesOnlyWhenThereWasAnUpdateAttempt()
    {
        var config = JsonNode.Parse("""{"last_version":"1.18.0","update_from":"1.18.0","whats_new_notes":{"version":"2.2.0","notes":"future"}}""")!.AsObject();
        var failed = WhatsNewContent.Plan(true, config, ApplicationVersion.Current);
        Assert.Equal("2.2.0", failed.FailedUpdateTarget); Assert.False(failed.ShouldShow);
        config.Remove("update_from");
        var ordinary = WhatsNewContent.Plan(true, config, ApplicationVersion.Current);
        Assert.Null(ordinary.FailedUpdateTarget); Assert.True(ordinary.ShouldShow);
    }

    [Fact]
    public void PersistedStartupSnapshotPreventsRepeatedAutoShowWithoutChangingThePreference()
    {
        var first = WhatsNewContent.Plan(true, new(), ApplicationVersion.Current);
        Assert.True(first.ShouldShow); Assert.True(first.ShouldSave);
        var next = WhatsNewContent.Plan(true, first.Settings, ApplicationVersion.Current);
        Assert.False(next.ShouldShow); Assert.False(next.ShouldSave);
        Assert.False(next.Settings.ContainsKey("whats_new")); // Missing retains the legacy true default.
    }

    [Theory]
    [InlineData("bad")]
    [InlineData("1.2")]
    [InlineData("1.2.3.4")]
    [InlineData("2.0.0-beta")]
    public void InvalidCurrentVersionCannotCorruptTheStartupMarker(string version) =>
        Assert.Throws<ArgumentException>(() => WhatsNewContent.Plan(true, new(), version));

    [Theory]
    [InlineData("")]
    [InlineData("unknown")]
    public void InvalidBuildChannelCannotCorruptTheStartupMarker(string channel) =>
        Assert.Throws<ArgumentException>(() => WhatsNewContent.Plan(true, new(), ApplicationVersion.Current, channel));

    [Fact]
    public void WrongTypedPreservedExtensionValuesDoNotCrashOrDisableTheDefaultPrompt()
    {
        var config = JsonNode.Parse("""{"last_version":42,"whats_new":[],"update_target":{},"future":true}""")!.AsObject();
        var plan = WhatsNewContent.Plan(true, config, ApplicationVersion.Current);
        Assert.True(plan.ShouldShow); Assert.True(plan.ShouldSave); Assert.Null(plan.FailedUpdateTarget);
        Assert.True(plan.Settings["future"]!.GetValue<bool>());
        Assert.Equal(42, config["last_version"]!.GetValue<int>());
    }
}
