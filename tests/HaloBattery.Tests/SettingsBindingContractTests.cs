using System.Text.Json.Nodes;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Localization;
using HaloBattery.Core.Presentation;
using HaloBattery.Settings;

namespace HaloBattery.Tests;

public sealed class SettingsBindingContractTests
{
    [Theory]
    [InlineData("\n")]
    [InlineData("\r\n")]
    public void LicenseBlocksPreserveLinesAndBlankParagraphs(string newline)
    {
        string document = string.Join(newline, Enumerable.Range(0, 900).Select(i =>
            i % 9 == 0 ? "" : $"Строка {i} - 許可 🖱")) + newline;
        var blocks = SettingsLicenseNotices.DisplayBlocks(document);
        Assert.True(blocks.Length > 2);
        Assert.Equal(document, string.Join(newline, blocks));
        Assert.All(blocks, block => Assert.InRange(block.Length, 1, 2100));
    }

    [Fact]
    public void LicenseBlockDoesNotSplitLongLinesOrDiscardTrailingText()
    {
        string line = new string('a', 4500);
        Assert.Equal(new[] { line }, SettingsLicenseNotices.DisplayBlocks(line));
        Assert.Equal(new[] { line, "last" }, SettingsLicenseNotices.DisplayBlocks(line + "\nlast"));
        Assert.Equal(new[] { "short" }, SettingsLicenseNotices.DisplayBlocks("short"));
    }

    [Theory]
    [InlineData("en", "Automatic", "Mouse")]
    [InlineData("ru", "Автоматически", "Мышь")]
    public void FullPictogramChoicesKeepAutomaticAndLocalizedLabels(string language, string automatic, string mouse)
    {
        var choices = SettingsParityCatalog.Pictograms(new Localizer(), language);
        Assert.Equal(new[] { "", "mouse", "keyboard", "microphone", "speaker", "webcam", "health", "smart_home", "watch", "display", "tracker", "phone", "headset", "gamepad", "bluetooth" }, choices.Select(c => c.Value));
        Assert.Equal(automatic, choices[0].Label);
        Assert.Equal(mouse, choices[1].Label);
        Assert.DoesNotContain(choices, choice => Equals(choice.Value, "none"));
        Assert.All(choices, choice => Assert.False(string.IsNullOrWhiteSpace(choice.Label)));
    }

    [Theory]
    [InlineData("en")]
    [InlineData("ru")]
    public void SavedCustomChoicesRemainSelectableAndDisabledFamilyHasOneRow(string language)
    {
        var loc = new Localizer();
        Assert.Contains(SettingsParityCatalog.Intervals(loc, language, 47), c => Equals(c.Value, 47));
        Assert.Contains(SettingsParityCatalog.Thresholds(loc, language, 42), c => Equals(c.Value, 42));
        Assert.Equal(loc.Translate("choice.off", language), SettingsParityCatalog.Thresholds(loc, language, 0).Single(c => Equals(c.Value, 0)).Label);
        Assert.Contains(SettingsParityCatalog.IconThemes(loc, language, "topbar"), c => Equals(c.Value, "topbar"));
        var families = SettingsParityCatalog.Families(loc, language, ["jbl", "lamzu"]);
        Assert.Equal(140, families.Count); // +1: eweadn_x87 (#816), +1: powercolor_am10 (#792), +1: gs3104t (#784), +1: epos (#854), +1: perixx (#866)
        Assert.False(families.Single(f => f.Name == "jbl").Enabled);
        Assert.False(families.Single(f => f.Name == "lamzu").Enabled);
        Assert.DoesNotContain(families, f => f.Name is "bluetooth" or "lamzu_sw" or "endgame_4k");
    }

    [Fact]
    public void AutomaticRemainsAnEmptySavedChoiceWhilePlayStationGetsControllerControls()
    {
        var device = new DeviceStatus("ps", "DualSense Wireless Controller", 67, Source: "playstation");
        var prefs = SettingsDevicePreferences.Read(new JsonObject(), device);
        Assert.Equal("", prefs.Pictogram);
        Assert.True(prefs.Controller);
        Assert.Equal("default", prefs.Brand);
        Assert.False(prefs.BrandColor);
    }

    [Theory]
    [InlineData("gamepad", "mouse", false)]
    [InlineData("mouse", "gamepad", true)]
    [InlineData("mouse", "dualshock", true)]
    [InlineData("mouse", "dualsense", true)]
    public void ControllerEligibilityFollowsEffectivePictogram(string kind, string saved, bool expected)
    {
        var config = new JsonObject
        {
            ["icons"] = new JsonObject { ["device"] = saved },
            ["controller_brands"] = new JsonObject { ["device"] = "playstation" },
            ["controller_colors"] = new JsonObject { ["device"] = true }
        };
        var prefs = SettingsDevicePreferences.Read(config, new("device", "Device", 50, Kind: kind));
        Assert.Equal(expected, prefs.Controller);
        Assert.Equal(expected ? "playstation" : "default", prefs.Brand);
        Assert.Equal(expected, prefs.BrandColor);
    }

    [Theory]
    [InlineData(-1, null)]
    [InlineData(0, 0)]
    [InlineData(100, 100)]
    [InlineData(101, null)]
    public void PerDeviceThresholdUsesNullAsDefaultAndKeepsZero(int stored, int? expected)
    {
        var prefs = SettingsDevicePreferences.Read(new JsonObject { ["lows"] = new JsonObject { ["d"] = stored } }, new("d", "Device", 50));
        Assert.Equal(expected, prefs.LowOverride);
    }

    [Fact]
    public void InvalidPersistedMapsNeverBecomeRawChoicesOrTruthinessFlags()
    {
        var config = new JsonObject
        {
            ["names"] = new JsonObject { ["d"] = " " },
            ["icons"] = new JsonObject { ["d"] = "none" },
            ["controller_brands"] = new JsonObject { ["d"] = 42 },
            ["controller_colors"] = new JsonObject { ["d"] = "true" },
            ["lows"] = new JsonObject { ["d"] = "20" },
            ["hidden"] = new JsonObject { ["d"] = false }
        };
        var prefs = SettingsDevicePreferences.Read(config, new("d", "Device", 50, Kind: "gamepad"));
        Assert.Equal("Device", prefs.Name);
        Assert.Equal("", prefs.Pictogram);
        Assert.Equal("default", prefs.Brand);
        Assert.False(prefs.BrandColor);
        Assert.Null(prefs.LowOverride);
        Assert.True(prefs.Hidden); // Python hidden admission is membership, not truthiness.
    }

    [Fact]
    public void BuiltinSelectionSupersedesAcceptedCatalogWriteWithoutChangingAnotherDevice()
    {
        var revisions = new SettingsSelectionRevisions();
        long apply = revisions.Advance("mouse");
        long other = revisions.Advance("keyboard");
        Assert.True(revisions.IsCurrent("mouse", apply));
        long builtin = revisions.Advance("mouse");
        Assert.False(revisions.IsCurrent("mouse", apply));
        Assert.True(revisions.IsCurrent("mouse", builtin));
        Assert.True(revisions.IsCurrent("keyboard", other));
        Assert.False(revisions.IsCurrent("mouse", 0));
    }

    [Theory]
    [InlineData("openWebsite", "https://halobattery.app/")]
    [InlineData("openDiscord", "https://discord.gg/K796KR9xtk")]
    [InlineData("openProject", "https://github.com/HeyOkay/HaloBattery")]
    [InlineData("openIssue", "https://github.com/HeyOkay/HaloBattery/issues/new/choose")]
    [InlineData("openKofi", "https://ko-fi.com/halobattery")]
    public void ActualLinkDispatcherUsesSourceCanonicalTargets(string command, string expected)
        => Assert.Equal(expected, SettingsLinks.ForCommand(command).AbsoluteUri);

    [Fact]
    public void ArbitraryLinkCommandIsRejected() => Assert.Throws<ArgumentException>(() => SettingsLinks.ForCommand("file:///private"));

    [Fact]
    public void AuthorsDialogReadsEveryBundledFontAndArtworkNotice()
    {
        string path = Path.Combine(Path.GetTempPath(), "HaloBattery-binding-licenses-" + Guid.NewGuid().ToString("N"));
        try
        {
            string[] files = ["Assets/Fonts/OFL-Outfit.txt", "Assets/Fonts/OFL-Onest.txt", "Assets/DayFonts/OFL.txt", "Assets/DayFonts/TRADEMARKS.md", "Assets/Licenses/Lucide-LICENSE.txt", "Assets/Licenses/QlementineIcons-LICENSE.txt",
                "Assets/Licenses/WindowsAppSDK-LICENSE.txt", "Assets/Licenses/WindowsAppSDK-NOTICE.txt", "Assets/Licenses/WindowsAppSDK-WinUI-NOTICE.txt",
                "Assets/Licenses/WebView2-LICENSE.txt", "Assets/Licenses/WebView2-NOTICE.txt",
                "Assets/Licenses/DotNet-LICENSE.txt", "Assets/Licenses/DotNet-THIRD-PARTY-NOTICES.txt"];
            foreach (string file in files)
            {
                string target = Path.Combine(path, file.Replace('/', Path.DirectorySeparatorChar));
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                File.WriteAllText(target, "Full notice sentinel " + file, System.Text.Encoding.UTF8);
            }
            var notices = SettingsLicenseNotices.Read(path);
            Assert.Equal(10, notices.Count);
            Assert.All(notices, n => Assert.True(n.Available));
            Assert.Contains("TRADEMARKS.md", notices.Single(n => n.Title == "Google Sans").Text);
            Assert.Contains("Lucide-LICENSE.txt", notices.Single(n => n.Title == "Lucide").Text);
            Assert.Contains(notices, n => n.Title.StartsWith("Qlementine", StringComparison.Ordinal) && n.Text.Length > 0);
            Assert.Contains("WindowsAppSDK-WinUI-NOTICE.txt", notices.Single(n => n.Title == "Microsoft Windows App SDK").Text);
            Assert.Contains("WebView2-NOTICE.txt", notices.Single(n => n.Title == "Microsoft WebView2").Text);
            Assert.Contains("DotNet-THIRD-PARTY-NOTICES.txt", notices.Single(n => n.Title == "Microsoft .NET runtime").Text);
        }
        finally { if (Directory.Exists(path)) Directory.Delete(path, true); }
    }

    [Fact]
    public void MissingNoticeIsExplicitlyUnavailableInsteadOfClaimingCompleteLicensing()
    {
        string path = Path.Combine(Path.GetTempPath(), "HaloBattery-binding-licenses-" + Guid.NewGuid().ToString("N"));
        var notices = SettingsLicenseNotices.Read(path);
        Assert.True(notices.Single(n => n.Title == "HaloBattery").Available);
        Assert.False(notices.Single(n => n.Title == "Google Sans").Available);
        Assert.False(notices.Single(n => n.Title == "Lucide").Available);
        Assert.False(notices.Single(n => n.Title == "Microsoft Windows App SDK").Available);
        Assert.False(notices.Single(n => n.Title == "Microsoft WebView2").Available);
        Assert.False(notices.Single(n => n.Title == "Microsoft .NET runtime").Available);
        Assert.True(notices.Single(n => n.Title == "Segoe UI Variable").Available);
    }
    [Theory]
    [InlineData("en")]
    [InlineData("ru")]
    public void UpdateStatusRendersVersionAndErrorsRatherThanRawStateIds(string language)
    {
        var loc = new Localizer();
        Assert.Contains("2.0.0", SettingsUpdatePresentation.Message(loc, language, "current", "2.0.0", "", ""));
        Assert.Contains("network sentinel", SettingsUpdatePresentation.Message(loc, language, "error", "2.0.0", "", "network sentinel"));
        Assert.Contains("2.1.0", SettingsUpdatePresentation.Message(loc, language, "downloading", "2.0.0", "2.1.0", ""));
        Assert.NotEqual("checking", SettingsUpdatePresentation.Message(loc, language, "checking", "2.0.0", "", ""));
        Assert.NotEqual("installing", SettingsUpdatePresentation.Message(loc, language, "installing", "2.0.0", "2.1.0", ""));
        Assert.Empty(SettingsUpdatePresentation.Message(loc, language, "idle", "2.0.0", "", ""));
    }

}
