using HaloBattery.Core.Abstractions;
using HaloBattery.Core.History;

namespace HaloBattery.Tests;

public sealed class DayHistoryTests
{
    private static readonly double Noon = new DateTimeOffset(2026, 12, 1, 12, 0, 0, TimeSpan.Zero).ToUnixTimeSeconds();
    [Fact]
    public void ActualCoverageWeightsChangesAndChargingRatherThanInventingGaps()
    {
        var history = new DayHistory();
        history.Record("mouse", 40, false, true, Noon);
        history.Record("mouse", 50, true, true, Noon + 300);
        history.Record("mouse", 60, true, true, Noon + 600);
        var bin = history.Snapshot("mouse", Noon + 600, TimeZoneInfo.Utc).Bins[24];
        Assert.Equal(45, bin.Level); Assert.Equal(600, bin.Coverage); Assert.Equal(.5, bin.ChargingFraction);
        var gap = new DayHistory(); gap.Record("m", 50, false, true, Noon); gap.Record("m", 50, false, true, Noon + 1200);
        Assert.Equal(0, gap.Snapshot("m", Noon + 1300, TimeZoneInfo.Utc).Bins[24].Coverage);
    }
    [Fact]
    public void RestartAndAliasesBreakContinuityWithoutDiscardingExistingTarget()
    {
        var history = new DayHistory(); history.Record("old", 20, false, true, Noon);
        history.Record("current", 50, false, true, Noon);
        Assert.True(history.MigrateDeviceKeys(new Dictionary<string, string> { ["old"] = "current" }));
        history.Record("current", 50, false, true, Noon + 100);
        Assert.Equal(0, history.Snapshot("current", Noon + 100, TimeZoneInfo.Utc).Bins[24].Coverage);
        var loaded = new DayHistory(); loaded.LoadJson(history.SnapshotJson(), Noon + 200);
        loaded.Record("current", 50, false, true, Noon + 300);
        Assert.Equal(0, loaded.Snapshot("current", Noon + 300, TimeZoneInfo.Utc).Bins[24].Coverage);
    }
    [Fact]
    public void InvalidStorageAndUnknownChargingCannotPoisonTheChart()
    {
        var history = new DayHistory();
        history.LoadJson("{\"version\":1,\"devices\":{\"x\":[1,2,true,5]}}", Noon);
        Assert.Equal(0, history.DeviceCount);
        history.Record("m", 0, true, true, Noon, chargingKnown: false, coarse: true);
        history.Record("m", 0, true, true, Noon + 300, chargingKnown: false, coarse: true);
        var bin = history.Snapshot("m", Noon + 300, TimeZoneInfo.Utc).Bins[24];
        Assert.Equal(0, bin.Level); Assert.True(bin.Approximate); Assert.Null(bin.ChargingFraction);
        history.Record("m", 99, false, true, Noon - 1);
        Assert.Equal(0, history.Snapshot("m", Noon + 300, TimeZoneInfo.Utc).Bins[24].Level);
    }
    [Fact]
    public void RetentionAndDeviceCapsAreBounded()
    {
        var history = new DayHistory(); for (int i = 0; i < 140; i++) history.Record(i.ToString(), 50, false, true, Noon);
        Assert.Equal(128, history.DeviceCount);
        history.Record("fresh", 50, false, true, Noon + DayHistory.Retention + 1);
        Assert.Equal(1, history.DeviceCount);
    }
    [Fact]
    public void ForecastRequiresActualHistoryAndTrustedContinuousUseEstimate()
    {
        var history = new DayHistory(); var status = new DeviceStatus("m", "Mouse", 65, Kind: "mouse");
        history.Observe(status, Noon); history.Observe(status, Noon + 600);
        var snapshot = history.Snapshot("m", Noon + 600, TimeZoneInfo.Utc);
        var model = DayModelBuilder.Build(status, "Renamed", snapshot, 22 * 3600, "en", false, timezone: TimeZoneInfo.Utc);
        Assert.Equal("About 22 h of use left", model.Remaining); Assert.Equal("12:10", model.Time);
        Assert.True(model.Bins[25].Forecast); Assert.False(snapshot.Bins[25].Forecast); Assert.NotNull(model.ForecastEnd);
        foreach (var invalid in new[] { status with { Online = false }, status with { Charging = true }, status with { Approx = "about 65%" }, status with { ChargingKnown = false } })
            Assert.DoesNotContain(DayModelBuilder.Build(invalid, "Mouse", snapshot, 3600, "en", false).Bins, c => c.Forecast);
        Assert.Equal("About 20 d of use left", DayModelBuilder.FormatLeft(483 * 3600, "en"));
        Assert.Equal("Около 20 дн. работы", DayModelBuilder.FormatLeft(483 * 3600, "ru"));
    }
    [Fact]
    public void CalendarMidnightClipsPreviousDayAndDaylightSavingMergesCivilBins()
    {
        var history = new DayHistory(); double midnight = Noon - 43200;
        history.Record("m", 50, false, true, midnight - 60); history.Record("m", 50, false, true, midnight + 60);
        Assert.Equal(60, history.Snapshot("m", midnight + 60, TimeZoneInfo.Utc).Bins.Sum(c => c.Coverage));
        var startRule = TimeZoneInfo.TransitionTime.CreateFloatingDateRule(new DateTime(1,1,1,2,0,0),3,2,DayOfWeek.Sunday);
        var endRule = TimeZoneInfo.TransitionTime.CreateFloatingDateRule(new DateTime(1,1,1,2,0,0),11,1,DayOfWeek.Sunday);
        var rule = TimeZoneInfo.AdjustmentRule.CreateAdjustmentRule(new DateTime(2026,1,1),new DateTime(2026,12,31),TimeSpan.FromHours(1),startRule,endRule);
        var tz = TimeZoneInfo.CreateCustomTimeZone("Fixture",TimeSpan.FromHours(-5),"Fixture","EST","EDT",[rule]);
        foreach (var (month, day, hours) in new[] { (3,8,23), (11,1,25) })
        {
            var local = new DateTime(2026,month,day); double start = new DateTimeOffset(local,tz.GetUtcOffset(local)).ToUnixTimeSeconds();
            double end = new DateTimeOffset(local.AddDays(1),tz.GetUtcOffset(local.AddDays(1))).ToUnixTimeSeconds();
            var h = new DayHistory(); for (double tick = start; tick <= end; tick += 300) h.Record("m",50,false,true,tick);
            var snap = h.Snapshot("m",end-.001,tz); Assert.Equal(hours*3600,snap.End-snap.Start);
            Assert.Equal(hours*3600-.001,snap.Bins.Sum(c=>c.Coverage),3);
            if(hours==23) Assert.Null(snap.Bins[4].Level); else Assert.Equal(3600,snap.Bins[2].Coverage);
        }
    }
}
