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

/// <summary>The two startup steps halo_battery.pyw main() ran and the port did not call. Pure
/// decisions over the resolved profile, so they run against temporary folders and a fake store.</summary>
public static class TrayStartupRepair
{
    /// <summary>Copies the BatteryTray settings before the first Load writes defaults. Only for the
    /// user's own %APPDATA% profile: never a demo, an explicitly supplied (observer or post-update)
    /// profile, or a portable folder, whose settings are deliberately not moved over by themselves.</summary>
    public static string? MigrateSettings(HaloBattery.Core.Config.AppPaths paths, bool demo, HaloBattery.Core.Config.ConfigStore config) =>
        !demo && !paths.ExplicitProfile && !paths.Portable && paths.AppDataDirectory is { Length: > 0 }
            && config.MigrateLegacyConfig(paths.AppDataDirectory)
            ? "settings migrated from the " + WindowsAutostart.LegacyName + " profile" : null;

    /// <summary>Never for a demo or an explicit profile: an observer, or the restart after an
    /// update, must not rewrite the user's startup registration.</summary>
    public static string? RepairAutostart(HaloBattery.Core.Config.AppPaths paths, bool demo, WindowsAutostart autostart) =>
        demo || paths.ExplicitProfile ? null : autostart.RepairAtStartup();
}

public sealed class WindowsAutostart
{
    public const string AppName = "HaloBattery";
    public const string LegacyName = "BatteryTray";
    private readonly IAutostartStore store;
    private readonly string command;
    private readonly string executablePath;
    private readonly Func<string, bool> fileExists;
    private readonly bool temporary;
    public WindowsAutostart(IAutostartStore store, string executable, IEnumerable<string>? temporaryDirectories = null,
        string? profileDirectory = null, Func<string, bool>? fileExists = null)
    {
        this.store = store;
        this.fileExists = fileExists ?? File.Exists;
        string path = Path.GetFullPath(executable);
        executablePath = path;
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
    /// <summary>The startup repair: migrate the legacy entry, otherwise repoint an enabled entry
    /// whose program is gone. Null when nothing changed.</summary>
    public string? RepairAtStartup() =>
        MigrateLegacy() ? "autostart entry migrated from " + LegacyName :
        RefreshEnabled() ? "autostart entry now points at this copy" : null;
    /// <summary>Repoints an enabled entry only when it is genuinely stale: the program it names no
    /// longer exists (a moved or deleted folder). An entry that names an existing program is the
    /// user's valid registration and is left exactly as written, with its arguments, including
    /// when it names another copy (an installed build while a test build runs) or this copy with
    /// a --profile-dir the app wrote itself.</summary>
    public bool RefreshEnabled()
    {
        if (temporary) return false;
        try
        {
            string? existing = store.Read(AppName);
            if (existing is null || string.Equals(existing.Trim(), command, StringComparison.OrdinalIgnoreCase)) return false;
            string text = existing.Trim();
            // An unquoted value with a space is ambiguous: Windows can still start it as one path
            // ("C:\Program Files\...\HaloBattery.exe"), so its first token proves nothing. Nothing
            // this application writes is unquoted; leave a hand-edited entry alone.
            if (text.Length != 0 && text[0] != '"' && text.Contains(' ')) return false;
            string registered = RegisteredExecutable(text);
            if (registered.Length != 0 && (string.Equals(registered, executablePath, StringComparison.OrdinalIgnoreCase) || fileExists(registered)))
                return false;
            // Repoint the program and keep whatever followed it (a --profile-dir, for instance).
            string arguments = RegisteredArguments(text);
            if (arguments.Length == 0) return SetEnabled(true);
            store.Write(AppName, "\"" + executablePath + "\" " + arguments);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException) { return false; }
    }
    /// <summary>The text after a quoted program token, trimmed. Empty when there is none or the
    /// value does not start with a terminated quote.</summary>
    internal static string RegisteredArguments(string command)
    {
        string text = command.Trim();
        if (text.Length == 0 || text[0] != '"') return "";
        int close = text.IndexOf('"', 1);
        return close < 0 ? "" : text[(close + 1)..].Trim();
    }
    /// <summary>The program a Run value starts: the first quoted token, else the text up to the
    /// first space, with environment variables expanded. Empty when it is not a usable path.</summary>
    internal static string RegisteredExecutable(string command)
    {
        string text = command.Trim();
        if (text.Length == 0) return "";
        string token;
        if (text[0] == '"')
        {
            int close = text.IndexOf('"', 1);
            if (close < 0) return "";
            token = text[1..close];
        }
        else
        {
            int space = text.IndexOf(' ');
            token = space < 0 ? text : text[..space];
        }
        try { return token.Length == 0 ? "" : Path.GetFullPath(Environment.ExpandEnvironmentVariables(token)); }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException) { return ""; }
    }
}

