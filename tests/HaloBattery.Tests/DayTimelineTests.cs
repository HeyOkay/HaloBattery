using HaloBattery.Core.Abstractions;
using HaloBattery.Core.History;

namespace HaloBattery.Tests;

public sealed class DayTimelineTests
{
    private static readonly double Midnight = new DateTimeOffset(2026,12,3,0,0,0,TimeSpan.Zero).ToUnixTimeSeconds();
    private static readonly DeviceStatus Mouse = new("m","Mouse",50,Kind:"mouse");
    private static BatteryDayData Model(DaySnapshot snapshot,TimeZoneInfo? tz=null,double? left=null) =>
        DayModelBuilder.Build(Mouse,"Mouse",snapshot,left,"en",false,timezone:tz??TimeZoneInfo.Utc);

    [Theory]
    [InlineData(0,0,-28800)]
    [InlineData(8,0,0)]
    [InlineData(12,0,14400)]
    [InlineData(16,0,28800)]
    [InlineData(23,59,57540)]
    public void WindowKeepsNowAtFirstThirdThroughoutTheDay(int hour,int minute,int startOffset)
    {
        double now=Midnight+hour*3600+minute*60;
        var snapshot=new DayHistory().TimelineSnapshot("m",now,TimeZoneInfo.Utc);
        Assert.True(snapshot.RollingTimeline);Assert.Equal(Midnight+startOffset,snapshot.Start);
        Assert.Equal(86400,snapshot.End-snapshot.Start);Assert.Equal(48,snapshot.Bins.Length);
        double progress=(now-snapshot.Start)/86400;
        Assert.Equal(1d/3,progress,12);Assert.Equal(progress,Model(snapshot).Progress,12);
    }

    [Fact]
    public void MidnightRetainsMeasuredPreviousDayCoverageWithoutFillingTailOrGaps()
    {
        var history=new DayHistory();
        history.Record("m",40,false,true,Midnight-300);
        history.Record("m",50,true,true,Midnight);
        history.Record("m",60,true,true,Midnight+300);
        var timeline=history.TimelineSnapshot("m",Midnight+600,TimeZoneInfo.Utc);
        var measured=Assert.Single(timeline.Bins,bin=>bin.Coverage>0);
        Assert.Equal(600,measured.Coverage);Assert.Equal(45,measured.Level);Assert.Equal(.5,measured.ChargingFraction);
        Assert.Equal(300,history.Snapshot("m",Midnight+600,TimeZoneInfo.Utc).Bins.Sum(bin=>bin.Coverage));
        var gap=new DayHistory();gap.Record("m",50,false,true,Midnight-3600);gap.Record("m",50,false,true,Midnight);
        Assert.Equal(0,gap.TimelineSnapshot("m",Midnight+600,TimeZoneInfo.Utc).Bins.Sum(bin=>bin.Coverage));
    }

    [Fact]
    public void RowsAreClippedAtWindowAndNowAndNeverCreateFutureObservedBars()
    {
        double now=Midnight+8*3600;
        var history=new DayHistory();
        history.LoadJson($"{{\"version\":1,\"devices\":{{\"m\":[{Midnight-120},{Midnight+120},40,5,{Midnight+1800},{Midnight+2400},60,7,{now+600},{now+900},70,5]}}}}",now+900);
        var snapshot=history.TimelineSnapshot("m",now,TimeZoneInfo.Utc);
        Assert.Equal(120,snapshot.Bins[0].Coverage);Assert.Equal(600,snapshot.Bins[1].Coverage);
        Assert.Equal(720,snapshot.Bins.Sum(bin=>bin.Coverage));
        Assert.True(snapshot.Bins[1].Charging);
        for(int i=0;i<48;i++)if(snapshot.Start+i*1800>now){Assert.False(snapshot.Bins[i].Observed);Assert.Null(snapshot.Bins[i].Level);}
        var continuous=new DayHistory();
        continuous.Record("m",50,false,true,now-300);continuous.Record("m",50,false,true,now);continuous.Record("m",50,false,true,now+300);
        Assert.Equal(300,continuous.TimelineSnapshot("m",now,TimeZoneInfo.Utc).Bins.Sum(bin=>bin.Coverage));
    }

    [Fact]
    public void UnknownChargingAndCoarseReadingsKeepExistingCoverageSemantics()
    {
        var history=new DayHistory();
        history.Record("m",0,true,true,Midnight,chargingKnown:false,coarse:true);
        history.Record("m",0,true,true,Midnight+300,chargingKnown:false,coarse:true);
        var bin=Assert.Single(history.TimelineSnapshot("m",Midnight+300,TimeZoneInfo.Utc).Bins,cell=>cell.Coverage>0);
        Assert.Equal(300,bin.Coverage);Assert.Equal(0,bin.Level);Assert.True(bin.Observed);Assert.True(bin.Approximate);
        Assert.False(bin.ChargingKnown);Assert.False(bin.Charging);Assert.Null(bin.ChargingFraction);
    }

    [Theory]
    [InlineData(0,0,"18:00,00:00,06:00,12:00")]
    [InlineData(8,0,"02:00,08:00,14:00,20:00")]
    [InlineData(23,59,"17:59,23:59,05:59,11:59")]
    public void AxisShowsRealClockTimesAcrossDates(int hour,int minute,string expected)
    {
        var model=Model(new DayHistory().TimelineSnapshot("m",Midnight+hour*3600+minute*60,TimeZoneInfo.Utc));
        Assert.Equal(4,model.TimeTicks.Length);
        for(int i=0;i<4;i++)Assert.Equal(1d/3+(i-1)/4d,model.TimeTicks[i].Position,12);
        Assert.Equal(model.Time,model.TimeTicks[1].Label);
        Assert.Equal(model.Progress,model.TimeTicks[1].Position,12);
        Assert.Equal(expected.Split(','),model.TimeTicks.Select(tick=>tick.Label));
    }

    [Theory]
    [InlineData(3,8,23,3,"21:00,04:00,10:00,16:00")]
    [InlineData(11,1,25,5,"23:00,04:00,10:00,16:00")]
    public void DstUsesElapsedBinsAndLocalLabelsWithoutChangingCalendarContract(int month,int day,int civilHours,int elapsedToFour,string expectedTicks)
    {
        var tz=DstZone();var local=new DateTime(2026,month,day);
        double midnight=new DateTimeOffset(local,tz.GetUtcOffset(local)).ToUnixTimeSeconds();
        var four=local.AddHours(4);double now=new DateTimeOffset(four,tz.GetUtcOffset(four)).ToUnixTimeSeconds();
        var history=new DayHistory();
        for(double time=midnight-8*3600;time<=now;time+=300)history.Record("m",50,false,true,time);
        var rolling=history.TimelineSnapshot("m",now,tz);var calendar=history.Snapshot("m",now,tz);
        Assert.Equal(86400,rolling.End-rolling.Start);Assert.Equal(civilHours*3600,calendar.End-calendar.Start);
        Assert.Equal(8*3600,rolling.Bins.Sum(bin=>bin.Coverage));Assert.Equal(elapsedToFour*3600,calendar.Bins.Sum(bin=>bin.Coverage));Assert.All(rolling.Bins,bin=>Assert.InRange(bin.Coverage,0,1800));
        Assert.False(calendar.RollingTimeline);
        var rollingModel=Model(rolling,tz,48*3600);var calendarModel=Model(calendar,tz,48*3600);
        Assert.Equal(1d/3,rollingModel.Progress,12);Assert.Equal(4d/24,calendarModel.Progress,12);
        Assert.Equal(expectedTicks.Split(','),rollingModel.TimeTicks.Select(tick=>tick.Label));
        Assert.Equal(new[]{"00","06","12","18","24"},calendarModel.TimeTicks.Select(tick=>tick.Label));
        Assert.Contains(rollingModel.Bins,bin=>bin.Forecast);Assert.DoesNotContain(calendarModel.Bins,bin=>bin.Forecast);
        Assert.NotNull(rollingModel.ForecastEnd);Assert.InRange(rollingModel.ForecastEnd!.Value,rollingModel.Progress,1);
        Assert.DoesNotContain(rolling.Bins,bin=>bin.Forecast); // Model projection never mutates history.
    }

    [Theory]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    [InlineData(-1d)]
    public void TimelineRejectsInvalidInstantsLikeCalendar(double now) =>
        Assert.Throws<ArgumentOutOfRangeException>(()=>new DayHistory().TimelineSnapshot("m",now,TimeZoneInfo.Utc));

    private static TimeZoneInfo DstZone()
    {
        var start=TimeZoneInfo.TransitionTime.CreateFloatingDateRule(new DateTime(1,1,1,2,0,0),3,2,DayOfWeek.Sunday);
        var end=TimeZoneInfo.TransitionTime.CreateFloatingDateRule(new DateTime(1,1,1,2,0,0),11,1,DayOfWeek.Sunday);
        var rule=TimeZoneInfo.AdjustmentRule.CreateAdjustmentRule(new DateTime(2026,1,1),new DateTime(2026,12,31),TimeSpan.FromHours(1),start,end);
        return TimeZoneInfo.CreateCustomTimeZone("TimelineFixture",TimeSpan.FromHours(-5),"TimelineFixture","EST","EDT",[rule]);
    }
}