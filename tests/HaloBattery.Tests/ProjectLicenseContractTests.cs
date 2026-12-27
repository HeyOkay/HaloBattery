using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Xml.Linq;
using HaloBattery.Settings;

namespace HaloBattery.Tests;

public sealed class ProjectLicenseContractTests
{
    private static string Repo => ProviderContractTests.FindRepository();

    [Fact]
    public void AuthorsNoticeContainsTheFullCanonicalGplWithoutAnAlternativeLicenseOffer()
    {
        byte[] canonical = File.ReadAllBytes(Path.Combine(Repo, "LICENSE"));
        Assert.Equal(35149, canonical.Length);
        Assert.Equal("3972dc9744f6499f0f9b2dbf76696f2ae7ad8af9b23dde66d6af86c9dfb36986",
            Convert.ToHexStringLower(SHA256.HashData(canonical)));
        string attributes=File.ReadAllText(Path.Combine(Repo,".gitattributes"));
        Assert.Contains("/LICENSE -text -whitespace",attributes);
        Assert.Contains("/docs/licenses/HaloBattery-legacy-MIT.txt -text -whitespace",attributes);
        string license = Encoding.UTF8.GetString(canonical).Trim();
        Assert.Contains("GNU GENERAL PUBLIC LICENSE", license);
        Assert.Contains("Version 3, 29 June 2007", license);
        Assert.Contains("17. Interpretation of Sections 15 and 16.", license);
        Assert.Contains("END OF TERMS AND CONDITIONS", license);

        // The project's license is embedded and remains available even when
        // no app-local font/artwork files exist. The dialog uses this provider.
        var notice = Assert.Single(SettingsLicenseNotices.Read(Path.Combine(Repo, "not-an-installation")),
            item => item.Title == "HaloBattery");
        Assert.True(notice.Available);
        Assert.Equal("GPL-3.0-only", notice.License);
        Assert.Equal(SettingsLinks.Project, notice.Source);
        Assert.Contains(license, notice.Text);
        Assert.EndsWith(File.ReadAllText(Path.Combine(Repo, "docs", "licenses", "HaloBattery-legacy-MIT.txt"), Encoding.UTF8).Trim(), notice.Text);
        Assert.DoesNotContain("Dual licensing:", notice.Text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("optional proprietary alternative", notice.Text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("commercial license", notice.Text, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Third-party components retain their own licenses.", notice.Text);
    }

    [Fact]
    public void ReadmeIdentifiesCurrentGplAndPreservesTheExactLegacyMitGrant()
    {
        string readme = File.ReadAllText(Path.Combine(Repo, "README.md"), Encoding.UTF8);
        Assert.Contains("GPL-3.0-only", readme);
        Assert.DoesNotContain("dual licensing", readme, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("commercial license", readme, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("MIT licensed, see", readme);

        byte[] legacy = File.ReadAllBytes(Path.Combine(Repo, "docs", "licenses", "HaloBattery-legacy-MIT.txt"));
        Assert.Equal("52705d98979fc1e7ef212a6db50c53739f15efa3b6ae53e584dc54686c4dc56b",
            Convert.ToHexStringLower(SHA256.HashData(legacy)));
    }

    [Fact]
    public void InstallerDisplaysTheCanonicalRootLicense()
    {
        string installer = Path.Combine(Repo, "installer", "HaloBattery.iss");
        string directive = Assert.Single(File.ReadAllLines(installer, Encoding.UTF8),
            line => line.StartsWith("LicenseFile=", StringComparison.Ordinal));
        string referenced = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(installer)!,
            directive["LicenseFile=".Length..].Replace('\\', Path.DirectorySeparatorChar)));
        Assert.Equal(Path.Combine(Repo, "LICENSE"), referenced);
        Assert.Contains("GNU GENERAL PUBLIC LICENSE", File.ReadAllText(referenced, Encoding.UTF8));
    }

    [Theory]
    [InlineData("signing_pipeline.ps1")]
    [InlineData("inno_signing.ps1")]
    public void SigningStagesUseTheSameInstallerIconAsInnoSetup(string script)
    {
        string contents = File.ReadAllText(Path.Combine(Repo, "scripts", script), Encoding.UTF8);
        Assert.Contains("Join-Path $repo 'assets/halo.ico'", contents);
        Assert.DoesNotContain("Join-Path $repo 'halo.ico'", contents);
    }

    [Fact]
    public void InstallerUsesTheCanonicalIconAvailableInACleanCheckout()
    {
        string installer = Path.Combine(Repo, "installer", "HaloBattery.iss");
        string directive = Assert.Single(File.ReadAllLines(installer, Encoding.UTF8),
            line => line.StartsWith("SetupIconFile=", StringComparison.Ordinal));
        string referenced = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(installer)!,
            directive["SetupIconFile=".Length..].Replace('\\', Path.DirectorySeparatorChar)));
        Assert.Equal(Path.Combine(Repo, "assets", "halo.ico"), referenced);
        Assert.Equal("30daba080fe5b5c5545886217d673062ef18ba0277342ddd02ebf0e618b8c920",
            Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(referenced))));
    }

    [Fact]
    public void ProductionAndContractAssembliesEmbedTheSameLicenseWithoutAddingPayloadFiles()
    {
        foreach (string project in new[]
        {
            Path.Combine(Repo, "ui", "HaloBattery.Settings", "HaloBattery.Settings.csproj"),
            Path.Combine(Repo, "tests", "HaloBattery.Tests", "HaloBattery.Tests.csproj")
        })
        {
            var xml = XDocument.Load(project);
            foreach (var license in new[]
            {
                (Resource: "HaloBattery.ProjectLicense", File: "LICENSE"),
                (Resource: "HaloBattery.ProjectLicenseException", File: "LICENSE-EXCEPTION.txt"),
                (Resource: "HaloBattery.LegacyMitLicense", File: "docs/licenses/HaloBattery-legacy-MIT.txt")
            })
            {
                var resource = Assert.Single(xml.Descendants("EmbeddedResource"),
                    item => (string?)item.Attribute("LogicalName") == license.Resource);
                string referenced = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(project)!,
                    ((string)resource.Attribute("Include")!).Replace('/', Path.DirectorySeparatorChar)));
                Assert.Equal(Path.Combine(Repo, license.File.Replace('/', Path.DirectorySeparatorChar)), referenced);
                Assert.Null(resource.Attribute("CopyToOutputDirectory"));
                Assert.Null(resource.Attribute("CopyToPublishDirectory"));
            }
        }
    }

    [Fact]
    public void BundledThirdPartyNoticesRetainTheAcceptedReleaseBytes()
    {
        using var manifest = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(Repo, "scripts", "release-artifact-files.json")));
        var pinned = manifest.RootElement.GetProperty("files").EnumerateArray()
            .ToDictionary(item => item.GetProperty("path").GetString()!, item => item.GetProperty("sha256").GetString()!);
        var files = new (string Source, string Published)[]
        {
            ("assets/fonts/OFL-Outfit.txt", "Assets/Fonts/OFL-Outfit.txt"),
            ("assets/fonts/OFL-Onest.txt", "Assets/Fonts/OFL-Onest.txt"),
            ("ui/HaloBattery.Settings/Assets/OriginalDayFonts/OFL.txt", "Assets/DayFonts/OFL.txt"),
            ("ui/HaloBattery.Settings/Assets/OriginalDayFonts/TRADEMARKS.md", "Assets/DayFonts/TRADEMARKS.md"),
            ("docs/licenses/lucide-1.17.0-LICENSE.txt", "Assets/Licenses/Lucide-LICENSE.txt"),
            ("docs/licenses/qlementine-icons-LICENSE.txt", "Assets/Licenses/QlementineIcons-LICENSE.txt"),
            ("docs/licenses/hidapi-LICENSE-bsd.txt", "hidapi-LICENSE-bsd.txt")
        };
        foreach (var file in files)
            Assert.Equal(pinned[file.Published], Convert.ToHexStringLower(SHA256.HashData(
                File.ReadAllBytes(Path.Combine(Repo, file.Source.Replace('/', Path.DirectorySeparatorChar))))));
    }
}
