using HaloBattery.Core.Updates;

namespace HaloBattery.Tests;

public sealed class UpdateNativeAotLayoutTests
{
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
