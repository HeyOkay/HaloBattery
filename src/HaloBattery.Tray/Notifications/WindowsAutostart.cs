using Microsoft.Win32;

namespace HaloBattery.Tray.Notifications;

public interface IAutostartStore
{
    string? Read(string name);
    void Write(string name, string command);
    void Delete(string name);
}

/// <summary>HKCU only, same Run value names as Python. Constructing this class changes nothing.</summary>
public sealed class RegistryAutostartStore : IAutostartStore
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    public string? Read(string name)
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunKey);
        return key?.GetValue(name) as string;
    }
    public void Write(string name, string command)
    {
        using var key = Registry.CurrentUser.CreateSubKey(RunKey, true);
        key.SetValue(name, command, RegistryValueKind.String);
    }
    public void Delete(string name)
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunKey, true);
        key?.DeleteValue(name, false);
    }
}

public sealed class WindowsAutostart
{
    public const string AppName = "HaloBattery";
    public const string LegacyName = "BatteryTray";
    private readonly IAutostartStore store;
    private readonly string command;
    private readonly bool temporary;
    public WindowsAutostart(IAutostartStore store, string executable, IEnumerable<string>? temporaryDirectories = null,
        string? profileDirectory = null)
    {
        this.store = store;
        string path = Path.GetFullPath(executable);
        if (path.Contains('"')) throw new ArgumentException("Invalid executable path.", nameof(executable));
        command = $"\"{path}\"";
        if (profileDirectory is not null)
        {
            string profile = Path.GetFullPath(profileDirectory);
            if (profile.Contains('"')) throw new ArgumentException("Invalid profile path.", nameof(profileDirectory));
            // Escape the trailing slash before the closing quote for Windows argv parsing.
            command += " --profile-dir \"" + profile
                + new string('\\', profile.Reverse().TakeWhile(c => c == '\\').Count()) + "\"";
        }
        temporary = (temporaryDirectories ?? new[] { Path.GetTempPath(),
            Environment.GetEnvironmentVariable("TEMP") ?? "", Environment.GetEnvironmentVariable("TMP") ?? "" })
            .Where(p => !string.IsNullOrWhiteSpace(p))
            .Select(p => Path.TrimEndingDirectorySeparator(Path.GetFullPath(p)) + Path.DirectorySeparatorChar)
            .Any(p => path.StartsWith(p, StringComparison.OrdinalIgnoreCase));
    }
    public bool Enabled
    {
        get
        {
            try { return store.Read(AppName) is not null; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException) { return false; }
        }
    }
    public bool SetEnabled(bool enabled)
    {
        if (enabled && temporary) return false;
        if (enabled) store.Write(AppName, command);
        else store.Delete(AppName);
        return true;
    }
    public bool MigrateLegacy()
    {
        if (temporary) return false;
        try
        {
            if (store.Read(LegacyName) is null) return false;
            if (store.Read(AppName) is null && !SetEnabled(true)) return false;
            store.Delete(LegacyName);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException) { return false; }
    }
    /// <summary>The one startup repair halo_battery.pyw main() ran: migrate the legacy entry,
    /// otherwise refresh an enabled entry that names another copy. Null when nothing changed.</summary>
    public string? RepairAtStartup() =>
        MigrateLegacy() ? "autostart entry migrated from " + LegacyName :
        RefreshEnabled() ? "autostart entry now points at this copy" : null;
    public bool RefreshEnabled()
    {
        if (temporary) return false;
        try
        {
            string? existing = store.Read(AppName);
            return existing is not null && !string.Equals(existing.Trim(), command, StringComparison.OrdinalIgnoreCase)
                && SetEnabled(true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException) { return false; }
    }
}

