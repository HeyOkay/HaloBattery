using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Config;
using HaloBattery.Core.History;
using HaloBattery.Tray.Notifications;
using HaloBattery.Tray.Shell;

namespace HaloBattery.Tests;

// Synthetic 1.18 writer-shaped fixtures, NOT a user's captured profile.
// Keys and conversion rules come from halo_battery.pyw DEFAULTS/load_config/
// migrate_device_keys and the historical history writer; the fixtures below are self-contained.
// Inline fixtures avoid new resources, packages and project-file changes.
public sealed class Phase4ProfileCompatibilityTests : IDisposable
{
    private const double Now = 1730000000;
    private const string OldKey = "legacy-device", NewKey = "current-device";
    private static readonly string[] DeviceMaps = ["names", "hidden", "icons", "lows", "controller_brands", "controller_colors", "custom_icons"];
    private const string Config118 = """
    {
      "language":"ru","interval":45,"low":20,"full_alert":true,
      "low_sound":true,"notify":true,"bluetooth":false,"badges":true,
      "animation":false,"icon_theme":"topbar","update_check":false,
      "fluent_menu":true,"playstation_full_mode":false,
      "disabled_providers":["razer","future-provider"],"time_left":true,
      "percent_in_icon":false,"custom_icons":{"legacy-device":"aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa"},
      "ring_style":"classic","filled_icons":true,"quiet_fullscreen":true,
      "keep_disconnected":true,"status_file":true,
      "names":{"legacy-device":"Контроллер 🎮","notify-device":"Рабочая мышь","literal":"NaN"},
      "hidden":{"legacy-device":"Контроллер 🎮"},"icons":{"legacy-device":"gamepad"},
      "lows":{"legacy-device":0,"notify-device":10},
      "controller_brands":{"legacy-device":"xbox"},"controller_colors":{"legacy-device":true},
      "last_version":"1.18.0","last_channel":"stable","update_last":1729990000,
      "update_repo":"HeyOkay/HaloBattery","update_latest":"1.18.0",
      "update_url":"https://example.invalid/release","update_notified":"1.18.0",
      "update_from":"1.17.0","update_target":"1.18.0","update_staging":"D:\\fixture-only",
      "whats_new":false,"whats_new_notes":{"version":"1.18.0","notes":"Сохранённые заметки","url":"https://example.invalid/notes","date":"2026-12-01"},
      "future_extension":{"opaque":[null,true,"Infinity",123456789012345678901234567890]}
    }
    """;
    private const string History118 = """
    {"devices":{"legacy-device":{"use":1800.0,"last":1729999999.0,"seen":1730000000.0,"samples":[[0.0,80],[600.0,79],[1200.0,78],[1800.0,77]]}}}
    """;
    private readonly string directory = Path.Combine(Path.GetTempPath(), "halo-phase4-profile-" + Guid.NewGuid().ToString("N"));
    private string ConfigPath => Path.Combine(directory, "config.json");
    private string HistoryPath => Path.Combine(directory, "history.json");
    private sealed class Clock : IClock { public double UnixSeconds { get; set; } = Now; }
    private sealed class UserState : IUserNotificationState { public bool FullscreenAppRunning() => false; }
    public Phase4ProfileCompatibilityTests() => Directory.CreateDirectory(directory);
    public void Dispose() => Directory.Delete(directory, recursive: true);
    private void Write(string path, string value) => File.WriteAllText(path, value, new UTF8Encoding(false));
    private JsonObject Load118()
    {
        Write(ConfigPath, Config118);
        return new ConfigStore(ConfigPath).Load();
    }

    [Fact]
    public void Complete118ConfigRoundTripsAllKnownMapsUpdaterAndUnknownExtensionFields()
    {
        var expected = JsonNode.Parse(Config118)!.AsObject();
        Assert.False(expected.ContainsKey("update_auto")); // The1.18 fixture remains unchanged.
        expected["update_auto"] = false; // Explicit opt-in defaults added since 1.18: Python #631 ...
        expected["enabled_providers"] = new JsonArray(); // ... and the opt-in device types (#40, Python #699).
        expected["display_mode"] = "tray"; // 2.1.0 widget settings: a 1.18 profile keeps the tray.
        expected["widget_display"] = "one_ring";
        expected["widget_size"] = "medium";
        expected["widget_caption"] = false;
        expected["widget_animation"] = "trace";
        expected["widget_order"] = new JsonArray();
        expected["hide_disconnected"] = false; // Added after 2.1.0: a 1.18 profile keeps showing disconnected devices.
        expected["notify_connected"] = false;
        expected["notify_charging"] = true;
        expected["notify_critical"] = true;
        expected["critical_alert_at"] = 5;
        expected["notification_style"] = "capsule";
        expected["notification_fullscreen"] = "overlay";
        expected["notification_game_solid"] = false;
        expected["notification_corner"] = "top_right";
        expected["notification_monitor"] = "primary";
        expected["notification_focus_assist"] = true;
        expected["notification_history"] = true;
        expected["separate_tray_icons"] = false; // #447: opt-in; a 1.18 profile keeps one shared preference.
        var loaded = Load118();
        // The notification settings already on pre-release plus #897's separate_tray_icons and #923's hide_disconnected.
        Assert.Equal(43, ConfigStore.CreateDefaults().Count);
        Assert.False(ConfigStore.CreateDefaults()["update_auto"]!.GetValue<bool>());
        foreach (var key in ConfigStore.CreateDefaults().Select(p => p.Key))
            Assert.True(JsonNode.DeepEquals(expected[key], loaded[key]), key);
        Assert.Equal(expected.Count, loaded.Count);
        var preferences = new TrayPreferences(loaded);
        var device = new DeviceStatus(OldKey, "Hardware pad", 77, Kind: "gamepad");
        Assert.Equal("Контроллер 🎮", preferences.Name(device));
        Assert.True(preferences.Hidden(OldKey));
        Assert.Equal(0, preferences.Low(device));
        Assert.Equal("gamepad", preferences.Kind(device));
        // The experimental earbud readers stay off until turned on (#40, #663).
        Assert.Equal(new[] { "airpods", "fastpair", "future-provider", "huawei_buds", "razer" }, preferences.Disabled.OrderBy(x => x, StringComparer.Ordinal));
        Assert.True(preferences.Flag("low_sound"));
        Assert.True(new ConfigStore(ConfigPath).Save(loaded));
        var reloaded = new ConfigStore(ConfigPath).Load();
        Assert.True(JsonNode.DeepEquals(expected, reloaded));
        using var strict = JsonDocument.Parse(File.ReadAllText(ConfigPath));
        Assert.Equal("123456789012345678901234567890", strict.RootElement.GetProperty("future_extension").GetProperty("opaque")[3].GetRawText());
        Assert.False(File.Exists(ConfigPath + ".tmp"));
    }

    [Fact]
    public void ApprovedV2TolerancesKeepLegacyMapsAndLiteralNamesWhileWritingStrictJson()
    {
        Write(ConfigPath, "\uFEFF{/* hand edit */\"interval\":\"45\",\"low\":\"10\",\"notify\":false,\"names\":{\"a\":\"NaN\",\"b\":\"Infinity\"},\"future_extension\":[NaN,Infinity,-Infinity,],}");
        var store = new ConfigStore(ConfigPath); var loaded = store.Load();
        Assert.Equal(45, loaded["interval"]!.GetValue<int>());
        Assert.Equal(10, loaded["low"]!.GetValue<int>());
        Assert.False(loaded["notify"]!.GetValue<bool>());
        Assert.Equal("NaN", loaded["names"]!["a"]!.GetValue<string>());
        Assert.Equal("Infinity", loaded["names"]!["b"]!.GetValue<string>());
        Assert.All(loaded["future_extension"]!.AsArray(), value => Assert.Null(value));
        Assert.False(File.Exists(ConfigPath + ".bad"));
        Assert.True(store.Save(loaded));
        using var strict = JsonDocument.Parse(File.ReadAllBytes(ConfigPath));
        Assert.All(strict.RootElement.GetProperty("future_extension").EnumerateArray(), value => Assert.Equal(JsonValueKind.Null, value.ValueKind));
        Assert.False(File.ReadAllBytes(ConfigPath).AsSpan().StartsWith(Encoding.UTF8.GetPreamble()));
    }

    [Fact]
    public void WrongKnownTypesFallBackWithoutLosingMalformedOptionalMapsOrOtherSettings()
    {
        Write(ConfigPath, """{"language":"zh_TW","interval":true,"low":101,"notify":"false","full_alert":0,"disabled_providers":"razer","custom_icons":{"a":"NOT-A-HASH"},"names":{"a":42},"hidden":{"a":false},"lows":{"a":"9"},"update_notified":"1.18.0","future_extension":{"retained":true}}""");
        var store = new ConfigStore(ConfigPath); var loaded = store.Load();
        Assert.Equal("en", loaded["language"]!.GetValue<string>());
        Assert.Equal(15, loaded["interval"]!.GetValue<int>());
        Assert.Equal(20, loaded["low"]!.GetValue<int>());
        Assert.True(loaded["notify"]!.GetValue<bool>());
        Assert.True(loaded["full_alert"]!.GetValue<bool>());
        Assert.Empty(loaded["disabled_providers"]!.AsArray());
        Assert.Empty(loaded["custom_icons"]!.AsObject());
        var preferences = new TrayPreferences(loaded); var device = new DeviceStatus("a", "Hardware", Kind: "mouse");
        Assert.Equal("Hardware", preferences.Name(device));
        Assert.True(preferences.Hidden("a"));
        Assert.Equal(20, preferences.Low(device));
        Assert.True(store.Save(loaded));
        var reloaded = store.Load();
        Assert.Equal(42, reloaded["names"]!["a"]!.GetValue<int>());
        Assert.Equal("1.18.0", reloaded["update_notified"]!.GetValue<string>());
        Assert.True(reloaded["future_extension"]!["retained"]!.GetValue<bool>());
    }

    [Fact]
    public void ExplicitIsolatedProfileAndReadOnlyObserversNeverRewrite118Files()
    {
        Write(ConfigPath, Config118); Write(HistoryPath, History118);
        var beforeConfig = File.ReadAllBytes(ConfigPath); var beforeHistory = File.ReadAllBytes(HistoryPath);
        var paths = ProfileResolver.Resolve(new ProfileOptions
        {
            ExecutableDirectory = Path.Combine(directory, "synthetic-app"), HomeDirectory = directory,
            AppDataDirectory = Path.Combine(directory, "synthetic-appdata"), WorkingDirectory = directory,
            Arguments = ["--profile-dir", directory], WritableProbe = _ => throw new InvalidOperationException("Explicit profile must not probe another location")
        });
        Assert.True(paths.ExplicitProfile); Assert.Equal(ConfigPath, paths.ConfigPath); Assert.Equal(HistoryPath, paths.HistoryPath);
        var store = new ConfigStore(paths.ConfigPath, () => false); var loaded = store.Load();
        Assert.False(store.Save(loaded));
        var history = new BatteryHistory(paths.HistoryPath, new Clock(), () => false); history.Load();
        history.Record(OldKey, 76, false, true, Now); history.Save(true);
        Assert.True(history.Dirty);
        Assert.Equal(beforeConfig, File.ReadAllBytes(ConfigPath)); Assert.Equal(beforeHistory, File.ReadAllBytes(HistoryPath));
        Assert.False(File.Exists(ConfigPath + ".tmp")); Assert.False(File.Exists(HistoryPath + ".tmp"));
    }

    [Fact]
    public void LegacyHistoryKeepsEtaAcrossRestartWithoutCountingProcessDowntime()
    {
        Write(HistoryPath, History118); var original = File.ReadAllBytes(HistoryPath); var clock = new Clock();
        var history = new BatteryHistory(HistoryPath, clock); history.Load();
        Assert.False(history.Dirty); Assert.Null(history.SnapshotJson()["devices"]![OldKey]!["last"]);
        Assert.Equal(1d / 600, history.Rate(OldKey)!.Value, 12);
        Assert.Equal(46200, history.SecondsLeft(OldKey, 77)!.Value, 8);
        history.Save(true); Assert.Equal(original, File.ReadAllBytes(HistoryPath));
        history.Record(OldKey, 77, false, true, Now + 86400);
        Assert.Equal(1800, history.SnapshotJson()["devices"]![OldKey]!["use"]!.GetValue<double>());
        history.Record(OldKey, 76, false, true, Now + 87000); clock.UnixSeconds = Now + 87000; history.Save(true);
        Assert.False(history.Dirty); Assert.False(File.Exists(HistoryPath + ".tmp"));
        var restarted = new BatteryHistory(HistoryPath, clock); restarted.Load();
        Assert.Null(restarted.SnapshotJson()["devices"]![OldKey]!["last"]);
        Assert.Equal(2400, restarted.SnapshotJson()["devices"]![OldKey]!["use"]!.GetValue<double>());
        Assert.Equal(45600, restarted.SecondsLeft(OldKey, 76)!.Value, 8);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ProvenDeviceAliasMovesEveryPersistedMapAndHistoryWithCurrentChoicesWinning(bool currentExists)
    {
        var loaded = Load118(); Write(HistoryPath, History118); var history = new BatteryHistory(HistoryPath, new Clock()); history.Load();
        var current = JsonNode.Parse("""{"names":"Current name","hidden":"Current hidden name","icons":"keyboard","lows":5,"controller_brands":"nintendo","controller_colors":false,"custom_icons":"bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb"}""")!.AsObject();
        var expected = new Dictionary<string, JsonNode?>();
        foreach (string field in DeviceMaps)
        {
            var map = loaded[field]!.AsObject();
            if (currentExists) map[NewKey] = current[field]!.DeepClone();
            expected[field] = (currentExists ? current[field] : map[OldKey])!.DeepClone();
        }
        if (currentExists) history.LoadJson("""{"devices":{"current-device":{"use":0,"seen":1730000000,"samples":[[0,42]]}}}""");
        var expectedHistory = history.SnapshotJson()["devices"]![currentExists ? NewKey : OldKey]!.DeepClone();
        var aliases = new Dictionary<string, string> { [OldKey] = NewKey };
        Assert.True(DeviceKeyMigration.Apply(loaded, aliases)); Assert.True(history.MigrateDeviceKeys(aliases));
        Assert.True(new ConfigStore(ConfigPath).Save(loaded)); history.Save(true);
        var reloaded = new ConfigStore(ConfigPath).Load(); var restarted = new BatteryHistory(HistoryPath, new Clock()); restarted.Load();
        foreach (string field in DeviceMaps)
        {
            Assert.False(reloaded[field]!.AsObject().ContainsKey(OldKey));
            Assert.True(JsonNode.DeepEquals(expected[field], reloaded[field]![NewKey]), field);
        }
        Assert.False(restarted.SnapshotJson()["devices"]!.AsObject().ContainsKey(OldKey));
        Assert.True(JsonNode.DeepEquals(expectedHistory, restarted.SnapshotJson()["devices"]![NewKey]));
        Assert.False(DeviceKeyMigration.Apply(reloaded, aliases)); Assert.False(restarted.MigrateDeviceKeys(aliases));
    }

    [Theory]
    [InlineData(5183999, true)]
    [InlineData(5184000, false)]
    public void LegacyHistoryPrunesOnlyAtTheExistingSixtyDayBoundary(int age, bool retained)
    {
        var saved = JsonNode.Parse(History118)!; saved["devices"]![OldKey]!["seen"] = Now - age;
        Write(HistoryPath, saved.ToJsonString()); var original = File.ReadAllBytes(HistoryPath);
        var history = new BatteryHistory(HistoryPath, new Clock()); history.Load();
        Assert.Equal(retained, history.SnapshotJson()["devices"]!.AsObject().ContainsKey(OldKey));
        history.Save(true); Assert.Equal(original, File.ReadAllBytes(HistoryPath)); Assert.False(history.Dirty);
    }

    [Fact]
    public void ApprovedNonfiniteHistorySanitationKeepsGoodSamplesAndRejectsPoisonedEntries()
    {
        Write(HistoryPath, """{/* approved edit tolerance */"devices":{"good":{"use":NaN,"seen":1730000000,"samples":[["0","80"],["1800",77.9]],},"null-use":{"use":null},"bad-sample":{"samples":[[Infinity,80]]},"bad-seen":{"seen":Infinity},},}""");
        var history = new BatteryHistory(HistoryPath, new Clock()); history.Load(); var devices = history.SnapshotJson()["devices"]!.AsObject();
        Assert.Equal(new[] { "good" }, devices.Select(p => p.Key));
        Assert.Equal(0, devices["good"]!["use"]!.GetValue<double>());
        Assert.Equal(77, devices["good"]!["samples"]![1]![1]!.GetValue<int>());
        Assert.Equal(1d / 600, history.Rate("good")!.Value, 12);
        history.Record("good", 76, false, true, Now); history.Save(true);
        using var strict = JsonDocument.Parse(File.ReadAllBytes(HistoryPath));
        Assert.Single(strict.RootElement.GetProperty("devices").EnumerateObject());
    }

    [Theory]
    [InlineData("{broken")]
    [InlineData("[]")]
    public void DamagedConfigIsPreservedSeparatelyWithoutTouchingLegacyHistory(string damaged)
    {
        Write(ConfigPath, damaged); Write(HistoryPath, History118); var configBytes = File.ReadAllBytes(ConfigPath); var historyBytes = File.ReadAllBytes(HistoryPath);
        var store = new ConfigStore(ConfigPath); var loaded = store.Load();
        Assert.True(JsonNode.DeepEquals(ConfigStore.CreateDefaults(), loaded));
        Assert.Equal(configBytes, File.ReadAllBytes(ConfigPath + ".bad")); Assert.Equal(historyBytes, File.ReadAllBytes(HistoryPath));
        Assert.True(store.Save(loaded)); Assert.Equal(configBytes, File.ReadAllBytes(ConfigPath + ".bad"));
    }

    [Fact]
    public void BatteryTrayLegacyMigrationCopiesOnlyConfigBytesAndNeverInventsAHistoryImport()
    {
        string appdata = Path.Combine(directory, "synthetic-appdata"), legacy = Path.Combine(appdata, "BatteryTray"); Directory.CreateDirectory(legacy);
        string source = Path.Combine(legacy, "config.json"), sourceHistory = Path.Combine(legacy, "history.json");
        Write(source, "\uFEFF" + Config118); Write(sourceHistory, History118); var bytes = File.ReadAllBytes(source);
        var store = new ConfigStore(ConfigPath); Assert.True(store.MigrateLegacyConfig(appdata));
        Assert.Equal(bytes, File.ReadAllBytes(ConfigPath)); Assert.Equal(bytes, File.ReadAllBytes(source));
        Assert.False(File.Exists(HistoryPath)); Assert.Equal(History118, File.ReadAllText(sourceHistory));
        Assert.False(store.MigrateLegacyConfig(appdata)); Assert.Equal("1.18.0", store.Load()["last_version"]!.GetValue<string>());
        Assert.Empty(Directory.GetFiles(directory, ".config-migration-*.tmp"));
    }

    [Fact]
    public void PersistedNotificationControlsSurviveButRuntimeAlertContinuityStartsFreshLike118()
    {
        var loaded = Load118(); var before = loaded.ToJsonString(); var preferences = new TrayPreferences(loaded);
        var device = new DeviceStatus("notify-device", "Hardware mouse", 10, Kind: "mouse");
        var options = new NotificationOptions(Low: preferences.Integer("low", 20), FullAlert: preferences.Flag("full_alert", true),
            Notify: preferences.Flag("notify", true), QuietFullscreen: preferences.Flag("quiet_fullscreen", true), Language: "en",
            LowFor: preferences.Low, DisplayName: preferences.Name);
        var delivered = new List<BatteryNotification>(); var first = new BatteryNotificationManager(new UserState(), delivered.Add);
        first.Process(device, options); first.Process(device, options);
        Assert.Equal("low", Assert.Single(delivered).Kind); Assert.Contains("Рабочая мышь", delivered[0].Text);
        var restarted = new BatteryNotificationManager(new UserState(), delivered.Add);
        restarted.Process(device with { Level = 100, Charging = true }, options); Assert.Single(delivered);
        restarted.Process(device with { Level = 90, Charging = true }, options); restarted.Process(device with { Level = 100 }, options);
        Assert.Equal("full", delivered[1].Kind);
        restarted.Process(device, options); Assert.Equal(3, delivered.Count);
        Assert.Equal(before, loaded.ToJsonString());
        Assert.True(new ConfigStore(ConfigPath).Save(loaded));
        var saved = new ConfigStore(ConfigPath).Load(); Assert.Equal("1.18.0", saved["update_notified"]!.GetValue<string>());
        Assert.DoesNotContain("alerted", saved.Select(p => p.Key)); Assert.DoesNotContain("full_state", saved.Select(p => p.Key));
        Assert.DoesNotContain("held", saved.Select(p => p.Key)); Assert.DoesNotContain("low_sound_at", saved.Select(p => p.Key));
    }

    [Fact]
    public void DisabledNotificationAndFullAlertFlagsRemainDisabledAfterReload()
    {
        var loaded = Load118(); loaded["notify"] = false; loaded["full_alert"] = false; loaded["quiet_fullscreen"] = false;
        Assert.True(new ConfigStore(ConfigPath).Save(loaded)); var preferences = new TrayPreferences(new ConfigStore(ConfigPath).Load());
        var delivered = new List<BatteryNotification>(); var manager = new BatteryNotificationManager(new UserState(), delivered.Add);
        var options = new NotificationOptions(FullAlert: preferences.Flag("full_alert", true), Notify: preferences.Flag("notify", true), QuietFullscreen: preferences.Flag("quiet_fullscreen", true));
        Assert.False(options.Notify); Assert.False(options.FullAlert); Assert.False(options.QuietFullscreen);
        manager.Process(new("notify-device", "Mouse", 10), options);
        manager.Process(new("notify-device", "Mouse", 90, true), options); manager.Process(new("notify-device", "Mouse", 100), options);
        Assert.Empty(delivered);
    }
}
