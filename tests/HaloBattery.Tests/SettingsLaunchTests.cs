using HaloBattery.Core.Config;

namespace HaloBattery.Tests;

public sealed class SettingsLaunchTests
{
    [Fact]
    public void ColocatedSettingsReceivesExactProfileAsOneArgument()
    {
        string application = Path.Combine(Path.GetTempPath(), "Halo app");
        string profile = Path.Combine(Path.GetTempPath(), "Profile with spaces and 雪");
        var paths = new AppPaths(application, profile, "unused", false, false, true);
        var startInfo = SettingsLaunch.CreateStartInfo(paths);

        Assert.Equal(Path.Combine(application, "HaloBattery.Settings.exe"), startInfo.FileName);
        Assert.Equal(application, startInfo.WorkingDirectory);
        Assert.Equal(new[] { "--profile-dir", profile }, startInfo.ArgumentList);
        Assert.False(startInfo.UseShellExecute);
    }
}
