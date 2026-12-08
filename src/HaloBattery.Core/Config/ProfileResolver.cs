namespace HaloBattery.Core.Config;

/// <summary>Injected launch/environment inputs; resolving never reads user environment implicitly.</summary>
public sealed record ProfileOptions
{
    public required string ExecutableDirectory { get; init; }
    public required string HomeDirectory { get; init; }
    public string? SourceDirectory { get; init; }
    public bool IsFrozen { get; init; } = true;
    /// <summary>null means APPDATA absent; empty is intentionally NOT replaced by HomeDirectory.</summary>
    public string? AppDataDirectory { get; init; }
    public string? WorkingDirectory { get; init; }
    public IReadOnlyList<string> Arguments { get; init; } = [];
    public Func<string, bool>? WritableProbe { get; init; }
}

public sealed record AppPaths(string ApplicationDirectory, string DataDirectory, string AppDataDirectory, bool Portable, bool PortableRequested, bool ExplicitProfile)
{
    public string ConfigPath => Path.Combine(DataDirectory, "config.json");
    public string DayHistoryPath => Path.Combine(DataDirectory, "day-history.json");
    public string HistoryPath => Path.Combine(DataDirectory, "history.json");
    public string StatusPath => Path.Combine(DataDirectory, "status.json");
    public string LogPath => Path.Combine(DataDirectory, "halo_battery.log");
    public string DiagnosticsPath => Path.Combine(DataDirectory, "diagnostics.txt");
    public string SettingsWindowPath => Path.Combine(DataDirectory, "settings-window.json");
}

/// <summary>Single profile selection contract for Tray and Settings.</summary>
public static class ProfileResolver
{
    public const string PortableMarker = "portable.txt";
    public static AppPaths Resolve(ProfileOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        var working = Path.GetFullPath(options.WorkingDirectory ?? Directory.GetCurrentDirectory());
        var app = FullPath(options.IsFrozen ? options.ExecutableDirectory : options.SourceDirectory ?? throw new ArgumentException("SourceDirectory is required for a source launch."), working);
        var args = options.Arguments;
        if (args.Contains("--finish-update"))
        {
            var update = FirstArgument(args, "--app-dir");
            if (update is not null)
            {
                try
                {
                    var proposed = FullPath(update, working);
                    if (Directory.Exists(proposed))
                    {
                        app = proposed;
                    }
                }
                catch (Exception error) when (error is ArgumentException or NotSupportedException or PathTooLongException)
                {
                }
            }
        }

        var appData = options.AppDataDirectory ?? options.HomeDirectory;
        var marker = Path.Combine(app, PortableMarker);
        var requested = File.Exists(marker) || Directory.Exists(marker);
        var explicitProfile = ExplicitArgument(args);
        if (explicitProfile is not null)
        {
            var directory = FullPath(explicitProfile, working);
            // Tray passes this exact path to Settings; do not re-probe/fall back to a different profile.
            var portable = requested && string.Equals(directory, app, OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);
            return new(app, directory, appData, portable, requested, true);
        }

        var isPortable = requested && (options.WritableProbe ?? IsWritable)(app);
        return new(app, isPortable ? app : FullPath(Path.Combine(appData, "HaloBattery"), working), appData, isPortable, requested, false);
    }

    /// <summary>One exclusive create; no folder creation, access guessing, retries or retained probe file.</summary>
    public static bool IsWritable(string directory)
    {
        try
        {
            var probe = Path.Combine(directory, $".halobattery-write-{Guid.NewGuid():N}.tmp");
            using var stream = new FileStream(probe, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose);
            return true;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return false;
        }
    }

    private static string FullPath(string value, string working)
    {
        if (value.Length == 0 || value.Contains('\0'))
        {
            throw new ArgumentException("Profile directories must be valid nonempty paths.");
        }

        return Path.TrimEndingDirectorySeparator(Path.GetFullPath(value, working));
    }

    private static string? FirstArgument(IReadOnlyList<string> args, string name)
    {
        for (var index = 0; index < args.Count; index++)
        {
            if (args[index] == name)
            {
                return index + 1 < args.Count && !args[index + 1].StartsWith("--", StringComparison.Ordinal) ? args[index + 1] : null;
            }
        }

        return null;
    }

    private static string? ExplicitArgument(IReadOnlyList<string> args)
    {
        string? value = null;
        for (var index = 0; index < args.Count; index++)
        {
            var argument = args[index];
            if (argument != "--profile-dir" && !argument.StartsWith("--profile-dir=", StringComparison.Ordinal))
            {
                continue;
            }

            if (value is not null)
            {
                throw new ArgumentException("Repeated --profile-dir is ambiguous.");
            }

            var candidate = argument == "--profile-dir" ? FirstArgument(args.Skip(index).ToArray(), "--profile-dir") : argument[14..];
            if (string.IsNullOrEmpty(candidate))
            {
                throw new ArgumentException("--profile-dir requires a directory.");
            }

            value = candidate;
            if (argument == "--profile-dir")
            {
                index++;
            }
        }

        return value;
    }
}
