using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using System.Xml.Linq;
using HaloBattery.Core.Metadata;

namespace HaloBattery.Tests;

public sealed class Phase4VersionNativeBindingTests
{
    private const string ExpectedHidHash = "73216E18F875EA9E7366E8B2DC70CC12D042FDD82830EAEB5789E7E18E667EB2";
    private static string Repo => ProviderContractTests.FindRepository();
    [Fact]
    public void RuntimeVersionIsGeneratedFromCanonicalBuildMetadata()
    {
        var props = XDocument.Load(Path.Combine(Repo, "Directory.Build.props"));
        var version = Assert.Single(props.Descendants("HaloBatteryReleaseVersion")).Value;
        Assert.Equal("2.0.0", version);
        Assert.Equal(ApplicationVersion.Current, version);
        string trayRuntime = File.ReadAllText(Path.Combine(Repo, "src", "HaloBattery.Tray", "Shell", "TrayApplication.cs"));
        Assert.Contains("Version = HaloBattery.Core.Metadata.ApplicationVersion.Current", trayRuntime);
        Assert.DoesNotContain("2.0 migration", trayRuntime);
        Assert.Equal("$(HaloBatteryReleaseVersion)", Assert.Single(props.Descendants("InformationalVersion")).Value);
        Assert.Equal("false", Assert.Single(props.Descendants("IncludeSourceRevisionInInformationalVersion")).Value);
    }
    [Theory]
    [InlineData("HaloBattery.Core.dll")]
    [InlineData("HaloBattery.Tray.dll")]
    public void ActualCompiledWindowsMetadataHasTheCanonicalReleaseVersion(string file)
    {
        var info = FileVersionInfo.GetVersionInfo(Path.Combine(AppContext.BaseDirectory, file));
        Assert.Equal(ApplicationVersion.Current + ".0", info.FileVersion);
        Assert.Equal(ApplicationVersion.Current, info.ProductVersion);
    }
    [Fact]
    public void FrozenAboutLiteralMatchesTheCanonicalVersionWithoutChangingItsBinding()
    {
        string source = File.ReadAllText(Path.Combine(Repo, "ui", "HaloBattery.Settings", "UnifiedTrayHost.cs"));
        // Settings parity now binds to the same canonical metadata as the runtime,
        // rather than duplicating a literal. The public About version remains2.0.0.
        Assert.Contains("Version=HaloBattery.Core.Metadata.ApplicationVersion.Current,Language=language", source);
        Assert.Equal("2.0.0", ApplicationVersion.Current);
        Assert.DoesNotContain("2.0 migration", source);
    }
    [Fact]
    public void RepositoryAndActualTestOutputUseTheIdenticalReviewedNativeArtifact()
    {
        string native = Path.Combine(Repo, "native", "hidapi");
        using var pin = JsonDocument.Parse(File.ReadAllText(Path.Combine(native, "pinned-artifact.json")));
        Assert.Equal(ExpectedHidHash, pin.RootElement.GetProperty("SHA256").GetString());
        Assert.False(pin.RootElement.GetProperty("BitExactRebuildProven").GetBoolean());
        string canonical = Path.Combine(native, "bin", "win-x64", "hidapi.dll");
        Assert.Equal(535040, new FileInfo(canonical).Length);
        Assert.Equal(ExpectedHidHash, Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(canonical))));
        Assert.Equal(ExpectedHidHash, Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "hidapi.dll")))));
        Assert.Equal(pin.RootElement.GetProperty("PatchSHA256").GetString(), Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(Path.Combine(native, "windows-lifetime.patch")))));
        Assert.Equal(pin.RootElement.GetProperty("LicenseSHA256").GetString(), Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(Path.Combine(native, "LICENSE-bsd.txt")))));
    }
}
