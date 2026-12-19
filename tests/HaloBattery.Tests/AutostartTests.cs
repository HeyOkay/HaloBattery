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
        var store = new Store(); var start = new WindowsAutostart(store, @"D:\app\tray.exe", []);
        Assert.False(start.RefreshEnabled()); store.Values[WindowsAutostart.AppName] = "old";
        Assert.True(start.RefreshEnabled()); Assert.False(start.RefreshEnabled());
        store.Values[WindowsAutostart.AppName] = "  " + store.Values[WindowsAutostart.AppName].ToUpperInvariant() + "  ";
        Assert.False(start.RefreshEnabled()); Assert.Single(store.Changes);
    }
    [Fact]
    public void StartupRepairRepointsAnEnabledEntryLeftAtAMovedCopy()
    {
        var store = new Store(); store.Values[WindowsAutostart.AppName] = "\"D:\\HB\\HaloBattery.exe\"";
        var start = new WindowsAutostart(store, @"E:\Tools\HB\HaloBattery.exe", []);
        Assert.Equal("autostart entry now points at this copy", start.RepairAtStartup());
        Assert.Equal("\"E:\\Tools\\HB\\HaloBattery.exe\"", store.Values[WindowsAutostart.AppName]);
        Assert.Null(start.RepairAtStartup()); Assert.Single(store.Changes);
    }
    [Fact]
    public void StartupRepairLeavesDisabledAutostartOffAndNeverRunsFromATemporaryCopy()
    {
        var store = new Store();
        Assert.Null(new WindowsAutostart(store, @"E:\Tools\HB\HaloBattery.exe", []).RepairAtStartup());
        store.Values[WindowsAutostart.AppName] = "old"; store.Values[WindowsAutostart.LegacyName] = "older";
        Assert.Null(new WindowsAutostart(store, @"D:\temp\unpacked\HaloBattery.exe", [@"D:\TEMP"]).RepairAtStartup());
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
    [Fact]
    public void TrayStartupMigratesLegacySettingsBeforeLoadingAndRepairsAutostartForItsOwnProfileOnly()
    {
        string source = File.ReadAllText(Path.Combine(RepositoryRoot(), "src", "HaloBattery.Tray", "Shell", "TrayApplication.cs"));
        int own = source.IndexOf("bool ownProfile = !options.Demo && !paths.ExplicitProfile;", StringComparison.Ordinal);
        int migrate = source.IndexOf("ownProfile && paths.AppDataDirectory is { Length: > 0 } && configStore.MigrateLegacyConfig(paths.AppDataDirectory)", StringComparison.Ordinal);
        int existed = source.IndexOf("profileConfigExisted = File.Exists(paths.ConfigPath);", StringComparison.Ordinal);
        int load = source.IndexOf("configStore.Load(initializeLanguage: true)", StringComparison.Ordinal);
        int repair = source.IndexOf("if (ownProfile && autostart.RepairAtStartup() is { } repaired)", StringComparison.Ordinal);
        Assert.True(own >= 0 && own < migrate && migrate < existed && existed < load && load < repair);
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
