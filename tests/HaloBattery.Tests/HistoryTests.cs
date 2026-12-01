using System.Text.Json.Nodes;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.History;
using Xunit;

namespace HaloBattery.Tests;

public sealed class HistoryTests
{
    private sealed class Clock : IClock
    {
        public double UnixSeconds { get; set; } = 10000;
    }

    private static void Drain(BatteryHistory h, string key = "mouse")
    {
        for (var i = 0; i <= 10; i++)
        {
            h.Record(key, 80 - i, false, true, 1000 + i * 600);
        }
    }

    [Fact]
    public void SteadyDrainAndPlateauUseActiveTime()
    {
        var h = new BatteryHistory();
        Drain(h);
        Assert.Equal(1d / 600, h.Rate("mouse")!.Value, 12);
        Assert.Equal(42000, h.SecondsLeft("mouse", 70)!.Value, 8);
        var before = h.SecondsLeft("mouse", 70);
        for (var i = 1; i < 20; i++)
        {
            h.Record("mouse", 70, false, true, 7000 + i * 600);
        }

        Assert.True(h.SecondsLeft("mouse", 70) > before);
        Assert.Equal(0, h.SecondsLeft("mouse", 0));
        Assert.Null(h.SecondsLeft("mouse", null));
    }

    [Fact]
    public void ClockClampOfflineAndCoarseReadings()
    {
        var h = new BatteryHistory();
        h.Record("ignored", null, false, true, 0);
        h.Record("coarse", 50, false, true, 0, true);
        Assert.Empty(h.SnapshotJson()["devices"]!.AsObject());
        h.Record("a", 80, false, true, 5000);
        h.Record("a", 79, false, true, 4000);
        h.Record("a", 78, false, true, 4300);
        h.Record("a", 78, false, false, 4500);
        h.Record("a", 77, false, true, 10000);
        Assert.Equal(300, h.SnapshotJson()["devices"]!["a"]!["use"]!.GetValue<double>());
        h.Record("a", 76, false, true, 100000);
        Assert.Equal(900, h.SnapshotJson()["devices"]!["a"]!["use"]!.GetValue<double>());
    }

    [Fact]
    public void JitterChargeAndRiseResetWithoutInventingSamples()
    {
        var h = new BatteryHistory();
        Drain(h);
        h.Record("mouse", 72, false, true, 7100);
        Assert.Equal(11, h.SnapshotJson()["devices"]!["mouse"]!["samples"]!.AsArray().Count);
        h.Record("mouse", 100, false, true, 7200);
        Assert.Single(h.SnapshotJson()["devices"]!["mouse"]!["samples"]!.AsArray());
        Assert.Null(h.Rate("mouse"));
        h.Record("mouse", 100, true, true, 7300);
        Assert.Empty(h.SnapshotJson()["devices"]!["mouse"]!["samples"]!.AsArray());
        Assert.Null(h.SnapshotJson()["devices"]!["mouse"]!["last"]);
    }

    [Fact]
    public void MinimumEvidenceAndSampleCapMatchPythonRawHistory()
    {
        var h = new BatteryHistory();
        for (int i = 0; i < 800; i++)
        {
            h.Record("raw", 1000 - i, false, true, i * 10);
        }

        Assert.Equal(400, h.SnapshotJson()["devices"]!["raw"]!["samples"]!.AsArray().Count);
        var shortHistory = new BatteryHistory();
        shortHistory.Record("a", 80, false, true, 0);
        shortHistory.Record("a", 70, false, true, 0);
        Assert.Null(shortHistory.Rate("a"));
        Assert.Null(shortHistory.Rate("absent"));
    }

    [Fact]
    public void TolerantLoadConvertsBeforeCappingMergesAndResetsLast()
    {
        var h = new BatteryHistory(clock: new Clock());
        h.Record("keep", 10, false, true, 0);
        h.LoadJson("""{/* comment */ "devices":{"ok":{"use":"600","seen":9999,"last":9000,"samples":[[false,"80"],[600,79.8]]},"bad":{"samples":[[1]]},"old":{"seen":-6000000},},}""");
        var devices = h.SnapshotJson()["devices"]!.AsObject();
        Assert.Equal(2, devices.Count);
        Assert.Null(devices["ok"]!["last"]);
        Assert.Equal(79, devices["ok"]!["samples"]![1]![1]!.GetValue<int>());
        Assert.Equal(600, devices["ok"]!["use"]!.GetValue<double>());
    }

    [Fact]
    public void PoisonedHistoryCannotCreateNonfiniteEstimate()
    {
        var h = new BatteryHistory(clock: new Clock());
        h.LoadJson("""{"devices":{"a":{"use":"NaN","samples":[]},"b":{"samples":[[Infinity,50]]},"c":{"seen":Infinity},"d":{"samples":[[1,"2.5"]]}}}""");
        Assert.Single(h.SnapshotJson()["devices"]!.AsObject());
        Assert.Equal(0, h.SnapshotJson()["devices"]!["a"]!["use"]!.GetValue<double>());
        Assert.Null(h.Rate("a"));
    }

    [Fact]
    public void AliasesKeepCurrentHistoryAndBreakAwakeContinuity()
    {
        var h = new BatteryHistory();
        h.Record("old", 80, false, true, 1);
        Assert.True(h.MigrateDeviceKeys(new Dictionary<string, string> { ["old"] = "new" }));
        Assert.Null(h.SnapshotJson()["devices"]!["new"]!["last"]);
        h.Record("old", 50, false, true, 2);
        h.MigrateDeviceKeys(new Dictionary<string, string> { ["old"] = "new" });
        Assert.Equal(80, h.SnapshotJson()["devices"]!["new"]!["samples"]![0]![1]!.GetValue<int>());
        Assert.False(h.MigrateDeviceKeys(new Dictionary<string, string> { ["old"] = "new" }));
    }

    [Fact]
    public void SaveThrottleRoundTripAndFailedWriteRemainSafe()
    {
        var folder = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "halo-history-" + Guid.NewGuid());
        Directory.CreateDirectory(folder);
        try
        {
            var path = System.IO.Path.Combine(folder, "history.json");
            var clock = new Clock();
            var h = new BatteryHistory(path, clock);
            h.Save(true);
            Assert.False(File.Exists(path));
            Drain(h);
            h.Save();
            Assert.False(h.Dirty);
            var original = File.ReadAllText(path);
            h.Record("mouse", 69, false, true, 7600);
            h.Save();
            Assert.Equal(original, File.ReadAllText(path));
            h.Save(true);
            Assert.False(h.Dirty);
            Assert.False(File.Exists(path + ".tmp"));
            var copy = new BatteryHistory(path, clock);
            copy.Load();
            Assert.Equal(h.Rate("mouse"), copy.Rate("mouse"));
            Assert.Null(copy.SnapshotJson()["devices"]!["mouse"]!["last"]);
            var failed = new BatteryHistory(System.IO.Path.Combine(folder, "absent", "history.json"), clock);
            failed.Record("a", 0, false, true, 1);
            failed.Save(true);
            Assert.True(failed.Dirty);
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }

    [Fact]
    public void ConcurrentReadersAndWritersShareConsistentSnapshots()
    {
        var h = new BatteryHistory();
        Parallel.For(0, 40, i =>
        {
            Drain(h, "mouse" + i);
            h.Report();
            h.SnapshotJson();
            h.Rate("mouse" + i);
        });
        Assert.Equal(40, h.SnapshotJson()["devices"]!.AsObject().Count);
        Assert.StartsWith("[mouse0] 11 sample(s), 1.7 h of use since the last charge, 6.00 %/h", h.Report()[0]);
    }

    [Fact]
    public void UnboundedAndPythonNumericStringsSurviveSnapshotAndReload()
    {
        var huge = "1234567890123456789012345678901234567890";
        var h = new BatteryHistory(clock: new Clock());
        h.LoadJson("{\"devices\":{\"raw\":{\"use\":\"\u0661_\u0662.\u0665\",\"samples\":[[0," + huge + "],[1,\"" + huge + "\"],[2,true]]}}}");
        var snapshot = h.SnapshotJson();
        Assert.Equal(12.5, snapshot["devices"]!["raw"]!["use"]!.GetValue<double>());
        Assert.Equal(huge, snapshot["devices"]!["raw"]!["samples"]![0]![1]!.ToJsonString());
        Assert.Equal(huge, snapshot["devices"]!["raw"]!["samples"]![1]![1]!.ToJsonString());
        var reloaded = new BatteryHistory(clock: new Clock());
        reloaded.LoadJson(snapshot.ToJsonString());
        Assert.Equal(snapshot.ToJsonString(), reloaded.SnapshotJson().ToJsonString());
    }

    [Fact]
    public void BadSampleBeforeCapRejectsOnlyItsEntryAndLoadDoesNotClear()
    {
        var h = new BatteryHistory(clock: new Clock());
        h.Record("keep", 50, false, true, 0);
        var samples = new JsonArray(new JsonArray(JsonValue.Create("bad"), JsonValue.Create(40)));
        for (int i = 0; i < 450; i++)
        {
            samples.Add(new JsonArray(JsonValue.Create(i), JsonValue.Create(40)));
        }

        var data = new JsonObject
        {
            ["devices"] = new JsonObject

            {
                ["bad"] = new JsonObject
                {
                    ["samples"] = samples
                },
                ["good"] = new JsonObject

                {
                    ["use"] = true,
                    ["samples"] = new JsonArray()

                },
                ["null-seen"] = new JsonObject
                {
                    ["seen"] = null
                },
                ["null-use"] = new JsonObject
                {
                    ["use"] = null
                }

            }
        };
        h.LoadJson(data.ToJsonString());
        var devices = h.SnapshotJson()["devices"]!.AsObject();
        Assert.Equal(new[] { "good", "keep" }, devices.Select(p => p.Key).Order());
        Assert.Equal(1, devices["good"]!["use"]!.GetValue<double>());
    }

    [Fact]
    public void RetentionBoundaryAndNonfinitePollCannotCorruptExistingHistory()
    {
        var h = new BatteryHistory(clock: new Clock());
        h.Record("invalid", 50, false, true, double.NaN);
        Assert.False(h.Dirty);
        h.LoadJson("{\"devices\":{\"expired\":{\"seen\":" + (10000 - BatteryHistory.ForgetAfter).ToString(System.Globalization.CultureInfo.InvariantCulture) + "},\"future\":{\"seen\":10001},\"finite\":{\"use\":123.5},\"bad\":{\"samples\":null}}}");
        var devices = h.SnapshotJson()["devices"]!.AsObject();
        Assert.Equal(new[] { "finite", "future" }, devices.Select(p => p.Key).Order());
        Assert.Equal(123.5, devices["finite"]!["use"]!.GetValue<double>());
        Assert.False(h.Dirty);
    }

    [Fact]
    public void LiveOwnershipBlocksForcedAndOrdinaryWritesWithoutClearingDirty()
    {
        var folder = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "halo-history-owner-" + Guid.NewGuid());
        Directory.CreateDirectory(folder);
        try
        {
            var path = System.IO.Path.Combine(folder, "history.json");
            var ownsProfile = false;
            var history = new BatteryHistory(path, new Clock(), canWrite: () => ownsProfile);
            history.Record("mouse", 80, false, true, 1000);

            history.Save();
            history.Save(force: true);
            Assert.Empty(Directory.GetFiles(folder));
            Assert.True(history.Dirty);

            ownsProfile = true;
            history.Save(force: true);
            var persisted = File.ReadAllText(path);
            Assert.False(history.Dirty);

            history.Record("mouse", 79, false, true, 1600);
            ownsProfile = false;
            // A denied writer must not truncate an existing temporary transaction either.
            File.WriteAllText(path + ".tmp", "other transaction");
            history.Save(force: true);
            Assert.True(history.Dirty);
            Assert.Equal(persisted, File.ReadAllText(path));
            Assert.Equal("other transaction", File.ReadAllText(path + ".tmp"));

            ownsProfile = true;
            history.Save(force: true);
            Assert.False(history.Dirty);
            Assert.NotEqual(persisted, File.ReadAllText(path));
            Assert.False(File.Exists(path + ".tmp"));
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }


    [Theory]
    [InlineData("NaN")]
    [InlineData("Infinity")]
    [InlineData("-Infinity")]
    [InlineData("1e9999")]
    [InlineData("\"NaN\"")]
    [InlineData("\"Infinity\"")]
    [InlineData("\"-Infinity\"")]
    [InlineData("\"1e9999\"")]
    public void NonfiniteUseDefaultsToZeroWithoutDiscardingGoodSamples(string token)
    {
        var history = new BatteryHistory(clock: new Clock());
        history.LoadJson("{\"devices\":{\"mouse\":{\"use\":" + token +
            ",\"seen\":10000,\"samples\":[[0,80],[1800,77]]}}}");

        var snapshot = history.SnapshotJson();
        var mouse = snapshot["devices"]!["mouse"]!;
        Assert.Single(snapshot["devices"]!.AsObject());
        Assert.Equal(0, mouse["use"]!.GetValue<double>());
        Assert.Null(mouse["last"]);
        Assert.Equal("[[0,80],[1800,77]]", mouse["samples"]!.ToJsonString());
        Assert.Equal(1d / 600, history.Rate("mouse")!.Value, 12);
        Assert.False(history.Dirty);

        // The intermediate numeric strings never leak back to persisted history.
        var strictJson = HaloBattery.Core.Config.TolerantJson.Serialize(snapshot);
        using var valid = System.Text.Json.JsonDocument.Parse(strictJson);
        var reloaded = new BatteryHistory(clock: new Clock());
        reloaded.LoadJson(strictJson);
        Assert.Equal(snapshot.ToJsonString(), reloaded.SnapshotJson().ToJsonString());
    }

    [Fact]
    public void NonfiniteSeenAndSamplesRemainRejectedWhileExplicitNullUseIsNotCoerced()
    {
        var tokens = new[] { "NaN", "Infinity", "-Infinity", "1e9999" };
        foreach (var literal in tokens)
        {
            foreach (var token in new[] { literal, "\"" + literal + "\"" })
            {
                var invalidFields = new[]
                {
                    "\"seen\":" + token,
                    "\"samples\":[[" + token + ",80]]",
                    "\"samples\":[[0," + token + "]]"
                };
                foreach (var fields in invalidFields)
                {
                    var history = new BatteryHistory(clock: new Clock());
                    history.LoadJson("{\"devices\":{\"mouse\":{" + fields + "}}}");
                    Assert.Empty(history.SnapshotJson()["devices"]!.AsObject());
                }
            }
        }

        var explicitNull = new BatteryHistory(clock: new Clock());
        explicitNull.LoadJson("{\"devices\":{\"mouse\":{\"use\":null,\"samples\":[[0,80],[1800,77]]}}}");
        Assert.Empty(explicitNull.SnapshotJson()["devices"]!.AsObject());
    }

    [Theory]
    [InlineData("NaN")]
    [InlineData("Infinity")]
    [InlineData("-Infinity")]
    public void NumericCompatibilityDoesNotRepairUnquotedObjectKeys(string key)
    {
        var history = new BatteryHistory(clock: new Clock());
        Assert.ThrowsAny<System.Text.Json.JsonException>(() =>
            history.LoadJson("{\"devices\":{\"mouse\":{" + key + " /* not a valid JSON property */ :1}}}"));
        Assert.Empty(history.SnapshotJson()["devices"]!.AsObject());
    }


    [Fact]
    public void InvalidUtf8AndUtf16FilesLeaveMemoryAndOriginalBytesUntouched()
    {
        var folder = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "halo-history-encoding-" + Guid.NewGuid());
        Directory.CreateDirectory(folder);
        try
        {
            var path = System.IO.Path.Combine(folder, "history.json");
            var history = new BatteryHistory(path, new Clock());
            history.Record("keep", 50, false, true, 1000);
            var before = history.SnapshotJson().ToJsonString();
            var utf8 = System.Text.Encoding.UTF8;
            var invalidUtf8Key = utf8.GetBytes("{\"devices\":{\"")
                .Concat(new byte[] { 0xff })
                .Concat(utf8.GetBytes("\":{\"samples\":[[0,80]]}}}"))
                .ToArray();
            var utf16File = System.Text.Encoding.Unicode.GetPreamble()
                .Concat(System.Text.Encoding.Unicode.GetBytes("{\"devices\":{\"utf16\":{\"samples\":[[0,80]]}}}"))
                .ToArray();

            foreach (var bytes in new[] { invalidUtf8Key, utf16File })
            {
                File.WriteAllBytes(path, bytes);
                history.Load();
                Assert.Equal(before, history.SnapshotJson().ToJsonString());
                Assert.True(history.Dirty);
                Assert.Equal(bytes, File.ReadAllBytes(path));
                Assert.False(File.Exists(path + ".tmp"));
            }
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

}
