using System.Diagnostics;
using System.Text.Json;

namespace HaloBattery.Tests;

public sealed class SdkBootstrapTests
{
    [Fact]
    public async Task WhatIfWorksOfflineWithoutCreatingDestinationOrDownloadingAnything()
    {
        string destination = Path.Combine(Path.GetTempPath(), "halo-sdk-dry-" + Guid.NewGuid().ToString("N"));
        var result = await Run(destination, whatIf: true);
        Assert.Equal(0, result.Code);
        Assert.Contains("10.0.404", result.Output);
        Assert.False(Directory.Exists(destination));
        Assert.Empty(Directory.GetFileSystemEntries(Path.GetDirectoryName(destination)!, Path.GetFileName(destination) + "*"));
    }

    [Fact]
    public async Task AnUnrelatedExistingDirectoryIsRefusedWithoutModifyingItsContents()
    {
        string destination = Path.Combine(Path.GetTempPath(), "halo-sdk-existing-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(destination);
        string sentinel = Path.Combine(destination, "user-data.txt");
        File.WriteAllText(sentinel, "keep this unrelated directory");
        try
        {
            var result = await Run(destination, whatIf: false);
            Assert.NotEqual(0, result.Code);
            Assert.Contains("Existing destination is not the pinned SDK", result.Output);
            Assert.Equal("keep this unrelated directory", File.ReadAllText(sentinel));
            Assert.Single(Directory.GetFileSystemEntries(destination));
        }
        finally { Directory.Delete(destination, recursive: true); }
    }

    [Theory]
    [InlineData(null)]
    [InlineData("10.0.405")]
    public async Task TwoMatchingFilenamesDoNotAdmitAnExistingSdkWithMissingOrWrongVersionMetadata(string? metadataVersion)
    {
        string destination = Path.Combine(Path.GetTempPath(), "halo-sdk-spoof-" + Guid.NewGuid().ToString("N"));
        string sdk = Path.Combine(destination, "sdk", "10.0.404");
        Directory.CreateDirectory(sdk);
        // These are inert text sentinels, never executable prerequisites. The
        // version gate must reject them before attempting host execution/download.
        File.WriteAllText(Path.Combine(destination, "dotnet.exe"), "not an SDK host");
        File.WriteAllText(Path.Combine(sdk, "dotnet.dll"), "not an SDK assembly");
        if (metadataVersion is not null) File.WriteAllText(Path.Combine(sdk, ".version"), metadataVersion);
        try
        {
            var result = await Run(destination, whatIf: false);
            Assert.NotEqual(0, result.Code);
            Assert.Contains("Existing SDK version metadata does not match the repository pin", result.Output);
            Assert.Equal("not an SDK host", File.ReadAllText(Path.Combine(destination, "dotnet.exe")));
            Assert.Equal("not an SDK assembly", File.ReadAllText(Path.Combine(sdk, "dotnet.dll")));
            Assert.Equal(metadataVersion, File.Exists(Path.Combine(sdk, ".version")) ? File.ReadAllText(Path.Combine(sdk, ".version")) : null);
            Assert.Equal(metadataVersion is null ? 2 : 3,
                Directory.GetFiles(destination, "*", SearchOption.AllDirectories).Length);
        }
        finally { Directory.Delete(destination, recursive: true); }
    }

    [Fact]
    public void RepositoryAndBootstrapPinTheReviewedSdkWithoutPatchRollForward()
    {
        string repo = ProviderContractTests.FindRepository();
        using var global = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(repo, "global.json")));
        Assert.Equal("10.0.404", global.RootElement.GetProperty("sdk").GetProperty("version").GetString());
        Assert.Equal("disable", global.RootElement.GetProperty("sdk").GetProperty("rollForward").GetString());
        string script = File.ReadAllText(Path.Combine(repo, "scripts", "install-dotnet-sdk.ps1"));
        Assert.Contains("https://builds.dotnet.microsoft.com/dotnet/Sdk/10.0.404/dotnet-sdk-10.0.404-win-x64.zip", script);
        Assert.Contains("330ddd2665b43cd2e428216a0d8ea1ac7bb19b5434fdc530e62010dc3b52823a620bf95489d628e1ed6f5122401793ee4887cca4a019122361a1231497f632ee", script);
    }

    private static async Task<(int Code, string Output)> Run(string destination, bool whatIf)
    {
        var start = new ProcessStartInfo("pwsh") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (string value in new[] { "-NoProfile", "-NonInteractive", "-File", Path.Combine(ProviderContractTests.FindRepository(), "scripts", "install-dotnet-sdk.ps1"), "-InstallDirectory", destination })
            start.ArgumentList.Add(value);
        if (whatIf) start.ArgumentList.Add("-WhatIf");
        using var process = Process.Start(start)!;
        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEndAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        await process.WaitForExitAsync(timeout.Token);
        return (process.ExitCode, await output + await error);
    }
}
