using HaloBattery.Tray.Notifications;

namespace HaloBattery.Tests;

public sealed class AutostartTests
{
    private sealed class Store : IAutostartStore
    {
        public Dictionary<string, string> Values { get; } = new() { ["Other"] = "keep" };
        public List<string> Changes { get; } = [];
        public bool DenyWrite { get; set; }
        public bool DenyDelete { get; set; }
        public string? Read(string name) => Values.GetValueOrDefault(name);
        public void Write(string name, string command)
        {
            if (DenyWrite) throw new UnauthorizedAccessException();
            Values[name] = command; Changes.Add("write:" + name);
        }
        public void Delete(string name)
        {
            if (DenyDelete) throw new UnauthorizedAccessException();
            Values.Remove(name); Changes.Add("delete:" + name);
        }
    }
    [Fact]
    public void ExplicitProfileQuotesSpacesAndEscapesDriveRoot()
    {
        var store = new Store();
        new WindowsAutostart(store, @"D:\app\tray.exe", [], @"D:\").SetEnabled(true);
        Assert.EndsWith(" --profile-dir \"D:\\\\\"", store.Values[WindowsAutostart.AppName]);
        new WindowsAutostart(store, @"D:\app\tray.exe", [], @"D:\profiles 日本語\mine").SetEnabled(true);
        Assert.EndsWith(" --profile-dir \"D:\\profiles 日本語\\mine\"", store.Values[WindowsAutostart.AppName]);
    }
    [Fact]
    public void EnableDisableOnlyOwnValueAndQuoteUnicodePath()
    {
        var store = new Store(); var start = new WindowsAutostart(store, @"D:\Apps 日本語\HaloBattery.Tray.exe", []);
        Assert.False(start.Enabled); Assert.True(start.SetEnabled(true)); Assert.True(start.Enabled);
        Assert.Equal("\"D:\\Apps 日本語\\HaloBattery.Tray.exe\"", store.Values[WindowsAutostart.AppName]);
        start.SetEnabled(false); start.SetEnabled(false); Assert.False(start.Enabled);
        Assert.Equal("keep", store.Values["Other"]);
    }
    [Fact]
    public void TemporaryCopyCannotEnableOrMigrateButCanDisable()
    {
        var store = new Store(); store.Values[WindowsAutostart.LegacyName] = "old";
        var start = new WindowsAutostart(store, @"D:\temp\unpacked\HaloBattery.Tray.exe", [@"D:\TEMP"]);
        Assert.False(start.SetEnabled(true)); Assert.False(start.MigrateLegacy()); Assert.False(start.RefreshEnabled());
        Assert.Empty(store.Changes); Assert.True(start.SetEnabled(false));
        Assert.True(store.Values.ContainsKey(WindowsAutostart.LegacyName));
    }
    [Fact]
    public void TempPrefixWithoutDirectoryBoundaryIsAllowed()
    {
        var store = new Store();
        Assert.True(new WindowsAutostart(store, @"D:\temporary-app\tray.exe", [@"D:\temp"]).SetEnabled(true));
    }
    [Fact]
    public void LegacyMigrationWritesBeforeDeleteAndIsIdempotent()
    {
        var store = new Store(); store.Values[WindowsAutostart.LegacyName] = "old";
        var start = new WindowsAutostart(store, @"D:\app\tray.exe", []);
        Assert.True(start.MigrateLegacy()); Assert.False(start.MigrateLegacy());
        Assert.Equal(new[] { "write:HaloBattery", "delete:BatteryTray" }, store.Changes);
    }
    [Fact]
    public void ExistingCurrentEntryWinsAndAbsentLegacyDoesNotEnable()
    {
        var store = new Store(); var start = new WindowsAutostart(store, @"D:\app\tray.exe", []);
        Assert.False(start.MigrateLegacy()); Assert.Empty(store.Changes);
        store.Values[WindowsAutostart.AppName] = "chosen --option"; store.Values[WindowsAutostart.LegacyName] = "old";
        Assert.True(start.MigrateLegacy()); Assert.Equal("chosen --option", store.Values[WindowsAutostart.AppName]);
    }
    [Fact]
    public void FailedReplacementPreservesLegacyAndDeleteFailureCanRetry()
    {
        var store = new Store { DenyWrite = true }; store.Values[WindowsAutostart.LegacyName] = "old";
        var start = new WindowsAutostart(store, @"D:\app\tray.exe", []);
        Assert.False(start.MigrateLegacy()); Assert.Equal("old", store.Values[WindowsAutostart.LegacyName]);
        Assert.False(store.Values.ContainsKey(WindowsAutostart.AppName));
        store.DenyWrite = false; store.DenyDelete = true;
        Assert.False(start.MigrateLegacy()); Assert.True(store.Values.ContainsKey(WindowsAutostart.AppName));
        store.DenyDelete = false; Assert.True(start.MigrateLegacy());
    }
    [Fact]
    public void RefreshOnlyUpdatesEnabledEntryAndIsIdempotent()
    {
        var store = new Store(); var start = new WindowsAutostart(store, @"D:\app\tray.exe", [], fileExists: _ => false);
        Assert.False(start.RefreshEnabled()); store.Values[WindowsAutostart.AppName] = "old";
        Assert.True(start.RefreshEnabled()); Assert.False(start.RefreshEnabled());
        store.Values[WindowsAutostart.AppName] = "  " + store.Values[WindowsAutostart.AppName].ToUpperInvariant() + "  ";
        Assert.False(start.RefreshEnabled()); Assert.Single(store.Changes);
    }
    [Fact]
    public void StartupRepairRepointsAnEnabledEntryWhoseProgramNoLongerExists()
    {
        var store = new Store(); store.Values[WindowsAutostart.AppName] = "\"D:\\HB\\HaloBattery.exe\"";
        var start = new WindowsAutostart(store, @"E:\Tools\HB\HaloBattery.exe", [], fileExists: _ => false);
        Assert.Equal("autostart entry now points at this copy", start.RepairAtStartup());
        Assert.Equal("\"E:\\Tools\\HB\\HaloBattery.exe\"", store.Values[WindowsAutostart.AppName]);
        Assert.Null(start.RepairAtStartup()); Assert.Single(store.Changes);
    }
    [Fact]
    public void LaunchingAnotherCopyNeverTakesOverAStillInstalledEntry()
    {
        // A test build unzipped under Downloads, a dev worktree, a portable zip tried once: the
        // installed copy still exists, so sign-in keeps starting it.
        const string installed = @"C:\Users\u\AppData\Local\Programs\HaloBattery\HaloBattery.exe";
        var store = new Store(); store.Values[WindowsAutostart.AppName] = "\"" + installed + "\"";
        var start = new WindowsAutostart(store, @"C:\Users\u\Downloads\HaloBattery-test2\HaloBattery\HaloBattery.exe",
            [@"C:\Users\u\AppData\Local\Temp"], fileExists: path => string.Equals(path, installed, StringComparison.OrdinalIgnoreCase));
        Assert.Null(start.RepairAtStartup()); Assert.False(start.RefreshEnabled());
        Assert.Equal("\"" + installed + "\"", store.Values[WindowsAutostart.AppName]);
        Assert.Empty(store.Changes);
    }
    [Fact]
    public void PlainLaunchKeepsTheArgumentsOfAnEntryThatNamesThisSameProgram()
    {
        // The app itself writes "exe" --profile-dir "<dir>" when autostart is enabled from a session
        // with an explicit profile. A later launch with no arguments must not strip it.
        const string exe = @"C:\Users\u\AppData\Local\Programs\HaloBattery\HaloBattery.exe";
        var store = new Store();
        Assert.True(new WindowsAutostart(store, exe, [], profileDirectory: @"D:\HaloProfile", fileExists: _ => false).SetEnabled(true));
        string written = store.Values[WindowsAutostart.AppName];
        Assert.Contains("--profile-dir", written);
        // Even when the existence probe fails, the entry names the running program itself.
        Assert.Null(new WindowsAutostart(store, exe, [], fileExists: _ => false).RepairAtStartup());
        Assert.Equal(written, store.Values[WindowsAutostart.AppName]);
        store.Values[WindowsAutostart.AppName] = "\"" + exe.ToUpperInvariant() + "\" --some-future-option";
        Assert.Null(new WindowsAutostart(store, exe, [], fileExists: _ => true).RepairAtStartup());
        Assert.EndsWith("--some-future-option", store.Values[WindowsAutostart.AppName]);
        Assert.Single(store.Changes); // Only the initial enable.
    }
    [Fact]
    public void RepointingAStaleEntryKeepsTheArgumentsThatFollowedItsProgram()
    {
        // A moved copy that was registered with --profile-dir must not start the default profile.
        var store = new Store(); store.Values[WindowsAutostart.AppName] = "\"D:\\HB\\HaloBattery.exe\"   --profile-dir \"D:\\p q\"  ";
        var start = new WindowsAutostart(store, @"E:\Tools\HB\HaloBattery.exe", [], fileExists: _ => false);
        Assert.True(start.RefreshEnabled());
        Assert.Equal("\"E:\\Tools\\HB\\HaloBattery.exe\" --profile-dir \"D:\\p q\"", store.Values[WindowsAutostart.AppName]);
        Assert.False(start.RefreshEnabled()); // It now names this program: nothing more to do.
        Assert.Single(store.Changes);
    }
    [Theory]
    [InlineData(@"C:\Program Files\HB\HaloBattery.exe")]
    [InlineData(@"C:\Program Files\HB\HaloBattery.exe --profile-dir D:\p")]
    [InlineData("chosen --option")]
    public void UnquotedEntryWithASpaceIsAmbiguousAndIsLeftAlone(string command)
    {
        // Windows can still start such a value as one path with spaces; its first token proves nothing.
        var store = new Store(); store.Values[WindowsAutostart.AppName] = command;
        var start = new WindowsAutostart(store, @"E:\Tools\HB\HaloBattery.exe", [], fileExists: _ => false);
        Assert.False(start.RefreshEnabled()); Assert.Null(start.RepairAtStartup());
        Assert.Equal(command, store.Values[WindowsAutostart.AppName]);
        Assert.Empty(store.Changes);
    }
    [Theory]
    [InlineData("\"D:\\HB\\HaloBattery.exe\" --a \"b c\"", "--a \"b c\"")]
    [InlineData("\"D:\\HB\\HaloBattery.exe\"", "")]
    [InlineData(@"D:\HB\HaloBattery.exe --flag", "")]
    [InlineData("\"D:\\HB\\unterminated", "")]
    [InlineData("  ", "")]
    public void RegisteredArgumentsAreTheTextAfterAQuotedProgram(string command, string expected) =>
        Assert.Equal(expected, WindowsAutostart.RegisteredArguments(command));
    [Theory]
    [InlineData("\"D:\\HB\\HaloBattery.exe\"", @"D:\HB\HaloBattery.exe")]
    [InlineData("  \"D:\\My Apps\\HB\\HaloBattery.exe\" --profile-dir \"D:\\p q\"  ", @"D:\My Apps\HB\HaloBattery.exe")]
    [InlineData(@"D:\HB\HaloBattery.exe --flag", @"D:\HB\HaloBattery.exe")]
    [InlineData(@"D:\HB\HaloBattery.exe", @"D:\HB\HaloBattery.exe")]
    [InlineData("\"D:\\HB\\unterminated", "")]
    [InlineData("\"\"", "")]
    [InlineData("   ", "")]
    public void RegisteredExecutableIsTheFirstTokenOfTheRunValue(string command, string expected) =>
        Assert.Equal(expected, WindowsAutostart.RegisteredExecutable(command));
    [Fact]
    public void RegisteredExecutableExpandsEnvironmentVariables()
    {
        string windows = Environment.GetEnvironmentVariable("SystemRoot")!;
        Assert.Equal(Path.Combine(windows, "notepad.exe"), WindowsAutostart.RegisteredExecutable("\"%SystemRoot%\\notepad.exe\" /x"), ignoreCase: true);
    }
    [Fact]
    public void StartupRepairLeavesDisabledAutostartOffAndNeverRunsFromATemporaryCopy()
    {
        var store = new Store();
        Assert.Null(new WindowsAutostart(store, @"E:\Tools\HB\HaloBattery.exe", [], fileExists: _ => false).RepairAtStartup());
        store.Values[WindowsAutostart.AppName] = "old"; store.Values[WindowsAutostart.LegacyName] = "older";
        Assert.Null(new WindowsAutostart(store, @"D:\temp\unpacked\HaloBattery.exe", [@"D:\TEMP"], fileExists: _ => false).RepairAtStartup());
        Assert.Empty(store.Changes);
    }
    [Fact]
    public void StartupRepairRetiresTheLegacyEntryAndPreservesAnExistingCurrentOne()
    {
        var store = new Store(); store.Values[WindowsAutostart.LegacyName] = "old";
        var start = new WindowsAutostart(store, @"D:\app\HaloBattery.exe", []);
        Assert.Equal("autostart entry migrated from BatteryTray", start.RepairAtStartup());
        Assert.Equal(new[] { "write:HaloBattery", "delete:BatteryTray" }, store.Changes);
        // halo_battery.pyw: a current entry, including another copy's path, survives the migration pass.
        store.Values[WindowsAutostart.AppName] = "chosen --option"; store.Values[WindowsAutostart.LegacyName] = "old";
        Assert.NotNull(start.RepairAtStartup());
        Assert.Equal("chosen --option", store.Values[WindowsAutostart.AppName]);
    }
    [Theory]
    [InlineData(false, false, false, true)]  // The user's own %APPDATA% profile.
    [InlineData(true, false, false, false)]  // Demo.
    [InlineData(false, true, false, false)]  // Explicit --profile-dir: an observer or the restart after an update.
    [InlineData(false, false, true, false)]  // Portable folder: its settings are not moved over by themselves.
    public void StartupSettingsMigrationRunsOnlyForTheUsersOwnAppDataProfile(bool demo, bool explicitProfile, bool portable, bool migrates)
    {
        string root = Path.Combine(Path.GetTempPath(), "halo-startup-repair-" + Guid.NewGuid().ToString("N"));
        try
        {
            string appData = Path.Combine(root, "AppData"), data = Path.Combine(root, portable ? "PortableApp" : Path.Combine("AppData", "HaloBattery"));
            Directory.CreateDirectory(Path.Combine(appData, "BatteryTray")); Directory.CreateDirectory(data);
            File.WriteAllText(Path.Combine(appData, "BatteryTray", "config.json"), "{\"low\":35}");
            var paths = new HaloBattery.Core.Config.AppPaths(Path.Combine(root, "PortableApp"), data, appData, portable, portable, explicitProfile);
            var config = new HaloBattery.Core.Config.ConfigStore(paths.ConfigPath);
            string? result = TrayStartupRepair.MigrateSettings(paths, demo, config);
            Assert.Equal(migrates, result is not null);
            Assert.Equal(migrates, File.Exists(paths.ConfigPath));
            if (migrates) Assert.Equal(35, config.Load()["low"]!.GetValue<int>());
            Assert.True(File.Exists(Path.Combine(appData, "BatteryTray", "config.json"))); // The source is never removed.
            // Without an %APPDATA% root there is nowhere to look, and no relative path is probed.
            Assert.Null(TrayStartupRepair.MigrateSettings(paths with { AppDataDirectory = "" }, false, new(Path.Combine(root, "other", "config.json"))));
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }
    [Theory]
    [InlineData(false, false, true)]
    [InlineData(true, false, false)]
    [InlineData(false, true, false)]
    public void StartupAutostartRepairNeverRunsForADemoOrAnExplicitProfile(bool demo, bool explicitProfile, bool repairs)
    {
        var store = new Store(); store.Values[WindowsAutostart.AppName] = "\"D:\\gone\\HaloBattery.exe\""; store.Values[WindowsAutostart.LegacyName] = "old";
        var start = new WindowsAutostart(store, @"E:\Tools\HB\HaloBattery.exe", [], fileExists: _ => false);
        var paths = new HaloBattery.Core.Config.AppPaths(@"E:\Tools\HB", @"E:\profile", @"E:\appdata", false, false, explicitProfile);
        Assert.Equal(repairs, TrayStartupRepair.RepairAutostart(paths, demo, start) is not null);
        Assert.Equal(repairs, store.Changes.Count != 0);
    }
    [Fact]
    public void TrayStartupMigratesSettingsBeforeTheFirstLoadAndLogsBothRepairsToTheLogFile()
    {
        // Call order and the log sink are the only facts not reachable through TrayStartupRepair.
        string source = File.ReadAllText(Path.Combine(RepositoryRoot(), "src", "HaloBattery.Tray", "Shell", "TrayApplication.cs"));
        int migrate = source.IndexOf("TrayStartupRepair.MigrateSettings(", StringComparison.Ordinal);
        // Read after the migration: a migrated profile counts as existing for What's New.
        int existed = source.IndexOf("profileConfigExisted = File.Exists(", StringComparison.Ordinal);
        int load = source.IndexOf("configStore.Load(", StringComparison.Ordinal);
        int repair = source.IndexOf("TrayStartupRepair.RepairAutostart(", StringComparison.Ordinal);
        Assert.True(migrate >= 0 && migrate < existed && existed < load && load < repair);
        foreach (int call in new[] { migrate, repair })
            Assert.Contains("LogInfo(\"startup \"", source[call..source.IndexOf('\n', call)], StringComparison.Ordinal);
    }
    private static string RepositoryRoot([System.Runtime.CompilerServices.CallerFilePath] string source = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(source)!, "..", ".."));
    [Fact]
    public void DisablingPropagatesDenialAndPreservesCurrentValue()
    {
        var store = new Store { DenyDelete = true }; store.Values[WindowsAutostart.AppName] = "chosen";
        var start = new WindowsAutostart(store, @"D:\app\tray.exe", []);
        Assert.Throws<UnauthorizedAccessException>(() => start.SetEnabled(false));
        Assert.Equal("chosen", store.Values[WindowsAutostart.AppName]);
    }
}
