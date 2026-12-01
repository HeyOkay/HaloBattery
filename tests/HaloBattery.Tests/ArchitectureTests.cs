using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Xml.Linq;

namespace HaloBattery.Tests;

public sealed class ArchitectureTests
{
    [Theory]
    [InlineData("src/HaloBattery.Core/HaloBattery.Core.csproj")]
    [InlineData("src/HaloBattery.Tray/HaloBattery.Tray.csproj")]
    [InlineData("ui/HaloBattery.Settings/HaloBattery.Settings.csproj")]
    [InlineData("tests/HaloBattery.Tests/HaloBattery.Tests.csproj")]
    public void EveryProjectUsesApprovedUnifiedFramework(string project)
    {
        var document = XDocument.Load(Path.Combine(RepositoryRoot(), project));
        Assert.Equal("net10.0-windows10.0.19041.0", Assert.Single(document.Descendants("TargetFramework")).Value);
    }

    [Theory]
    [InlineData("HaloBattery.Core")]
    [InlineData("HaloBattery.Tray")]
    public void BackgroundProjectsExcludeWinUiAndWindowsAppSdkIncludingTransitivePackages(string name)
    {
        string projectPath = Path.Combine(RepositoryRoot(), "src", name, name + ".csproj");
        var document = XDocument.Load(projectPath);
        Assert.DoesNotContain(document.Descendants("UseWinUI"), element =>
            string.Equals(element.Value, "true", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(document.Descendants("PackageReference"), element =>
            element.Attribute("Include")?.Value.StartsWith("Microsoft.WindowsAppSDK", StringComparison.OrdinalIgnoreCase) == true);

        string lockPath = Path.Combine(Path.GetDirectoryName(projectPath)!, "packages.lock.json");
        using var packages = JsonDocument.Parse(File.ReadAllBytes(lockPath));
        foreach (var framework in packages.RootElement.GetProperty("dependencies").EnumerateObject())
        {
            Assert.DoesNotContain(framework.Value.EnumerateObject(), package =>
                package.Name.StartsWith("Microsoft.WindowsAppSDK", StringComparison.OrdinalIgnoreCase));
        }
    }

    private static string RepositoryRoot([CallerFilePath] string source = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(source)!, "..", ".."));
}
