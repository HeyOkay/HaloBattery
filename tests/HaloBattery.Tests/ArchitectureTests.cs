using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Xml.Linq;

namespace HaloBattery.Tests;

public sealed class ArchitectureTests
{
    [Fact]
    public void SingleExecutableComposesSeparateNativeAndSettingsLibraries()
    {
        string root=RepositoryRoot();
        foreach(string project in new[]{"src/HaloBattery.Host/HaloBattery.Host.csproj","ui/HaloBattery.Settings/HaloBattery.Settings.csproj"})
            Assert.Equal("Library",Assert.Single(XDocument.Load(Path.Combine(root,project)).Descendants("OutputType")).Value);
        var host=XDocument.Load(Path.Combine(root,"src/HaloBattery.App/HaloBattery.App.csproj"));
        Assert.Equal("WinExe",Assert.Single(host.Descendants("OutputType")).Value);
        Assert.Equal("HaloBattery",Assert.Single(host.Descendants("AssemblyName")).Value);
        Assert.Equal(2,host.Descendants("ProjectReference").Count());
    }

    [Theory]
    [InlineData("src/HaloBattery.App/HaloBattery.App.csproj")]
    [InlineData("ui/HaloBattery.Settings/HaloBattery.Settings.csproj")]
    public void WinUiCompositionNeverRunsSdkModuleInitializers(string project)
    {
        var document=XDocument.Load(Path.Combine(RepositoryRoot(),project));
        foreach(string property in new[]{"WindowsAppSDKBootstrapInitialize","WindowsAppSDKDeploymentManagerInitialize",
            "WindowsAppSDKUndockedRegFreeWinRTInitialize","WindowsAppSDKAutoInitialize"})
            Assert.Equal("false",Assert.Single(document.Descendants(property)).Value);
    }

    [Theory]
    [InlineData("src/HaloBattery.Core/HaloBattery.Core.csproj")]
    [InlineData("src/HaloBattery.Tray/HaloBattery.Tray.csproj")]
    [InlineData("src/HaloBattery.Host/HaloBattery.Host.csproj")]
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
    [InlineData("HaloBattery.Host")]
    public void BackgroundProjectsExcludeWinUiAndWindowsAppSdkIncludingTransitivePackages(string name)
    {
        string projectPath = Path.Combine(RepositoryRoot(), "src", name, name + ".csproj");
        var document = XDocument.Load(projectPath);
        Assert.Equal("false",Assert.Single(document.Descendants("IncludeWindowsSDKRefFrameworkReferences")).Value);
        Assert.DoesNotContain(document.Descendants("UseWinUI"), element =>
            string.Equals(element.Value, "true", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(document.Descendants("PackageReference"), element =>
            element.Attribute("Include")?.Value.StartsWith("Microsoft.WindowsAppSDK", StringComparison.OrdinalIgnoreCase) == true);

        string lockPath = Path.Combine(Path.GetDirectoryName(projectPath)!, "packages.lock.json");
        using var packages = JsonDocument.Parse(File.ReadAllBytes(lockPath));
        foreach (var framework in packages.RootElement.GetProperty("dependencies").EnumerateObject())
        {
            Assert.DoesNotContain(framework.Value.EnumerateObject(), package =>
                package.Name.StartsWith("Microsoft.WindowsAppSDK", StringComparison.OrdinalIgnoreCase)
                || package.Name.StartsWith("Microsoft.UI.",StringComparison.OrdinalIgnoreCase)
                || package.Name.Equals("WinRT.Runtime",StringComparison.OrdinalIgnoreCase));
        }
    }

    [Theory]
    [InlineData("HaloBattery.Core.dll")]
    [InlineData("HaloBattery.Tray.dll")]
    [InlineData("HaloBattery.dll")]
    public void CompiledNativeProjectMetadataDoesNotReferenceWinRtProjectionOrWinUi(string file)
    {
        // Stage 4.3c keeps this native-only project as a library under the
        // executable compositor. Preserve the existing case's native boundary.
        string nativeFile=file=="HaloBattery.dll"?"HaloBattery.Host.dll":file;
        using var stream=File.OpenRead(Path.Combine(AppContext.BaseDirectory,nativeFile));
        using var pe=new System.Reflection.PortableExecutable.PEReader(stream);
        var metadata=System.Reflection.Metadata.PEReaderExtensions.GetMetadataReader(pe);
        foreach(var reference in metadata.AssemblyReferences)
        {
            string name=metadata.GetString(metadata.GetAssemblyReference(reference).Name);
            Assert.False(name.Equals("WinRT.Runtime",StringComparison.OrdinalIgnoreCase),name);
            Assert.False(name.StartsWith("Microsoft.UI.",StringComparison.OrdinalIgnoreCase),name);
            Assert.False(name.StartsWith("Microsoft.WindowsAppSDK",StringComparison.OrdinalIgnoreCase),name);
            Assert.False(name.Equals("Microsoft.Windows.SDK.NET",StringComparison.OrdinalIgnoreCase),name);
        }
    }

    private static string RepositoryRoot([CallerFilePath] string source = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(source)!, "..", ".."));
}
