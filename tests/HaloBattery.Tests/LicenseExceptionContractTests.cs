using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using HaloBattery.Settings;

namespace HaloBattery.Tests;

public sealed class LicenseExceptionContractTests
{
    private static string Repo => ProviderContractTests.FindRepository();
    private static string SourcePath(string relative) => Path.Combine(Repo, relative.Replace('/', Path.DirectorySeparatorChar));
    private static string Hash(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));
    private static JsonDocument Provenance() => JsonDocument.Parse(File.ReadAllBytes(SourcePath(
        "tests/HaloBattery.Tests/Fixtures/microsoft-license-provenance.json")));
    private static string Permission => Regex.Replace(File.ReadAllText(SourcePath("LICENSE-EXCEPTION.txt")), @"\s+", " ");

    [Fact]
    public void SectionSevenPermissionCoversOnlyNamedComponentsAndGrantorsRights()
    {
        string text = Permission;
        Assert.Contains("Additional Permission under GNU GPL version 3 section 7", text);
        Assert.Contains("HaloBattery version 2.0.0 and subsequent versions", text);
        Assert.Contains("rights that the Grantor owns or is authorized to license", text);
        Assert.Contains("Svg.Custom, including its use through Svg.Skia", text);
        Assert.Contains("Microsoft Public License (MS-PL)", text);
        Assert.Contains("Microsoft Windows App SDK", text);
        Assert.Contains("Microsoft WebView2", text);
        Assert.Contains("static linking, dynamic linking and ahead-of-time compilation, including NativeAOT", text);
        Assert.Contains("convey the resulting work", text);
        Assert.Contains("This list does not extend to other dependencies", text);
    }

    [Fact]
    public void PermissionPreservesThirdPartyTermsAndGplCorrespondingSource()
    {
        string text = Permission;
        Assert.Contains("does not relicense any Covered Component", text);
        Assert.Contains("comply with the applicable third-party permissions", text);
        Assert.Contains("redistribution and end-user requirements", text);
        Assert.Contains("does not waive the obligation to provide its Corresponding Source", text);
        Assert.Contains("GPL-covered material whose copyright holders have not granted", text);
        Assert.Contains("does not revoke or limit rights previously granted under the MIT license", text);
    }

    [Fact]
    public void RecipientCanRemovePermissionWithoutAComponentRemovalCondition()
    {
        string text = Permission;
        Assert.Contains("you may remove this additional permission from that copy or any part of it", text);
        Assert.Contains("That choice is not limited to modified versions that no longer use the Covered Components", text);
        Assert.Contains("You are not required to extend this permission to material you add", text);
        Assert.Contains("Removing this permission does not itself grant permission to convey a combination", text);
    }

    [Fact]
    public void FullExceptionIsEmbeddedAvailableWithoutInstallationAndPackagedAsAnExactFile()
    {
        using var fixture = Provenance();
        var exception = fixture.RootElement.GetProperty("exception");
        byte[] bytes = File.ReadAllBytes(SourcePath("LICENSE-EXCEPTION.txt"));
        Assert.Equal(exception.GetProperty("bytes").GetInt64(), bytes.LongLength);
        Assert.Equal("f51477123ae00b4cdcd98fa8344db5f78febb41bad9f84a67489455feb85afc7", Hash(bytes));
        Assert.Equal(Hash(bytes), exception.GetProperty("sha256").GetString());
        var notice = Assert.Single(SettingsLicenseNotices.Read(SourcePath("nonexistent-license-installation")), n => n.Title == "HaloBattery");
        Assert.True(notice.Available);
        Assert.Contains(Encoding.UTF8.GetString(bytes).Trim(), notice.Text);
        foreach (string project in new[] { "ui/HaloBattery.Settings/HaloBattery.Settings.csproj", "tests/HaloBattery.Tests/HaloBattery.Tests.csproj" })
            Assert.Single(XDocument.Load(SourcePath(project)).Descendants("EmbeddedResource"),
                e => (string?)e.Attribute("LogicalName") == "HaloBattery.ProjectLicenseException");
        var projectXml = XDocument.Load(SourcePath("ui/HaloBattery.Settings/HaloBattery.Settings.csproj"));
        var content = Assert.Single(projectXml.Descendants("None"),
            e => (string?)e.Attribute("Include") == "../../LICENSE-EXCEPTION.txt");
        Assert.Equal("LICENSE-EXCEPTION.txt", (string?)content.Attribute("Link"));
        Assert.Equal("PreserveNewest", (string?)content.Attribute("CopyToOutputDirectory"));
        Assert.Equal("PreserveNewest", (string?)content.Attribute("CopyToPublishDirectory"));
        var vendorCopies = Assert.Single(projectXml.Descendants("None"),
            e => ((string?)e.Attribute("Include"))?.Contains("../../docs/licenses/WindowsAppSDK-*.txt", StringComparison.Ordinal) == true);
        Assert.Equal("PreserveNewest", (string?)vendorCopies.Attribute("CopyToPublishDirectory"));
        Assert.DoesNotContain(projectXml.Descendants("Content"), e =>
            ((string?)e.Attribute("Include"))?.Contains("LICENSE-EXCEPTION", StringComparison.Ordinal) == true ||
            ((string?)e.Attribute("Include"))?.Contains("WindowsAppSDK-*.txt", StringComparison.Ordinal) == true);
    }

    [Fact]
    public void AllSevenVendorTextsKeepTheirCachedPackageBytesAndScopes()
    {
        using var fixture = Provenance();
        var notices = fixture.RootElement.GetProperty("notices").EnumerateArray().ToArray();
        Assert.Equal(7, notices.Length);
        foreach (var notice in notices)
        {
            byte[] bytes = File.ReadAllBytes(SourcePath(notice.GetProperty("source").GetString()!));
            Assert.Equal(notice.GetProperty("bytes").GetInt64(), bytes.LongLength);
            Assert.Equal(notice.GetProperty("sha256").GetString(), Hash(bytes));
        }
        Assert.Equal(5, fixture.RootElement.GetProperty("sharedAppSdkLicensePackages").GetArrayLength());
        Assert.Contains("MICROSOFT SOFTWARE LICENSE TERMS", File.ReadAllText(SourcePath("docs/licenses/WindowsAppSDK-LICENSE.txt")));
        Assert.Contains("Redistribution and use in source and binary forms", File.ReadAllText(SourcePath("docs/licenses/WebView2-LICENSE.txt")));
        Assert.Contains("The MIT License (MIT)", File.ReadAllText(SourcePath("docs/licenses/DotNet-LICENSE.txt")));
    }

    [Fact]
    public void NewManifestPreservesAll472PreviousPinsAndAddsExactlyEightLicenseFiles()
    {
        using var fixture = Provenance();
        using var manifest = JsonDocument.Parse(File.ReadAllBytes(SourcePath("scripts/release-artifact-files.json")));
        var entries = manifest.RootElement.GetProperty("files").EnumerateArray().ToArray();
        Assert.Equal(480, entries.Length);
        Assert.Equal(480, entries.Select(e => e.GetProperty("path").GetString()).Distinct(StringComparer.Ordinal).Count());
        var additions = fixture.RootElement.GetProperty("notices").EnumerateArray().ToDictionary(
            n => n.GetProperty("published").GetString()!, n => (Bytes: n.GetProperty("bytes").GetInt64(), Sha: n.GetProperty("sha256").GetString()!));
        var exception = fixture.RootElement.GetProperty("exception");
        additions.Add(exception.GetProperty("path").GetString()!, (exception.GetProperty("bytes").GetInt64(), exception.GetProperty("sha256").GetString()!));
        Assert.Equal(8, additions.Count);
        foreach (var (path, expected) in additions)
        {
            var actual = Assert.Single(entries, e => e.GetProperty("path").GetString() == path);
            Assert.Equal(expected.Bytes, actual.GetProperty("bytes").GetInt64());
            Assert.Equal(expected.Sha, actual.GetProperty("sha256").GetString());
        }
        var original = entries.Where(e => !additions.ContainsKey(e.GetProperty("path").GetString()!))
            .OrderBy(e => e.GetProperty("path").GetString(), StringComparer.Ordinal).ToArray();
        Assert.Equal(472, original.Length);
        string projection = string.Join("\n", original.Select(e => $"{e.GetProperty("path").GetString()}\t{e.GetProperty("bytes").GetInt64()}\t{e.GetProperty("sha256").GetString()!.ToLowerInvariant()}")) + "\n";
        // Baseline re-pinned for the rebuilt hidapi.dll (per-thread global error); every other entry is unchanged.
        Assert.Equal("216eaeda1b7aad425b15fac12305c1ea7bb3a955c1922949f68f24c5e5c2f783", Hash(Encoding.UTF8.GetBytes(projection)));
        Assert.Equal(Hash(Encoding.UTF8.GetBytes(projection)), fixture.RootElement.GetProperty("baselineEntriesSHA256").GetString());
    }

    [Fact]
    public void DialogIncludesEachVendorFullTextAndDistinguishesUnavailableFiles()
    {
        string path = Path.Combine(Path.GetTempPath(), "HaloBattery-vendor-notices-" + Guid.NewGuid().ToString("N"));
        try
        {
            using var fixture = Provenance();
            foreach (var notice in fixture.RootElement.GetProperty("notices").EnumerateArray())
            {
                string destination = Path.Combine(path, notice.GetProperty("published").GetString()!.Replace('/', Path.DirectorySeparatorChar));
                Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
                File.Copy(SourcePath(notice.GetProperty("source").GetString()!), destination);
            }
            var notices = SettingsLicenseNotices.Read(path);
            foreach (var (title, files) in new[]
            {
                ("Microsoft Windows App SDK", new[] { "WindowsAppSDK-LICENSE.txt", "WindowsAppSDK-NOTICE.txt", "WindowsAppSDK-WinUI-NOTICE.txt" }),
                ("Microsoft WebView2", new[] { "WebView2-LICENSE.txt", "WebView2-NOTICE.txt" }),
                ("Microsoft .NET runtime", new[] { "DotNet-LICENSE.txt", "DotNet-THIRD-PARTY-NOTICES.txt" })
            })
            {
                var notice = Assert.Single(notices, n => n.Title == title);
                Assert.True(notice.Available);
                foreach (string file in files)
                    Assert.Contains(File.ReadAllText(SourcePath("docs/licenses/" + file)).Trim(), notice.Text);
            }
            File.Delete(Path.Combine(path, "Assets", "Licenses", "WindowsAppSDK-WinUI-NOTICE.txt"));
            Assert.False(SettingsLicenseNotices.Read(path).Single(n => n.Title == "Microsoft Windows App SDK").Available);
        }
        finally { if (Directory.Exists(path)) Directory.Delete(path, true); }
    }

    [Fact]
    public void LicenseDocsAndWindowsCheckoutKeepTheAdditionalPermissionAndVendorBytes()
    {
        foreach (string path in new[] { "README.md", "README.zh-CN.md", "CHANGELOG.md" })
            Assert.Contains("LICENSE-EXCEPTION.txt", File.ReadAllText(SourcePath(path)));
        string attributes = File.ReadAllText(SourcePath(".gitattributes"));
        foreach (string rule in new[] { "/LICENSE-EXCEPTION.txt", "/docs/licenses/WindowsAppSDK-*.txt", "/docs/licenses/WebView2-*.txt", "/docs/licenses/DotNet-*.txt" })
            Assert.Contains(rule + " -text -whitespace", attributes);
    }
}
