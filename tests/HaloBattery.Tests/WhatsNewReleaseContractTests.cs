using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using HaloBattery.Core.Localization;
using HaloBattery.Core.Metadata;
using HaloBattery.Core.Updates;

namespace HaloBattery.Tests;

public sealed class WhatsNewReleaseContractTests
{
    public static IEnumerable<object[]> Languages => new Localizer().Languages.Keys.Select(code => new object[] { code });
    private static XDocument Manifest()
    {
        using var stream = typeof(WhatsNewContent).Assembly.GetManifestResourceStream(BundledWhatsNewRelease.ResourceName)!;
        return XDocument.Load(stream);
    }

    [Theory]
    [MemberData(nameof(Languages))]
    public void EveryRegisteredLocaleHasItsOwnVersionedCompleteSummary(string language)
    {
        var localizer = new Localizer();
        var payload = WhatsNewContent.Build(ApplicationVersion.Current, language);
        Assert.Equal(language, payload.Language);
        Assert.Equal(ApplicationVersion.Current, payload.Version);
        Assert.Equal(new[] { 3, 2 }, payload.Sections.Select(section => section.Items.Count));
        Assert.Equal(new[] { localizer.Translate("whatsnew.changed", language), localizer.Translate("whatsnew.fixed", language) },
            payload.Sections.Select(section => section.Heading));
        Assert.Equal(ApplicationVersion.Channel == "pre-release"
            ? "https://github.com/HeyOkay/HaloBattery/blob/pre-release/CHANGELOG.md#212---unreleased"
            : "https://github.com/HeyOkay/HaloBattery/releases/tag/v" + ApplicationVersion.Current,
            payload.NotesUri.AbsoluteUri);
        var items = payload.Sections.SelectMany(section => section.Items).ToArray();
        Assert.All(items, item =>
        {
            Assert.False(string.IsNullOrWhiteSpace(item));
            Assert.DoesNotMatch("(?i)in\\s+one\\s+process|HaloBattery-CS|\\bdraft\\b|commercial\\s+license|в\\s+одном\\s+процессе|enlarged Settings icon preview", item);
        });
        if (language != "en")
        {
            var english = WhatsNewContent.Build(ApplicationVersion.Current, "en").Sections.SelectMany(section => section.Items).ToArray();
            for (int i = 0; i < items.Length; i++) Assert.NotEqual(english[i], items[i]);
        }
        Assert.Equal(ApplicationVersion.Current, Manifest().Root!.Element("Locales")!.Elements("Locale")
            .Single(locale => (string?)locale.Attribute("code") == language).Attribute("version")!.Value);
    }

    [Fact]
    public void EmbeddedReviewPinIdentifiesTheCanonicalChangelogSection()
    {
        string repository = ProviderContractTests.FindRepository();
        var props = XDocument.Load(Path.Combine(repository, "Directory.Build.props"));
        Assert.Equal(ApplicationVersion.Current, Assert.Single(props.Descendants("HaloBatteryReleaseVersion")).Value);
        Assert.Equal(ApplicationVersion.Current, BundledWhatsNewRelease.Current.Version);
        string changelog = File.ReadAllText(Path.Combine(repository, "CHANGELOG.md")).Replace("\r\n", "\n");
        var header = Assert.Single(Regex.Matches(changelog, "(?m)^## \\[" + Regex.Escape(ApplicationVersion.Current) + "\\][^\\n]*\\n").Cast<Match>());
        string tail = changelog[(header.Index + header.Length)..];
        var end = Regex.Match(tail, "(?m)^## \\[|^\\[[^\\]]+\\]:");
        string body = (end.Success ? tail[..end.Index] : tail).Trim() + "\n";
        Assert.Equal(Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(body))).ToLowerInvariant(),
            BundledWhatsNewRelease.Current.ChangelogSectionSha256);
    }

    [Theory]
    [InlineData("version")]
    [InlineData("locale-version")]
    [InlineData("missing-locale")]
    [InlineData("missing-item")]
    [InlineData("duplicate-item")]
    [InlineData("unknown-item")]
    [InlineData("missing-heading")]
    [InlineData("stale-marker")]
    public void ActualRuntimeParserRefusesStaleOrPartialBundles(string mutation)
    {
        var document = Manifest();
        var root = document.Root!;
        var locale = root.Element("Locales")!.Elements("Locale").Last();
        var item = locale.Elements("Item").First();
        switch (mutation)
        {
            case "version": root.SetAttributeValue("version", "1.18.0"); break;
            case "locale-version": locale.SetAttributeValue("version", "1.18.0"); break;
            case "missing-locale": locale.Remove(); break;
            case "missing-item": item.Remove(); break;
            case "duplicate-item": locale.Add(new XElement(item)); break;
            case "unknown-item": item.SetAttributeValue("id", "unknown"); break;
            case "missing-heading": root.Element("Sections")!.Elements("Section").First().SetAttributeValue("headingKey", "missing"); break;
            case "stale-marker": item.Value = "The application runs in one process."; break;
        }
        Assert.Throws<InvalidDataException>(() => BundledWhatsNewRelease.Parse(document, ApplicationVersion.Current, new Localizer()));
    }

    [Theory]
    [InlineData("2.1.2", true)]
    [InlineData("2.0.0", false)]
    [InlineData("2.1.0", false)]
    [InlineData("2.1.1", false)]
    [InlineData("2.1.3", false)]
    [InlineData("2.2.0", false)]
    public async Task OrdinaryBuildGateRejectsAVersionBumpWithoutNewNotes(string version, bool success)
    {
        var start = new ProcessStartInfo("dotnet")
        {
            UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardOutput = true, RedirectStandardError = true,
            WorkingDirectory = ProviderContractTests.FindRepository()
        };
        foreach (string argument in new[] { "msbuild", "src/HaloBattery.Core/HaloBattery.Core.csproj",
            "-nologo", "-verbosity:minimal", "-target:RequireHaloBatteryWhatsNewReleaseVersion",
            "-property:HaloBatteryReleaseVersion=" + version }) start.ArgumentList.Add(argument);
        using var process = Process.Start(start)!;
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(30));
        string diagnostics = await stdout + await stderr;
        Assert.True((process.ExitCode == 0) == success, diagnostics);
        if (!success) Assert.Contains("What's new must be reviewed and versioned", diagnostics);
    }
}
