using System.Diagnostics;

namespace HaloBattery.Core.Config;

/// <summary>Shared-directory launch contract. IPC and process lifetime are wired in Phase 4.</summary>
public static class SettingsLaunch
{
    public static ProcessStartInfo CreateStartInfo(AppPaths paths)
    {
        ArgumentNullException.ThrowIfNull(paths);
        var startInfo = new ProcessStartInfo
        {
            FileName = Path.Combine(paths.ApplicationDirectory, "HaloBattery.Settings.exe"),
            WorkingDirectory = paths.ApplicationDirectory,
            UseShellExecute = false,
        };
        startInfo.ArgumentList.Add("--profile-dir");
        startInfo.ArgumentList.Add(paths.DataDirectory);
        return startInfo;
    }
}
