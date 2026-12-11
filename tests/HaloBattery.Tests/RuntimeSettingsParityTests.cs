using System.Text;
using System.Text.Json.Nodes;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Config;
using HaloBattery.Tray.Notifications;
using HaloBattery.Tray.Shell;

namespace HaloBattery.Tests;

public sealed class RuntimeSettingsParityTests
{
    private static readonly DeviceStatus Device = new("d", "Original", 50, Kind: "mouse");
    private static DevicePreferenceEdit Edit(JsonObject cfg, string field, JsonNode? value) => DevicePreferenceEditor.Apply(cfg, [Device], "d", field, value);

    [Theory]
    [InlineData(0)]
    [InlineData(100)]
    public void LowOverrideIsARealLowsMapAndZeroDoesNotMeanDefault(int value)
    {
        var cfg = new JsonObject(); var edit = Edit(cfg, "low_override", JsonValue.Create(value));
        Assert.Equal(value, edit.Settings["lows"]!["d"]!.GetValue<int>());
        Assert.True(edit.ResetLow); Assert.Empty(cfg);
        Assert.False(Edit(edit.Settings, "low_override", null).Settings["lows"]!.AsObject().ContainsKey("d"));
    }

    [Fact]
    public void BuiltinSelectionClearsCustomIconButPreservesOtherDevice()
    {
        var cfg = new JsonObject { ["custom_icons"] = new JsonObject { ["d"] = new string('a',64), ["other"] = new string('b',64) } };
        var edit = Edit(cfg, "pictogram", JsonValue.Create("keyboard"));
        Assert.True(edit.ClearCustom);
        Assert.Equal("keyboard", edit.Settings["icons"]!["d"]!.GetValue<string>());
        Assert.False(edit.Settings["custom_icons"]!.AsObject().ContainsKey("d"));
        Assert.Equal(new string('b',64), edit.Settings["custom_icons"]!["other"]!.GetValue<string>());
        Assert.True(cfg["custom_icons"]!.AsObject().ContainsKey("d"));
    }

    [Fact]
    public void NameUsesSixtyUnicodeCharactersAndSynchronizesHiddenDisplayName()
    {
        string name = string.Concat(Enumerable.Repeat("😀", 65));
        var cfg = new JsonObject { ["hidden"] = new JsonObject { ["d"] = "Before" } };
        var edit = Edit(cfg, "name", JsonValue.Create("  " + name + "  "));
        string saved = edit.Settings["names"]!["d"]!.GetValue<string>();
        Assert.Equal(60, saved.EnumerateRunes().Count());
        Assert.Equal(120, saved.Length);
        Assert.Equal(saved, edit.Settings["hidden"]!["d"]!.GetValue<string>());
        var reset = Edit(edit.Settings, "reset_name", null);
        Assert.False(reset.Settings["names"]!.AsObject().ContainsKey("d"));
        Assert.Equal("Original", reset.Settings["hidden"]!["d"]!.GetValue<string>());
        Assert.False(Edit(edit.Settings,"name",JsonValue.Create("Original")).Settings["names"]!.AsObject().ContainsKey("d"));
    }

    [Fact]
    public void DefaultChoicesRemoveOverridesAndDisappearedDeviceIsNoOp()
    {
        var cfg = new JsonObject { ["icons"] = new JsonObject { ["d"] = "mouse" }, ["controller_brands"] = new JsonObject { ["d"] = "xbox" }, ["controller_colors"] = new JsonObject { ["d"] = true } };
        var auto = Edit(cfg, "pictogram", JsonValue.Create(""));
        Assert.False(auto.Settings["icons"]!.AsObject().ContainsKey("d"));
        Assert.False(Edit(cfg,"brand",JsonValue.Create("default")).Settings["controller_brands"]!.AsObject().ContainsKey("d"));
        Assert.False(Edit(cfg,"brand_color",JsonValue.Create(false)).Settings["controller_colors"]!.AsObject().ContainsKey("d"));
        var absent = DevicePreferenceEditor.Apply(cfg, [], "gone", "unknown", JsonValue.Create(99));
        Assert.False(absent.Changed); Assert.True(JsonNode.DeepEquals(cfg, absent.Settings));
    }

    [Theory]
    [InlineData("name", "\" \"")]
    [InlineData("name", "false")]
    [InlineData("pictogram", "\"none\"")]
    [InlineData("pictogram", "\"M\"")]
    [InlineData("brand", "\"brand-missing\"")]
    [InlineData("brand_color", "\"true\"")]
    [InlineData("hidden", "1")]
    [InlineData("low_override", "101")]
    [InlineData("low_override", "-1")]
    [InlineData("low_override", "20.5")]
    [InlineData("low_override", "true")]
    public void InvalidPreferenceTypeOrChoiceIsRejectedBeforeChangingConfig(string field, string json)
    {
        var cfg = new JsonObject { ["sentinel"] = "keep" };
        Assert.Throws<ArgumentException>(() => Edit(cfg,field,JsonNode.Parse(json)));
        Assert.Equal("keep", cfg["sentinel"]!.GetValue<string>()); Assert.Single(cfg);
    }

    [Theory]
    [InlineData("none")]
    [InlineData("M")]
    [InlineData("unknown-pictogram")]
    [InlineData("")]
    public void InvalidPreexistingIconOverrideUsesAutomaticWithoutDestroyingStoredConfig(string stored)
    {
        var cfg = new JsonObject { ["icons"] = new JsonObject { ["d"] = stored } };
        Assert.Equal("mouse", new TrayPreferences(cfg).Kind(Device));
        Assert.Equal(stored,cfg["icons"]!["d"]!.GetValue<string>());
    }

    [Theory]
    [InlineData("dualshock")]
    [InlineData("dualsense")]
    public void SourceCanonicalLegacyPlayStationChoicesRemainReadable(string stored)
    {
        var cfg = new JsonObject { ["icons"] = new JsonObject { ["d"] = stored } };
        Assert.Equal(stored,new TrayPreferences(cfg).Kind(Device));
        Assert.Equal(stored,Edit(cfg,"pictogram",JsonValue.Create(stored)).Settings["icons"]!["d"]!.GetValue<string>());
    }

    [Fact]
    public void PercentModePreservesFallbackAndRejectsUnknownMode()
    {
        var cfg = new JsonObject { ["badges"] = false, ["percent_in_icon"] = false, ["sentinel"] = "keep" };
        var percent = DevicePreferenceEditor.IconContent(cfg,"percent");
        Assert.True(percent["percent_in_icon"]!.GetValue<bool>()); Assert.False(percent["badges"]!.GetValue<bool>());
        Assert.False(cfg["percent_in_icon"]!.GetValue<bool>());
        Assert.True(DevicePreferenceEditor.IconContent(percent,"pictogram")["badges"]!.GetValue<bool>());
        Assert.False(DevicePreferenceEditor.IconContent(percent,"ring")["badges"]!.GetValue<bool>());
        Assert.Throws<ArgumentException>(()=>DevicePreferenceEditor.IconContent(cfg,"invalid"));
    }

    [Fact]
    public void RejectedDurableSaveDoesNotMutateLiveSettingsAndSuccessKeepsUnknownData()
    {
        var live = new JsonObject { ["language"] = "en", ["unknown_user_input"] = new JsonObject { ["value"] = "keep" } };
        var next = (JsonObject)live.DeepClone(); next["language"] = "ru";
        Assert.False(SettingsConfigTransaction.TryCommit(live,next,_=>false));
        Assert.Equal("en",live["language"]!.GetValue<string>());
        string? durable = null;
        Assert.True(SettingsConfigTransaction.TryCommit(live,next,snapshot=>{durable=TolerantJson.Serialize(snapshot);return true;}));
        Assert.Equal("ru",live["language"]!.GetValue<string>());
        Assert.Equal("keep",live["unknown_user_input"]!["value"]!.GetValue<string>());
        next["language"] = "fr";
        Assert.Equal("ru",live["language"]!.GetValue<string>());
        Assert.Contains("ru",durable!);
    }

    private static JsonObject Status(IEnumerable<DeviceStatus> statuses, JsonObject? cfg = null, double seconds = 1234.9, bool running = true) =>
        StatusFileWriter.Build("2.0.0",statuses,cfg??new(),s=>"Renamed "+s.Name,s=>"mouse",s=>0,s=>seconds,s=>"English description",new DateTimeOffset(2026,12,6,12,30,0,TimeSpan.Zero),running);

    [Fact]
    public void StatusSchemaMatchesSourceAndHiddenMembershipFiltersEvenFalseValue()
    {
        var payload = Status([Device,Device with {Key="hidden"}],new JsonObject { ["hidden"] = new JsonObject { ["hidden"] = false } });
        Assert.Equal(new[]{"app","devices","running","updated","updated_unix","version"},payload.Select(p=>p.Key).Order(StringComparer.Ordinal));
        var row = Assert.Single(payload["devices"]!.AsArray())!.AsObject();
        Assert.Equal(new[]{"approx","asleep","charging","charging_known","full","key","kind","level","low_alert_at","name","online","polling_stale","seconds_left","text"},row.Select(p=>p.Key).Order(StringComparer.Ordinal));
        Assert.Equal("Halo Battery",payload["app"]!.GetValue<string>());
        Assert.Equal("2.0.0",payload["version"]!.GetValue<string>());
        Assert.Equal("Renamed Original",row["name"]!.GetValue<string>());
        Assert.Equal(1234,row["seconds_left"]!.GetValue<long>());
        Assert.Equal(0,row["low_alert_at"]!.GetValue<int>());Assert.Null(row["approx"]);
        var exited = Status([],running:false);
        Assert.False(exited["running"]!.GetValue<bool>()); Assert.Empty(exited["devices"]!.AsArray());
    }

    [Theory]
    [InlineData(true,true,true,"")]
    [InlineData(false,false,true,"")]
    [InlineData(false,true,false,"")]
    [InlineData(false,true,true,"about half")]
    public void StatusEtaIsNullForChargingOfflineUnknownAndApproximate(bool charging,bool online,bool known,string approx)
        => Assert.Null(Status([Device with {Charging=charging,Online=online,ChargingKnown=known,Approx=approx}])["devices"]![0]!["seconds_left"]);

    [Theory]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    [InlineData(-1)]
    public void StatusNeverSerializesNonfiniteOrNegativeEta(double seconds)
    {
        var payload=Status([Device],seconds:seconds);
        Assert.Null(payload["devices"]![0]!["seconds_left"]);
        Assert.NotNull(JsonNode.Parse(TolerantJson.Serialize(payload)));
    }

    [Fact]
    public void StatusWriterUsesAtomicUtf8AndDisableLeavesOtherUserFilesIntact()
    {
        using var scratch=new Scratch();string path=Path.Combine(scratch.Path,"status.json"),history=Path.Combine(scratch.Path,"history.json");
        File.WriteAllText(history,"user history sentinel");
        var writer=new StatusFileWriter(path);
        var payload=Status([Device with{Name="Мышь 😀"}]);
        Assert.True(writer.Write(payload));Assert.False(File.Exists(path+".tmp"));
        byte[] bytes=File.ReadAllBytes(path);
        Assert.False(bytes.AsSpan().StartsWith(new byte[]{239,187,191}));
        Assert.Equal("Renamed Мышь 😀",JsonNode.Parse(Encoding.UTF8.GetString(bytes))!["devices"]![0]!["name"]!.GetValue<string>());
        Assert.True(writer.Write(Status([],running:false)));
        Assert.False(JsonNode.Parse(File.ReadAllText(path))!["running"]!.GetValue<bool>());
        writer.Delete();Assert.False(File.Exists(path));Assert.Equal("user history sentinel",File.ReadAllText(history));
    }

    [Fact]
    public void ReadOnlyStatusWriterDoesNotCreateDirectory()
    {
        string path=Path.Combine(Path.GetTempPath(),"HaloBattery-readonly-status-"+Guid.NewGuid().ToString("N"),"status.json");
        var writer=new StatusFileWriter(path,()=>false);
        Assert.False(writer.Write(Status([])));writer.Delete();Assert.False(Directory.Exists(Path.GetDirectoryName(path)));
    }

    [Fact]
    public void SoundRepeatsAtFiveMinutesAndChargingRecoveryRearmsImmediately()
    {
        var sounds=new List<string>();var scheduler=new LowBatterySoundScheduler(sounds.Add);
        var low=Device with{Level=8};
        scheduler.Process(low,20,true,0);scheduler.Process(low,20,true,299.999);Assert.Single(sounds);
        scheduler.Process(low,20,true,300);Assert.Equal(2,sounds.Count);
        scheduler.Process(low with{Charging=true},20,true,301);scheduler.Process(low with{Level=5},20,true,302);
        Assert.Equal(new[]{"low","low","critical"},sounds);
    }

    [Fact]
    public void SoundRemainsIndependentOfNotifyAndQuietFullscreenToastPolicy()
    {
        var sounds=new List<string>();var toasts=new List<BatteryNotification>();
        var scheduler=new LowBatterySoundScheduler(sounds.Add);var manager=new BatteryNotificationManager(new Fullscreen(),toasts.Add);
        var low=Device with{Level=8};
        manager.Process(low,new(Notify:false,QuietFullscreen:true));scheduler.Process(low,20,true,0);
        Assert.Empty(toasts);Assert.Single(sounds);
        manager.ResetLow(low.Key);manager.Process(low,new(Notify:true,QuietFullscreen:true));scheduler.Process(low,20,true,300);
        Assert.Equal(1,manager.HeldCount);Assert.Empty(toasts);Assert.Equal(2,sounds.Count);
    }

    [Fact]
    public void SoundRefusesUnknownChargingStalePausedInvalidAndDisabledReadings()
    {
        var sounds=new List<string>();var scheduler=new LowBatterySoundScheduler(sounds.Add);
        foreach(var status in new[]{Device with{Level=null},Device with{Level=-1},Device with{Level=101},Device with{Level=0,ChargingKnown=false},Device with{Level=0,PollingPaused=true},Device with{Level=0,PollingStale=true},Device with{Level=0,Online=false}})
            scheduler.Process(status,20,true,0);
        scheduler.Process(Device with{Level=0},0,true,0);scheduler.Process(Device with{Level=0},20,false,0);Assert.Empty(sounds);
        scheduler.Process(Device with{Level=0},20,true,0);Assert.Equal("critical",Assert.Single(sounds));
    }

    [Fact]
    public void ResettingLowThresholdPreservesFullChargeContinuity()
    {
        var toasts=new List<BatteryNotification>();var manager=new BatteryNotificationManager(new NotFullscreen(),toasts.Add);
        manager.Process(Device with{Level=50,Charging=true},new());manager.ResetLow(Device.Key);
        manager.Process(Device with{Level=100,Charging=false},new());
        Assert.Equal("full",Assert.Single(toasts).Kind);
        manager.Process(Device with{Level=99,Charging=true},new());manager.ResetLow(Device.Key);
        manager.Process(Device with{Level=100,Charging=false},new());Assert.Single(toasts);
    }

    private sealed class Fullscreen:IUserNotificationState { public bool FullscreenAppRunning()=>true; }
    private sealed class NotFullscreen:IUserNotificationState { public bool FullscreenAppRunning()=>false; }
    private sealed class Scratch:IDisposable
    {
        internal string Path{get;}=System.IO.Path.Combine(System.IO.Path.GetTempPath(),"HaloBattery-runtime-parity-"+Guid.NewGuid().ToString("N"));
        internal Scratch()=>Directory.CreateDirectory(Path);
        public void Dispose(){foreach(string file in Directory.EnumerateFiles(Path))File.Delete(file);Directory.Delete(Path,false);}
    }
}
