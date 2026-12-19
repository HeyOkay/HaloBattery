using System.Text.Json;
using HaloBattery.Core.Updates;

namespace HaloBattery.Tests;

public sealed class UpdateNativeAotLayoutTests
{
    [Fact]
    public void UpdaterAcceptsTheEntireReviewedReleaseLayout()
    {
        string path = Path.Combine(ProviderContractTests.FindRepository(), "scripts", "release-artifact-files.json");
        using var manifest = JsonDocument.Parse(File.ReadAllBytes(path));
        var files = manifest.RootElement.GetProperty("files").EnumerateArray()
            .Select(file => file.GetProperty("path").GetString()!).ToArray();

        // The release verifier checks the rebuilt EXE separately from the pinned resources.
        Assert.Contains("LICENSE-EXCEPTION.txt", files);
        Assert.All(files.Append("HaloBattery.exe"), relative =>
            Assert.True(WindowsUpdateInstaller.IsProgramPayloadPath(relative), relative));
    }

    [Theory]
    [InlineData("HaloBattery.UI.pri")]
    [InlineData("HaloBattery.UI/App.xbf")]
    [InlineData("HaloBattery.publish.json")]
    [InlineData("Assets/OriginalDayFonts/GoogleSans-400.ttf")]
    [InlineData("Rendering/NoiseAsset_256x256_PNG.png")]
    [InlineData("Microsoft.UI.Xaml/Assets/NoiseAsset_256x256_PNG.png")]
    [InlineData("en-us/Microsoft.ui.xaml.dll.mui")]
    public void SingleExecutablePublishResourcesAreOwnedUpdatePayload(string path)
        => Assert.True(WindowsUpdateInstaller.IsProgramPayloadPath(path));

    [Theory]
    [InlineData("LICENSE-EXCEPTION.txt.bak")]
    [InlineData("LICENSE-EXCEPTION-other.txt")]
    [InlineData("other/LICENSE-EXCEPTION.txt")]
    [InlineData("RestartAgent.exe")]
    [InlineData("HaloBattery.UI.exe")]
    [InlineData("Assets/second.exe")]
    [InlineData("HaloBattery.UI/other.dll")]
    [InlineData("HaloBattery.Core.pdb")]
    [InlineData("Assets/symbols.pdb")]
    [InlineData("Assets/legacy.py")]
    [InlineData("Rendering/legacy.pyw")]
    [InlineData("Assets/python312.pyd")]
    [InlineData("Assets/coreclr.dll")]
    [InlineData("Assets/clrjit.dll")]
    [InlineData("Assets/hostfxr.dll")]
    public void RuntimeHelpersSymbolsAndPythonCannotMasqueradeAsResources(string path)
        => Assert.False(WindowsUpdateInstaller.IsProgramPayloadPath(path));
}
