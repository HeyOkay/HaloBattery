using System.Text.RegularExpressions;

namespace HaloBattery.Tests;

public sealed class UnsignedReleaseWorkflowContractTests
{
    private static string Workflow => File.ReadAllText(Path.Combine(ProviderContractTests.FindRepository(),
        ".github", "workflows", "unsigned-release.yml")).Replace("\r\n", "\n");

    [Fact]
    public void UnsignedConsentIsManualAndPrecedesCheckoutSetupAndAnyBuild()
    {
        string text = Workflow;
        string triggers = text.Split("\non:\n")[1].Split("\npermissions:\n")[0];
        Assert.Contains("  workflow_dispatch:\n", triggers);
        Assert.DoesNotMatch("(?m)^  (push|pull_request|schedule|release|workflow_run):", triggers);
        Assert.Contains("CONFIRM_UNSIGNED: ${{ inputs.confirm_unsigned }}", text);
        Assert.Contains("$env:CONFIRM_UNSIGNED -cne 'UNSIGNED-RELEASE'", text);
        Assert.True(text.IndexOf("$env:CONFIRM_UNSIGNED -cne", StringComparison.Ordinal) <
            text.IndexOf("uses: actions/checkout@", StringComparison.Ordinal));
        Assert.Contains("$env:RELEASE_TAG -cne \"v$version\"", text);
        Assert.Contains("$versions[0].InnerText -cne '2.1.1'", text);
        Assert.Contains("$source -cne $env:GITHUB_SHA", text);
        foreach (var (input, expected) in new[] { ("draft", "true"), ("enable_attestation", "true"), ("prerelease", "false") })
        {
            Match section = Regex.Match(triggers, $"(?ms)^      {input}:\\n(?<body>.*?)(?=^      [a-z_]+:|\\z)");
            Assert.True(section.Success, $"Missing manual input: {input}");
            Assert.Contains($"        default: {expected}", section.Groups["body"].Value);
        }
    }

    [Fact]
    public void PrivilegedPublisherHasNoCheckoutBuildOrDownloadedCodeExecution()
    {
        string text = Workflow;
        string build = text.Split("\n  build:\n")[1].Split("\n  publish:\n")[0];
        string publish = text.Split("\n  publish:\n")[1];
        Assert.Contains("runs-on: windows-latest", build);
        Assert.DoesNotContain("contents: write", build);
        Assert.DoesNotContain("id-token:", build);
        Assert.DoesNotContain("attestations:", build);
        Assert.Contains("runs-on: ubuntu-latest", publish);
        Assert.Contains("contents: write", publish);
        Assert.Contains("id-token: write", publish);
        Assert.Contains("attestations: write", publish);
        Assert.DoesNotContain("actions/checkout", publish);
        Assert.DoesNotContain("dotnet ", publish);
        Assert.DoesNotContain("./scripts/", publish);
        Assert.DoesNotContain("npm ", publish);
        Assert.Contains("artifact-ids: ${{ needs.build.outputs.release-artifact }}", publish);
        Assert.DoesNotContain("HeyOkay/HaloBattery", text);
        Assert.Contains("TARGET_REPOSITORY: ${{ github.repository }}", publish);
        Assert.Contains("[[ \"$TARGET_REPOSITORY\" == \"$GITHUB_REPOSITORY\" ]]", publish);
        // Expression interpolation belongs in environment data, never shell text.
        foreach (Match block in Regex.Matches(text, "(?m)^        run: \\|\\n(?<body>(?:          .*\\n|\\n)+)"))
            Assert.DoesNotContain("${{", block.Groups["body"].Value);
        foreach (Match action in Regex.Matches(text, "(?m)^        uses: ([^\\s]+)"))
            Assert.Matches("^[^@]+@[0-9a-f]{40}$", action.Groups[1].Value);
    }

    [Fact]
    public void CandidateMustPassStableFullSuiteAndStockNativePayloadAcceptance()
    {
        string text = Workflow;
        Assert.Contains("dotnet-version: '10.0.404'", text);
        Assert.Contains("--no-restore -warnaserror -p:HaloBatteryReleaseChannel=stable", text);
        Assert.Contains("dotnet test HaloBattery.sln --no-build --configuration Release --settings tests/native-accounting.runsettings", text);
        Assert.DoesNotContain("--filter", text);
        Assert.Contains("./scripts/build_release.ps1 -Channel stable -PublishOnly", text);
        Assert.Contains("-PackagesDirectory $env:NUGET_PACKAGES", text);
        Assert.Contains("./scripts/verify_release_artifact.ps1 -PublishDirectory $publish -BuildRoot $intermediate", text);
        Assert.Contains("$verified.FileCount -ne 482", text);
        Assert.Contains("$verified.ToastGlass.PE.ClrRva -ne 0", text);
        Assert.Contains("$verified.PinnedDependencyResourceFiles -ne 480", text);
        Assert.Contains("$verified.ExecutableCount -ne 1", text);
        Assert.Contains("$verified.Exe.PE.ClrRva -ne 0", text);
        Assert.Contains("$verified.Exe.PE.ClrSize -ne 0", text);
        Assert.Contains("6D537BC7BFE05AA947177A036309D9C00FA6AB57C28284F9C539F27982B4D627", text);
        Assert.Contains("'checked project.assets.json'", text);
        Assert.Contains("./scripts/package_release.ps1", text);
        Assert.Contains("-CompilerPath $env:ISCC -RequireInstaller", text);
        Assert.Contains("./tools/release_notes.ps1", text);
        Assert.Contains("Unsigned release - awaiting SignPath Foundation production signing.", text);
    }

    [Fact]
    public void PublicationRejectsUnexpectedPathsAlteredAssetsAndExistingReleases()
    {
        string publish = Workflow.Split("\n  publish:\n")[1];
        Assert.Contains("[[ -f \"$file\" && ! -L \"$file\" ]]", publish);
        Assert.Contains("-maxdepth 1 | wc -l)\" -eq 4", publish);
        Assert.Contains("cmp --silent \"$expected\" \"$actual\"", publish);
        Assert.Contains("$SOURCE_SHA\" == \"$GITHUB_SHA", publish);
        Assert.Contains("Refusing to modify an existing release or draft", publish);
        Assert.Contains("git/matching-refs/tags/$RELEASE_TAG", publish);
        Assert.Contains("commits/$RELEASE_TAG\" --jq '.sha')\" == \"$SOURCE_SHA", publish);
        Assert.Contains("[[ \"$uploaded\" == \"$expected\" ]]", publish);
        Assert.Contains("-F draft=true -F \"prerelease=$PRERELEASE\"", publish);
        Assert.Contains("if [[ \"$KEEP_DRAFT\" == false ]]", publish);
        Assert.Contains("if: inputs.enable_attestation", publish);
        Assert.Contains("--source-ref \"$GITHUB_REF\" --source-digest \"$SOURCE_SHA\"", publish);
        Assert.DoesNotMatch("(?m)^ +gh .*--clobber", publish);
        Assert.DoesNotContain("--method DELETE", publish);
        Assert.DoesNotContain("--method PATCH \"repos/$TARGET_REPOSITORY/git/refs", publish);
    }
}
