using Microsoft.Win32;
using System.Security;
using System.Security.AccessControl;

namespace HaloBattery.Core.Updates;

internal interface IInstalledVersionRegistration : IDisposable
{
    string? InstallLocation { get; }
    string? DisplayVersion { get; }
    void SetDisplayVersion(string version);
}
internal interface IInstalledVersionRegistry
{
    IInstalledVersionRegistration? OpenExisting();
}

/// <summary>v1.18 halo_battery.pyw sync_installed_version: update only this existing installed copy's version label.</summary>
internal static class InstalledUpdateVersion
{
    internal const string UninstallKey=@"Software\Microsoft\Windows\CurrentVersion\Uninstall\{1E3A3904-9F39-4150-82EA-25D23968E2D6}_is1";
    internal static bool TrySync(UpdateRuntimeContext context,IInstalledVersionRegistry registry,string? runningExecutable)
    {
        try
        {
            if(!context.AllowInstall||runningExecutable is null||!UpdateVersionPolicy.TryParse(context.CurrentVersion,out _))return false;
            string app=UpdateCommandLine.NormalizePath(context.ApplicationDirectory);
            string exe=UpdateCommandLine.NormalizePath(context.ExecutablePath);
            if(!exe.Equals(Path.Combine(app,"HaloBattery.exe"),StringComparison.OrdinalIgnoreCase)||
                !exe.Equals(UpdateCommandLine.NormalizePath(runningExecutable),StringComparison.OrdinalIgnoreCase))return false;
            UpdatePathSafety.RequireNoReparse(app);UpdatePathSafety.RequireNoReparse(exe);
            using var entry=registry.OpenExisting();
            if(entry is null||!Matches(entry.InstallLocation,app)||entry.DisplayVersion==context.CurrentVersion)return false;
            // Use the same existing key handle and recheck its identity before the
            // sole permitted value mutation. Portable copies cannot retarget it.
            if(!Matches(entry.InstallLocation,app))return false;
            entry.SetDisplayVersion(context.CurrentVersion);
            return true;
        }
        catch(Exception error)when(error is IOException or InvalidDataException or UnauthorizedAccessException or SecurityException or ArgumentException or NotSupportedException)
        {return false;} // Display metadata is best effort; never turn a verified update into failure.
    }
    private static bool Matches(string? location,string app)=>location is not null&&Path.IsPathFullyQualified(location)&&
        UpdateCommandLine.NormalizePath(location).Equals(app,StringComparison.OrdinalIgnoreCase);
}

internal sealed class WindowsInstalledVersionRegistry : IInstalledVersionRegistry
{
    public IInstalledVersionRegistration? OpenExisting()
    {
        var key=Registry.CurrentUser.OpenSubKey(InstalledUpdateVersion.UninstallKey,RegistryKeyPermissionCheck.ReadWriteSubTree,
            RegistryRights.QueryValues|RegistryRights.SetValue);
        return key is null?null:new Registration(key);
    }
    private sealed class Registration(RegistryKey key) : IInstalledVersionRegistration
    {
        public string? InstallLocation=>key.GetValue("InstallLocation",null,RegistryValueOptions.DoNotExpandEnvironmentNames) as string;
        public string? DisplayVersion=>key.GetValue("DisplayVersion",null,RegistryValueOptions.DoNotExpandEnvironmentNames) as string;
        public void SetDisplayVersion(string version)=>key.SetValue("DisplayVersion",version,RegistryValueKind.String);
        public void Dispose()=>key.Dispose();
    }
}
