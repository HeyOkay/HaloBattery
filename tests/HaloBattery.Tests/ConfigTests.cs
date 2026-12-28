using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using HaloBattery.Core.Config;

namespace HaloBattery.Tests;

public sealed class ConfigTests : IDisposable
{
    private readonly string directory = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "halo-config-tests-" + Guid.NewGuid().ToString("N"));
    private string ConfigPath => System.IO.Path.Combine(directory, "config.json");

    public ConfigTests() => Directory.CreateDirectory(directory);
    public void Dispose() => Directory.Delete(directory, recursive: true);
    private ConfigStore Store(Func<bool>? writer = null) => new(ConfigPath, writer);
    private void Put(string text) => File.WriteAllText(ConfigPath, text, new UTF8Encoding(false));
    [Theory]
    [InlineData("{}", true)]
    [InlineData("{\"update_check\":true}", true)]
    [InlineData("{\"update_check\":false}", false)]
    public void UpdateChecksDefaultOnWithoutOverwritingAnExplicitPreference(string json, bool enabled)
    {
        Put(json);
        var config = Store().Load();
        Assert.Equal(enabled, config["update_check"]!.GetValue<bool>());
        Assert.False(config["update_auto"]!.GetValue<bool>());
    }
    [Fact]
    public void DefaultsAreCompleteValidAndOwnTheirMutableMaps()
    {
        var first = ConfigStore.CreateDefaults();
        // The notification settings already on pre-release plus #897's separate_tray_icons and #923's hide_disconnected.
        Assert.Equal(43, first.Count);
        Assert.True(first["update_check"]!.GetValue<bool>());
        Assert.False(first["update_auto"]!.GetValue<bool>());
        Assert.False(first["notify_connected"]!.GetValue<bool>());
        Assert.True(first["notify_charging"]!.GetValue<bool>());
        Assert.True(first["notify_critical"]!.GetValue<bool>());
        Assert.True(first["notification_history"]!.GetValue<bool>());
        Assert.Equal(5, first["critical_alert_at"]!.GetValue<int>());
        foreach (var item in first)
        {
            Assert.True(ConfigStore.IsValidSetting(item.Key, item.Value), item.Key);
        }

        Assert.Equal(15, first["interval"]!.GetValue<int>());
        Assert.Equal(20, first["low"]!.GetValue<int>());
        Assert.Equal("en", first["language"]!.GetValue<string>());
        Assert.Equal("thin", first["ring_style"]!.GetValue<string>());
        first["custom_icons"]!["mouse"] = new string ('a', 64);
        ((JsonArray)first["disabled_providers"]!).Add("razer");
        ((JsonArray)first["enabled_providers"]!).Add("airpods");
        var second = ConfigStore.CreateDefaults();
        Assert.Empty((JsonObject)second["custom_icons"]!);
        Assert.Empty((JsonArray)second["disabled_providers"]!);
        Assert.Empty((JsonArray)second["enabled_providers"]!);
    }

    [Theory]
    [InlineData("top_left")]
    [InlineData("top_center")]
    [InlineData("top_right")]
    [InlineData("bottom_left")]
    [InlineData("bottom_center")]
    [InlineData("bottom_right")]
    public void CapsulePositionSurvivesRestart(string position)
    {
        Assert.True(ConfigStore.IsValidSetting("notification_corner", JsonValue.Create(position)));
        var config = ConfigStore.CreateDefaults();
        config["notification_corner"] = position;
        Assert.True(Store().Save(config));
        Assert.Equal(position, Store().Load()["notification_corner"]!.GetValue<string>());
    }

    [Fact]
    public void NotificationSettingsRoundTripAndRejectInvalidOptions()
    {
        Put("""
            { "notification_style":"windows", "notification_fullscreen":"defer",
              "notification_corner":"bottom_left", "notification_monitor":"active",
              "notification_focus_assist":false, "notification_history":false, "notification_game_solid":true,
              "notify_connected":true, "notify_charging":false, "notify_critical":false, "critical_alert_at":8 }
            """);
        var saved = JsonNode.Parse(File.ReadAllText(ConfigPath))!.AsObject();
        var config = Store().Load();
        Assert.True(Store().Save(config));
        var loaded = Store().Load();
        foreach (var item in saved)
            Assert.True(JsonNode.DeepEquals(item.Value, loaded[item.Key]), item.Key);
        Put("""
            { "notification_style":false, "notification_fullscreen":"always",
              "notify_charging":"false", "notify_critical":0, "notification_history":null,
              "notification_corner":null, "notification_monitor":2, "critical_alert_at":0 }
            """);
        loaded = Store().Load();
        foreach (var item in saved)
            Assert.True(JsonNode.DeepEquals(ConfigStore.CreateDefaults()[item.Key], loaded[item.Key]), item.Key);
        Assert.False(ConfigStore.IsValidSetting("notification_corner", JsonValue.Create("center")));
        Assert.False(ConfigStore.IsValidSetting("critical_alert_at", JsonValue.Create("5")));
        Assert.False(ConfigStore.IsValidSetting("critical_alert_at", JsonValue.Create(101)));
    }

    [Theory]
    [InlineData("5", 5)]
    [InlineData("3600", 3600)]
    [InlineData("\"45\"", 45)]
    [InlineData("4", 60)]
    [InlineData("3601", 60)]
    [InlineData("60.0", 60)]
    [InlineData("\"60.0\"", 60)]
    [InlineData("true", 60)]
    [InlineData("null", 60)]
    [InlineData("9999999999999999999999999999999999999", 60)]
    [InlineData("NaN", 60)]
    [InlineData("Infinity", 60)]
    [InlineData("\"NaN\"", 60)]
    public void IntervalValidationAndApprovedStringNumbers(string value, int expected)
    {
        Put("{\"interval\":" + value + ",\"badges\":false}");
        var config = Store().Load();
        // Preserve existing theory names/arguments: expected=60 denotes the old
        // fallback for invalid tokens, not an explicit valid 60-second choice.
        if(expected==60)Assert.False(ConfigStore.IsValidSetting("interval",TolerantJson.Parse(value)));
        Assert.Equal(expected==60?15:expected, config["interval"]!.GetValue<int>());
        Assert.False(config["badges"]!.GetValue<bool>());
        Assert.False(File.Exists(ConfigPath + ".bad"));
    }

    [Theory]
    [InlineData("0", 0)]
    [InlineData("100", 100)]
    [InlineData("101", 20)]
    [InlineData("-1", 20)]
    [InlineData("false", 20)]
    [InlineData("\"100\"", 100)]
    public void LowThresholdKeepsInclusiveBounds(string value, int expected)
    {
        Put("{\"low\":" + value + "}");
        Assert.Equal(expected, Store().Load()["low"]!.GetValue<int>());
    }

    [Fact]
    public void BooleanValidationDoesNotCoerceNumbersOrStrings()
    {
        foreach (var item in ConfigStore.CreateDefaults().Where(p => p.Value is JsonValue v && v.TryGetValue<bool>(out _)))
        {
            foreach (var invalid in new[]
            {
                "1",
                "0",
                "\"true\"",
                "null",
                "[]"

            }

            )
            {
                Assert.False(ConfigStore.IsValidSetting(item.Key, TolerantJson.Parse(invalid)));
            }
        }
    }

    [Fact]
    public void SpecialSettingsFollowSourceShapesAndCodepointLimits()
    {
        Assert.True(ConfigStore.IsValidSetting("language", JsonValue.Create("zh-TW")));
        Assert.False(ConfigStore.IsValidSetting("language", JsonValue.Create("zh_TW")));
        Assert.False(ConfigStore.IsValidSetting("ring_style", JsonValue.Create("bold")));
        Assert.True(ConfigStore.IsValidSetting("icon_theme", JsonValue.Create("")));
        Assert.True(ConfigStore.IsValidSetting("disabled_providers", TolerantJson.Parse("[1,null,\"future-provider\"]")));
        Assert.False(ConfigStore.IsValidSetting("disabled_providers", JsonValue.Create("razer")));
        var map = new JsonObject
        {
            [string.Concat(Enumerable.Repeat("🎮", 512))] = new string ('a', 64)
        };
        Assert.True(ConfigStore.IsValidSetting("custom_icons", map));
        map["bad"] = new string ('A', 64);
        Assert.False(ConfigStore.IsValidSetting("custom_icons", map));
        Assert.False(ConfigStore.IsValidSetting("custom_icons", new JsonObject { [""] = new string ('a', 64) }));
        var oversized = new JsonObject();
        for (var i = 0; i < 1025; i++)
        {
            oversized[i.ToString()] = new string ('f', 64);
        }

        Assert.False(ConfigStore.IsValidSetting("custom_icons", oversized));
    }

    [Fact]
    public void TolerantParsingIsLexicalAndPreservesHugeIntegersAndLiteralNames()
    {
        const string huge = "123456789012345678901234567890123456789012345678901234567890";
        var input = "\uFEFF{/* Infinity NaN */\"future\":[NaN,Infinity,-Infinity,1e9999,{\"huge\":" + huge + "}],// -Infinity\n\"names\":{\"key\":\"NaN\",\"other\":\"Infinity\",\"escape\":\"a\\\"NaN\"},\"low\":1,\"low\":2,}";
        var result = (JsonObject)TolerantJson.Parse(input)!;
        var values = (JsonArray)result["future"]!;
        Assert.All(values.Take(4), value => Assert.Null(value));
        Assert.Equal(huge, values[4]!["huge"]!.ToJsonString());
        Assert.Equal("NaN", result["names"]!["key"]!.GetValue<string>());
        Assert.Equal("Infinity", result["names"]!["other"]!.GetValue<string>());
        Assert.Equal("a\"NaN", result["names"]!["escape"]!.GetValue<string>());
        Assert.Equal(2, result["low"]!.GetValue<int>());
        using var strict = JsonDocument.Parse(TolerantJson.Serialize(result));
        Assert.Equal(huge, strict.RootElement.GetProperty("future")[4].GetProperty("huge").GetRawText());
    }

    [Theory]
    [InlineData("[NaNfoo]")]
    [InlineData("[+Infinity]")]
    [InlineData("[nullInfinity]")]
    [InlineData("{NaN:1}")]
    [InlineData("[NaN]junk")]
    [InlineData("[/* unclosed")]
    public void NonfiniteCompatibilityDoesNotRepairOtherMalformedJson(string input)
    {
        // JsonDocument promises JsonException; its internal reader may throw a derived JsonReaderException.
        Assert.ThrowsAny<JsonException>(() => TolerantJson.Parse(input));
    }

    [Theory]
    [InlineData("NaN")]
    [InlineData("Infinity")]
    [InlineData("-Infinity")]
    [InlineData("quote\" // Infinity")]
    [InlineData("backslash\\")]
    [InlineData("/* NaN */")]
    [InlineData("line\nInfinity")]
    public void BareLiteralSanitationDoesNotModifyQuotedKeysOrValues(string literal)
    {
        var quoted = new JsonObject
        {
            [literal] = literal
        }.ToJsonString();
        var parsed = (JsonObject)TolerantJson.Parse(quoted[..^1] + ",\"bad\":NaN}")!;
        Assert.Equal(literal, parsed[literal]!.GetValue<string>());
        Assert.Null(parsed["bad"]);
    }

    [Fact]
    public void ReadOptionsDeclareApprovedTolerancesWhileWriterRemainsStrict()
    {
        var options = TolerantJson.ReadOptions;
        Assert.True(options.AllowTrailingCommas);
        Assert.Equal(JsonCommentHandling.Skip, options.ReadCommentHandling);
        Assert.True(options.NumberHandling.HasFlag(System.Text.Json.Serialization.JsonNumberHandling.AllowReadingFromString));
        Assert.True(options.NumberHandling.HasFlag(System.Text.Json.Serialization.JsonNumberHandling.AllowNamedFloatingPointLiterals));
        using var strict = JsonDocument.Parse(TolerantJson.Serialize(TolerantJson.Parse("[NaN, /* Infinity */ -Infinity,]")));
        Assert.All(strict.RootElement.EnumerateArray(), value => Assert.Equal(JsonValueKind.Null, value.ValueKind));
    }

    [Fact]
    public void StrictWriteSanitizesRecursivelyWithoutChangingCallerTree()
    {
        var source = new JsonObject
        {
            ["nested"] = new JsonArray(double.NaN, double.PositiveInfinity, float.NegativeInfinity),
            ["name"] = "Infinity",
            ["finite"] = 2.5
        };
        using var strict = JsonDocument.Parse(TolerantJson.Serialize(source));
        Assert.All(strict.RootElement.GetProperty("nested").EnumerateArray(), v => Assert.Equal(JsonValueKind.Null, v.ValueKind));
        Assert.True(double.IsNaN(source["nested"]![0]!.GetValue<double>()));
        Assert.Equal("Infinity", strict.RootElement.GetProperty("name").GetString());
    }

    [Theory]
    [InlineData("")]
    [InlineData("  \n")]
    [InlineData("[]")]
    [InlineData("null")]
    [InlineData("5")]
    [InlineData("\"x\"")]
    [InlineData("{broken")]
    public void DamagedConfigIsPreservedBeforeReturningDefaults(string input)
    {
        Put(input);
        var result = Store().Load();
        Assert.Equal(15, result["interval"]!.GetValue<int>());
        Assert.Equal(input, File.ReadAllText(ConfigPath + ".bad"));
        Assert.False(File.Exists(ConfigPath));
    }

    [Fact]
    public void InvalidUtf8IsPreservedByteExactlyAndBomUtf8IsAccepted()
    {
        byte[] bad = [
            123,
            34,
            120,
            34,
            58,
            34,
            255,
            34,
            125
        ];
        File.WriteAllBytes(ConfigPath, bad);
        Store().Load();
        Assert.Equal(bad, File.ReadAllBytes(ConfigPath + ".bad"));
        File.WriteAllText(ConfigPath, "{\"low\":35}", new UTF8Encoding(true));
        Assert.Equal(35, Store().Load()["low"]!.GetValue<int>());
    }

    [Fact]
    public void FailedQuarantineAndReadOnlyObserverNeverOverwriteDamagedInput()
    {
        Put("{broken");
        Directory.CreateDirectory(ConfigPath + ".bad");
        var detected = 0;
        Store().Load(true, () =>
        {
            detected++;
            return "fr";
        });
        Assert.Equal(0, detected);
        Assert.Equal("{broken", File.ReadAllText(ConfigPath));
        Directory.Delete(ConfigPath + ".bad");
        Store(() => false).Load(true, () =>
        {
            detected++;
            return "fr";
        });
        Assert.Equal(0, detected);
        Assert.False(File.Exists(ConfigPath + ".bad"));
        Assert.False(Store(() => false).Save(ConfigStore.CreateDefaults()));
        Assert.Equal("{broken", File.ReadAllText(ConfigPath));
    }

    [Fact]
    public void LanguageInitializesOnlyWhenRequestedAndAbsentIncludingAfterRecovery()
    {
        var store = Store();
        var calls = 0;
        string Detect()
        {
            calls++;
            return "fr";
        }

        store.Load();
        Assert.False(File.Exists(ConfigPath));
        Assert.Equal("fr", store.Load(true, Detect)["language"]!.GetValue<string>());
        Assert.Equal(1, calls);
        Assert.Equal("fr", store.Load()["language"]!.GetValue<string>());
        Put("{\"language\":\"xx\"}");
        Assert.Equal("en", store.Load(true, Detect)["language"]!.GetValue<string>());
        Assert.Equal(1, calls);
        Put("{broken");
        Assert.Equal("fr", store.Load(true, Detect)["language"]!.GetValue<string>());
        Assert.Equal("{broken", File.ReadAllText(ConfigPath + ".bad"));
        Assert.Equal(2, calls);
    }

    [Fact]
    public void UnknownExtensionDataAndUnicodeRoundTripAsStrictJson()
    {
        Put("{\"future\":{\"id\":9999999999999999999999999999999999999,\"samples\":[NaN,1,]},\"names\":[\"odd\"],\"label\":\"Écouteurs 🎮 日本語\"}");
        var store = Store();
        var loaded = store.Load();
        Assert.True(store.Save(loaded));
        using var strict = JsonDocument.Parse(File.ReadAllBytes(ConfigPath));
        Assert.Equal("9999999999999999999999999999999999999", strict.RootElement.GetProperty("future").GetProperty("id").GetRawText());
        Assert.Null(store.Load()["future"]!["samples"]![0]);
        Assert.IsType<JsonArray>(store.Load()["names"]);
        Assert.Equal("Écouteurs 🎮 日本語", store.Load()["label"]!.GetValue<string>());
        Assert.False(File.Exists(ConfigPath + ".tmp"));
        Assert.False(File.ReadAllBytes(ConfigPath).Take(3).SequenceEqual(new byte[]
        {
            239,
            187,
            191
        }));
    }

    [Fact]
    public void FailedSaveCleansTempAndDoesNotCreateMissingParent()
    {
        var missing = System.IO.Path.Combine(directory, "missing", "config.json");
        Assert.False(new ConfigStore(missing).Save(ConfigStore.CreateDefaults()));
        Assert.False(Directory.Exists(System.IO.Path.GetDirectoryName(missing)));
        Directory.CreateDirectory(ConfigPath);
        Assert.False(Store().Save(ConfigStore.CreateDefaults()));
        Assert.True(Directory.Exists(ConfigPath));
        Assert.False(File.Exists(ConfigPath + ".tmp"));
    }

    [Fact]
    public async Task ConcurrentStoresShareOneCompleteSaveTransaction()
    {
        await Task.WhenAll(Enumerable.Range(0, 30).Select(i => Task.Run(() =>
        {
            var config = ConfigStore.CreateDefaults();
            config["low"] = i;
            Assert.True(Store().Save(config));
        })));
        Assert.InRange(Store().Load()["low"]!.GetValue<int>(), 0, 29);
        Assert.False(File.Exists(ConfigPath + ".tmp"));
    }

    [Theory]
    [InlineData(0x0409, "en")]
    [InlineData(0x040c, "fr")]
    [InlineData(0x0407, "de")]
    [InlineData(0x0416, "pt")]
    [InlineData(0x0415, "pl")]
    [InlineData(0x040a, "es")]
    [InlineData(0x0411, "ja")]
    [InlineData(0x043f, "kk")]
    [InlineData(0x0422, "uk")]
    [InlineData(0x0419, "ru")]
    [InlineData(0x0404, "zh-TW")]
    [InlineData(0x0c04, "zh-TW")]
    [InlineData(0x0804, "zh-CN")]
    [InlineData(0x1004, "zh-CN")]
    [InlineData(0x0410, "en")]
    [InlineData(0, "en")]
    public void WindowsUiLanguageMappingUsesInjectedLangIdWithoutNativeCalls(int id, string expected) => Assert.Equal(expected, ConfigStore.DetectSystemLanguage(() => id));
    [Fact]
    public void NativeLanguageApiUnavailableFallsBackWithoutThrowing() => Assert.Equal("en", ConfigStore.DetectSystemLanguage(() => throw new EntryPointNotFoundException()));
    [Fact]
    public void LegacyMigrationCopiesBytesOnlyOnceWithoutRemovingSource()
    {
        var legacy = System.IO.Path.Combine(directory, "BatteryTray", "config.json");
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(legacy)!);
        byte[] original = [
            239,
            187,
            191,
            ..Encoding.UTF8.GetBytes("{\"future\":\"日本語\",\"low\":15}")
        ];
        File.WriteAllBytes(legacy, original);
        var store = Store();
        Assert.True(store.MigrateLegacyConfig(directory));
        Assert.Equal(original, File.ReadAllBytes(ConfigPath));
        Assert.Equal(original, File.ReadAllBytes(legacy));
        Put("{\"low\":35}");
        Assert.False(store.MigrateLegacyConfig(directory));
        Assert.Equal(35, store.Load()["low"]!.GetValue<int>());
        Assert.Empty(Directory.GetFiles(directory, ".config-migration-*.tmp"));
    }
}
