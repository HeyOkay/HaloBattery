using System.Diagnostics;
using System.Text.Json;
using System.Xml.Linq;

namespace HaloBattery.Tests;

public sealed class WhatsNewReleaseGateTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("v2.1.2")]
    [InlineData("pre-2.1.2-abcdef1-123-1")]
    public async Task CurrentReviewedReleasePassesWithCanonicalSummary(string? tag)
    {
        using var fixture = new Fixture();
        var result = await fixture.Run(tag: tag);
        Assert.True(result.ExitCode == 0, result.Diagnostics);
        using var json = JsonDocument.Parse(result.Output);
        Assert.Equal("2.1.2", json.RootElement.GetProperty("Version").GetString());
        Assert.True(json.RootElement.GetProperty("Passed").GetBoolean());
        Assert.Equal("https://github.com/HeyOkay/HaloBattery/releases/tag/v2.1.2",
            json.RootElement.GetProperty("NotesUrl").GetString());
        Assert.Equal(12, json.RootElement.GetProperty("Languages").GetArrayLength());
        Assert.Equal(2, json.RootElement.GetProperty("Sections").GetArrayLength());
        Assert.Equal(5, json.RootElement.GetProperty("ItemCount").GetInt32());
        Assert.Matches("^[0-9a-f]{64}$", json.RootElement.GetProperty("ChangelogSectionSHA256").GetString()!);
    }

    [Theory]
    [InlineData("manifest-version", "manifest version")]
    [InlineData("locale-version", "Locale")]
    [InlineData("missing-locale", "locales")]
    [InlineData("duplicate-locale", "duplicate")]
    [InlineData("unknown-locale", "Unknown")]
    [InlineData("empty-item", "Empty")]
    [InlineData("padded-item", "Whitespace")]
    [InlineData("control-item", "control character")]
    [InlineData("missing-item", "incomplete")]
    [InlineData("duplicate-item", "duplicate")]
    [InlineData("unknown-item", "Unknown")]
    [InlineData("malformed-section", "no items")]
    [InlineData("duplicate-section", "unique")]
    [InlineData("missing-heading", "heading")]
    [InlineData("non-whatsnew-heading", "heading")]
    [InlineData("heading-not-text", "heading")]
    [InlineData("stale-marker", "Stale")]
    [InlineData("hash-change", "SHA256")]
    [InlineData("duplicate-changelog", "exactly one")]
    [InlineData("future-canonical", "manifest version")]
    [InlineData("dtd", "DTD")]
    public async Task ActualValidatorRejectsMutatedReleaseInputs(string mutation, string diagnostic)
    {
        using var fixture = new Fixture();
        fixture.Mutate(mutation);
        var result = await fixture.Run();
        Assert.NotEqual(0, result.ExitCode);
        Assert.Contains(diagnostic, result.Diagnostics, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("v2.0.0", null)]
    [InlineData("v2.1.0", null)]
    [InlineData("v2.1.1", null)]
    [InlineData("v2.1.3", null)]
    [InlineData("pre-2.1.3-abcdef1-123-1", null)]
    [InlineData("pre-2.1.2-INVALID-123-1", null)]
    [InlineData(null, "2.1.3")]
    public async Task RequestedVersionAndTagsMustAgreeWithCanonical(string? tag, string? version)
    {
        using var fixture = new Fixture();
        var result = await fixture.Run(tag, version);
        Assert.NotEqual(0, result.ExitCode);
        Assert.Contains("canonical", result.Diagnostics, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("in one process")]
    [InlineData("HaloBattery-CS")]
    [InlineData("draft")]
    [InlineData("commercial license")]
    [InlineData("в одном процессе")]
    [InlineData("enlarged Settings icon preview")]
    [InlineData("увеличенное превью иконки")]
    [InlineData("drafting")]
    public async Task EveryRetiredClaimIsRejected(string marker)
    {
        using var fixture = new Fixture();
        var document = XDocument.Load(fixture.Manifest);
        document.Root!.Element("Locales")!.Elements("Locale").Last().Elements("Item").Last().Value = marker;
        document.Save(fixture.Manifest);
        var result = await fixture.Run();
        Assert.NotEqual(0, result.ExitCode);
        Assert.Contains("Stale", result.Diagnostics);
    }

    private sealed class Fixture : IDisposable
    {
        private readonly string repository = ProviderContractTests.FindRepository();
        private readonly string directory = Path.Combine(Path.GetTempPath(), "halo-whatsnew-gate-" + Guid.NewGuid().ToString("N"));
        public string Manifest => Path.Combine(directory, "src/HaloBattery.Core/Presentation/WhatsNewRelease.xml");

        public Fixture()
        {
            foreach (string relative in new[] { "Directory.Build.props", "CHANGELOG.md", "src/HaloBattery.Core/Presentation/WhatsNewRelease.xml" }
                .Concat(Directory.GetFiles(Path.Combine(repository, "src/HaloBattery.Core/Localization/Catalogs"), "*.json")
                    .Select(path => Path.GetRelativePath(repository, path))))
            {
                string destination = Path.Combine(directory, relative);
                Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
                File.Copy(Path.Combine(repository, relative), destination);
            }
        }

        public void Mutate(string mutation)
        {
            var document = XDocument.Load(Manifest);
            var root = document.Root!;
            var locales = root.Element("Locales")!;
            var locale = locales.Elements("Locale").First();
            var item = locale.Elements("Item").First();
            var section = root.Element("Sections")!.Elements("Section").First();
            switch (mutation)
            {
                case "manifest-version": root.SetAttributeValue("version", "1.18.0"); break;
                case "locale-version": locale.SetAttributeValue("version", "1.18.0"); break;
                case "missing-locale": locale.Remove(); break;
                case "duplicate-locale": locales.Add(new XElement(locale)); break;
                case "unknown-locale": locale.SetAttributeValue("code", "unregistered"); break;
                case "empty-item": item.Value = "  "; break;
                case "padded-item": item.Value = "  A valid release item"; break;
                case "control-item": item.Value = "A valid release item\nwith an unexpected line break"; break;
                case "missing-item": item.Remove(); break;
                case "duplicate-item": locale.Add(new XElement(item)); break;
                case "unknown-item": item.SetAttributeValue("id", "unknown"); break;
                case "malformed-section": section.RemoveNodes(); break;
                case "duplicate-section": root.Element("Sections")!.Add(new XElement(section)); break;
                case "missing-heading": section.SetAttributeValue("headingKey", "missing.heading"); break;
                case "non-whatsnew-heading": section.SetAttributeValue("headingKey", "settings.close"); break;
                case "heading-not-text":
                    string catalogPath = Path.Combine(directory, "src/HaloBattery.Core/Localization/Catalogs/en.json");
                    var catalog = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(catalogPath))!;
                    catalog["messages"]!["whatsnew.changed"] = 42;
                    File.WriteAllText(catalogPath, catalog.ToJsonString()); break;
                case "stale-marker": item.Value = "The draft is ready"; break;
                case "hash-change": File.WriteAllText(Path.Combine(directory, "CHANGELOG.md"),
                        File.ReadAllText(Path.Combine(directory, "CHANGELOG.md")).Replace("## [2.1.2]", "## [2.1.2]\n\nChanged after review.")); break;
                case "duplicate-changelog": File.AppendAllText(Path.Combine(directory, "CHANGELOG.md"), "\n## [2.1.2]\nDuplicate\n"); break;
                case "future-canonical":
                    string props = Path.Combine(directory, "Directory.Build.props");
                    File.WriteAllText(props, File.ReadAllText(props).Replace("<HaloBatteryReleaseVersion>2.1.2</HaloBatteryReleaseVersion>", "<HaloBatteryReleaseVersion>2.1.3</HaloBatteryReleaseVersion>")); break;
                case "dtd":
                    File.WriteAllText(Manifest, "<!DOCTYPE WhatsNewRelease [<!ENTITY x 'unsafe'>]>" + root);
                    return;
                default: throw new ArgumentOutOfRangeException(nameof(mutation));
            }
            document.Save(Manifest);
        }

        public async Task<(int ExitCode, string Output, string Diagnostics)> Run(string? tag = null, string? version = null)
        {
            string harness = Path.Combine(directory, "gate-harness.ps1");
            File.WriteAllText(harness, """
                param($Script, $RepositoryRoot, $Tag, $Version)
                $ErrorActionPreference = 'Stop'
                & $Script -RepositoryRoot $RepositoryRoot -Tag $Tag -Version $Version | ConvertTo-Json -Depth 8 -Compress
                """);
            var start = new ProcessStartInfo("pwsh")
            {
                UseShellExecute = false, CreateNoWindow = true,
                RedirectStandardOutput = true, RedirectStandardError = true
            };
            foreach (string argument in new[] { "-NoProfile", "-NonInteractive", "-File", harness,
                Path.Combine(repository, "scripts/verify_whats_new.ps1"), directory, tag ?? "", version ?? "" })
                start.ArgumentList.Add(argument);
            using var process = Process.Start(start)!;
            Task<string> stdout = process.StandardOutput.ReadToEndAsync();
            Task<string> stderr = process.StandardError.ReadToEndAsync();
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            try { await process.WaitForExitAsync(timeout.Token); }
            catch (OperationCanceledException) { process.Kill(entireProcessTree: true); throw; }
            string output = await stdout;
            return (process.ExitCode, output, output + await stderr);
        }

        public void Dispose() => Directory.Delete(directory, recursive: true);
    }
}
