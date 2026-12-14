using System.Diagnostics;
using System.Text;

namespace HaloBattery.Tests;

public sealed class ChangelogFragmentTests : IDisposable
{
    private const string History = "## [1.0.0] - 2025-01-01\n\n### Added\n\n- Original.\n\n[1.0.0]: old\n";
    private const string Candidate = "## [1.1.0] - Unreleased\n\n### Fixed\n\n- Existing fix.\n\n";
    private readonly string root = Directory.CreateTempSubdirectory("changelog-").FullName;
    private string Journal => Path.Combine(root, "CHANGELOG.md");
    private string Fragments => Path.Combine(root, "changelog.d");

    public ChangelogFragmentTests()
    {
        Directory.CreateDirectory(Fragments);
        Directory.CreateDirectory(Path.Combine(root, "tools"));
        foreach (var script in new[] { "changelog.ps1", "release_notes.ps1" })
            File.Copy(Path.Combine(ProviderContractTests.FindRepository(), "tools", script), Path.Combine(root, "tools", script));
        File.WriteAllText(Path.Combine(root, "Directory.Build.props"),
            "<Project><PropertyGroup><HaloBatteryReleaseVersion>1.1.0</HaloBatteryReleaseVersion></PropertyGroup></Project>");
        File.WriteAllText(Journal, Candidate + History);
        Add("README.md", "Instructions");
    }

    private void Add(string name, string text) => File.WriteAllText(Path.Combine(Fragments, name), text);

    [Fact]
    public async Task PreviewAndPreparationPreserveHistoryAndSortWithinSections()
    {
        Add("z-device.md", "### Added\r\n\r\n- New keyboard.\r\n  Works over USB.\r\n");
        Add("a-device.md", "### Fixed\n- Распознавание мыши.\n\n### Added\n- New mouse.\n");
        const string added = "### Added\n\n- New mouse.\n- New keyboard.\n  Works over USB.";
        const string fix = "- Распознавание мыши.";
        var preview = await Run();
        Assert.Equal($"## [Unreleased]\n\n{added}\n\n### Fixed\n\n{fix}", preview);
        Assert.Equal(Candidate + History, File.ReadAllText(Journal));
        Assert.Equal(3, Directory.GetFiles(Fragments).Length);
        Assert.Contains("Pending changelog fragments", await Run("-CheckRelease", failure: true));
        Assert.Contains("Pending changelog fragments", await Run("release", failure: true));

        await Run("-Prepare");
        string expected = $"## [1.1.0] - Unreleased\n\n{added}\n\n### Fixed\n\n- Existing fix.\n{fix}\n\n{History}";
        Assert.Equal(expected, File.ReadAllText(Journal));
        Assert.Equal("README.md", Path.GetFileName(Assert.Single(Directory.GetFiles(Fragments))));
        Assert.Empty(await Run("-CheckRelease"));
        Assert.Empty(await Run("-Prepare"));
        Assert.Equal(expected, File.ReadAllText(Journal));
    }

    [Fact]
    public async Task NewVersionKeepsCrlfAndNeverChangesDatedBody()
    {
        File.WriteAllText(Journal, ("# Journal\n\n" + History).Replace("\n", "\r\n"));
        Add("item.md", "### Security\n- Update.");
        await Run("-Prepare");
        string expected = "# Journal\n\n## [1.1.0] - Unreleased\n\n### Security\n\n- Update.\n\n" +
            History.Replace("[1.0.0]: old", "[1.1.0]: ../../compare/v1.0.0...pre-release\n[1.0.0]: old");
        Assert.Equal(expected.Replace("\n", "\r\n"), File.ReadAllText(Journal));
    }

    [Theory]
    [InlineData("bad name.md", "### Added\n- Entry.")]
    [InlineData("empty.md", "\n")]
    [InlineData("unknown.md", "### New\n- Entry.")]
    [InlineData("repeat.md", "### Fixed\n- A\n### Fixed\n- B")]
    [InlineData("extra.md", "### Fixed\n- A\n## [9.9.9]\n- B")]
    [InlineData("empty-section.md", "### Fixed\n### Added\n- A")]
    [InlineData("text.md", "### Added\nMissing bullet")]
    public async Task InvalidInputLeavesAllFilesUntouched(string name, string content)
    {
        Add("a-good.md", "### Added\n- Safe.");
        Add(name, content);
        Assert.Contains(name, await Run("-Prepare", failure: true));
        Assert.Equal(Candidate + History, File.ReadAllText(Journal));
        Assert.Equal(3, Directory.GetFiles(Fragments).Length);
    }

    [Theory]
    [InlineData("## [Unreleased]\n\n### Fixed\n- Legacy.\n\n")]
    [InlineData("## [1.1.0] - 2025-02-01\n\n### Fixed\n- Shipped.\n\n")]
    [InlineData(Candidate + Candidate)]
    public async Task RefuseAmbiguousOrPublishedTargets(string prefix)
    {
        File.WriteAllText(Journal, prefix + History);
        Add("item.md", "### Added\n- New.");
        await Run("-Prepare", failure: true);
        Assert.Equal(prefix + History, File.ReadAllText(Journal));
        Assert.True(File.Exists(Path.Combine(Fragments, "item.md")));
    }

    [Fact]
    public async Task PullRequestRequiresOneNewFragmentUnlessLabelIsPresent()
    {
        Add("existing.md", "### Added\n- Base entry.");
        await Git("init", "--quiet");
        string baseSha = await Snapshot();
        Add("existing.md", "### Fixed\n- Edited entry.");
        Add("README.md", "Updated instructions");
        await Snapshot();
        WriteEvent(baseSha, "skip-changelog-extra");
        Assert.Contains("Add exactly one", await Run("pr", failure: true));
        WriteEvent(baseSha, "skip-changelog");
        Assert.Contains("Edited entry.", await Run("pr"));
        Add("broken.md", "Not a valid fragment.");
        Assert.Contains("broken.md", await Run("pr", failure: true));
        File.Delete(Path.Combine(Fragments, "broken.md"));
        WriteEvent(baseSha);
        Assert.Contains("Add exactly one", await Run("pr", failure: true));
        Add("new.md", "### Added\n- New entry.");
        await Snapshot();
        Assert.Contains("New entry.", await Run("pr"));
        Add("another.md", "### Changed\n- Second fragment.");
        await Snapshot();
        Assert.Contains("Add exactly one", await Run("pr", failure: true));
    }

    [Fact]
    public async Task SyntheticMergeUsesItsActualBaseWhenEventIsStale()
    {
        await Git("init", "--quiet", "-b", "target");
        string stale = await Snapshot();
        await Git("switch", "-c", "topic");
        Add("topic.md", "### Added\n- From the contributor.");
        string head = await Snapshot();
        await Git("switch", "target");
        Add("concurrent.md", "### Fixed\n- Already on the target branch.");
        await Snapshot();
        await Git("merge", "--no-ff", "--quiet", "-m", "Synthetic merge", "topic");
        WriteEvent(stale, fork: true, headSha: head);
        Assert.Contains("From the contributor.", await Run("pr"));
        WriteEvent(new string('f', 40), fork: true, headSha: head);
        Assert.Contains("From the contributor.", await Run("pr"));
        WriteEvent(stale, fork: true, headSha: await Git("rev-parse", "HEAD"));
        Assert.Contains("Add exactly one", await Run("pr", failure: true));
    }

    [Fact]
    public async Task OnlySameRepositoryPromotionUsesReleaseGateEvenWithSkipLabel()
    {
        string sha = new('a', 40);
        WriteEvent(sha, "skip-changelog", promotion: true);
        Assert.Empty(await Run("pr"));
        Add("pending.md", "### Added\n- Pending.");
        Assert.Contains("Pending changelog fragments", await Run("pr", failure: true));
        WriteEvent(sha, promotion: true, fork: true);
        Assert.Contains("Cannot compare changelog", await Run("pr", failure: true));
    }

    [Fact]
    public void RequiredJobChecksPullRequestAndLabelChangesBeforeBuilding()
    {
        string workflow = File.ReadAllText(Path.Combine(ProviderContractTests.FindRepository(), ".github", "workflows", "tests.yml"));
        Assert.Contains("types: [opened, synchronize, reopened, labeled, unlabeled]", workflow);
        Assert.Contains("fetch-depth: 2", workflow);
        Assert.Contains("$options.PullRequestEvent = $env:GITHUB_EVENT_PATH", workflow);
        Assert.Contains("./tools/changelog.ps1 @options", workflow);
        Assert.True(workflow.IndexOf("./tools/changelog.ps1", StringComparison.Ordinal) <
                    workflow.IndexOf("dotnet build", StringComparison.Ordinal));
    }

    private void WriteEvent(string sha, string? label = null, bool promotion = false, bool fork = false, string? headSha = null)
    {
        var pull_request = new
        {
            @base = new { sha, @ref = promotion ? "main" : "pre-release", repo = new { id = 1 } },
            head = new { sha = headSha, @ref = promotion ? "pre-release" : "feat/device", repo = new { id = fork ? 2 : 1 } },
            labels = label == null ? [] : new[] { new { name = label } }
        };
        File.WriteAllText(Path.Combine(root, "event.json"), System.Text.Json.JsonSerializer.Serialize(new { pull_request }));
    }

    private async Task<string> Snapshot()
    {
        await Git("add", "--force", "--", "changelog.d");
        await Git("commit", "--quiet", "-m", "Fixture");
        return await Git("rev-parse", "HEAD");
    }

    private async Task<string> Git(params string[] args)
    {
        var start = new ProcessStartInfo("git")
        {
            WorkingDirectory = root, UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardOutput = true, RedirectStandardError = true,
            ArgumentList = { "-c", "user.name=Fixture", "-c", "user.email=fixture@example.invalid",
                "-c", "commit.gpgSign=false", "-c", "core.hooksPath=disabled-hooks" }
        };
        foreach (string arg in args) start.ArgumentList.Add(arg);
        using var git = Process.Start(start)!;
        var output = git.StandardOutput.ReadToEndAsync();
        var error = git.StandardError.ReadToEndAsync();
        await git.WaitForExitAsync();
        Assert.True(git.ExitCode == 0, await error);
        return (await output).Trim();
    }

    private async Task<string> Run(string? mode = null, bool failure = false)
    {
        // A redirected pwsh process can inherit the Windows OEM code page.
        // Set the encoder in the child as well as the decoder in the test.
        string harness = Path.Combine(root, "capture.ps1");
        File.WriteAllText(harness, """
            param($Tool, $Mode)
            $ErrorActionPreference = 'Stop'
            [Console]::OutputEncoding = [Text.UTF8Encoding]::new($false)
            $options = @{}
            if ($Mode -eq 'release') { $options.Version = '1.1.0' }
            elseif ($Mode -eq 'pr') { $options.PullRequestEvent = Join-Path $PSScriptRoot 'event.json' }
            elseif ($Mode) { $options[$Mode] = $true }
            & $Tool @options
            """);
        var start = new ProcessStartInfo("pwsh")
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8,
            ArgumentList = { "-NoProfile", "-NonInteractive", "-File", harness,
                Path.Combine(root, "tools", mode == "release" ? "release_notes.ps1" : "changelog.ps1") }
        };
        if (mode != null) start.ArgumentList.Add(mode.TrimStart('-'));
        using var process = Process.Start(start)!;
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        await process.WaitForExitAsync(timeout.Token);
        string output = (await stdout + await stderr).Replace("\r\n", "\n").Trim();
        Assert.True((process.ExitCode != 0) == failure, output);
        return output;
    }

    public void Dispose()
    {
        // Git objects are read-only on Windows.
        string objects = Path.Combine(root, ".git", "objects");
        if (Directory.Exists(objects))
            foreach (string file in Directory.EnumerateFiles(objects, "*", SearchOption.AllDirectories))
                File.SetAttributes(file, FileAttributes.Normal);
        Directory.Delete(root, recursive: true);
    }
}
