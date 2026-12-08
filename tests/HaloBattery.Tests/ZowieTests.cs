using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Tests.Golden;
using Xunit;
using static HaloBattery.Tests.VendorMouseQueryWire;

namespace HaloBattery.Tests;

public sealed class ZowieTests
{
    [Fact]
    public void OnlyTheTwoDocumentedBatteryRequestsAreBuilt()
    {Assert.Equal(CwRequest(),ZowieProvider.MakeCwRequest());Assert.Equal(DwRequest(),ZowieProvider.MakeDwRequest());}

    [Theory]
    [InlineData(5000,100)] [InlineData(4200,100)] [InlineData(4000,75)] [InlineData(3890,50)] [InlineData(3760,25)] [InlineData(3680,10)] [InlineData(3500,0)] [InlineData(3000,0)]
    [InlineData(4004,76)] [InlineData(4012,76)] [InlineData(3509,0)] [InlineData(3527,2)]
    public void VoltageCurveKeepsSourceKnotsClampsAndPythonRoundToEven(int mv,int expected)
    {Assert.Equal(expected,ZowieProvider.PercentFor(mv));}

    [Theory]
    [InlineData(4249,false)] [InlineData(4250,true)] [InlineData(4251,true)]
    public void InitialChargingThresholdIsInclusive4250(int mv,bool expected)
    {var t=new VendorMouseQueryTransport([]);Assert.Equal(expected,new ZowieProvider(t,t.Clock,t.Caps).UpdateTrend(0x800a,mv));t.Complete();}

    [Fact]
    public void TrendUsesInclusiveTwentyMillivoltDropAndFiftyMillivoltRiseWithIndependentPids()
    {var t=new VendorMouseQueryTransport([]);var p=new ZowieProvider(t,t.Clock,t.Caps);Assert.True(p.UpdateTrend(0x800a,4250));Assert.True(p.UpdateTrend(0x800a,4231));Assert.False(p.UpdateTrend(0x800a,4230));Assert.False(p.UpdateTrend(0x800a,4279));Assert.True(p.UpdateTrend(0x800a,4280));Assert.False(p.UpdateTrend(0x8008,3900));Assert.False(p.UpdateTrend(0x8008,3949));Assert.True(p.UpdateTrend(0x8008,3950));t.Complete();}

    [Theory]
    [InlineData(false,0xff00,"zowie:8006",false)] [InlineData(true,0x00ff,"zowie:8005",true)]
    public async Task CwCableAndReceiverKeepTheirOwnKeysAndSourceChargeSignal(bool cable,int page,string key,bool charging)
    {var a=Cw(cable:cable,page:page);var s=new List<HidReplayStep>{Enum(0x04a5,a)};CwRead(s,a,CwReply());var t=new VendorMouseQueryTransport(s);t.Caps.Set(a,output:65);var r=Assert.Single(await new ZowieProvider(t,t.Clock,t.Caps).PollAsync());Assert.Equal((key,50,charging,true),(r.Key,r.Level,r.Charging,r.Online));t.Complete();}

    [Fact]
    public async Task SimultaneousCwCableAndReceiverAreBothReportedInSourceCableFirstOrder()
    {var c=Cw("c",true);var r=Cw("r");var s=new List<HidReplayStep>{Enum(0x04a5,r,c)};CwRead(s,c,CwReply(3900,51),"c");CwRead(s,r,CwReply(3900,50),"r");var t=new VendorMouseQueryTransport(s);t.Caps.Set(c,output:65);t.Caps.Set(r,output:65);var values=await new ZowieProvider(t,t.Clock,t.Caps).PollAsync();Assert.Equal(new[]{"zowie:8005","zowie:8006"},values.Select(v=>v.Key));t.Complete();}

    [Theory]
    [InlineData(3000,0)] [InlineData(4500,100)] [InlineData(3900,0)] [InlineData(3900,101)]
    public async Task CwFallbackUsesVoltageOnlyWhenRawPercentOutsideOneToHundred(int mv,byte raw)
    {var a=Cw();var s=new List<HidReplayStep>();CwRead(s,a,CwReply(mv,raw));var t=new VendorMouseQueryTransport(s);t.Caps.Set(a,output:65);var r=await new ZowieProvider(t,t.Clock,t.Caps).ReadCwAsync(a);Assert.Equal(ZowieProvider.PercentFor(mv),r?.Level);t.Complete();}

    [Fact]
    public async Task CwZeroVoltageIsUnlinkedAndDoesNotBecomeAZeroPercentReading()
    {var a=Cw();var s=new List<HidReplayStep>();CwRead(s,a,CwReply(0,100));var t=new VendorMouseQueryTransport(s);t.Caps.Set(a,output:65);Assert.Null(await new ZowieProvider(t,t.Clock,t.Caps).ReadCwAsync(a));t.Complete();}

    [Theory]
    [InlineData(64,0xff00)] [InlineData(66,0xff00)] [InlineData(65,1)]
    public async Task CwRequiresExactOutputCapacityAndDocumentedPage(int length,int page)
    {var a=Cw(page:page);var t=new VendorMouseQueryTransport([]);t.Caps.Set(a,output:length);Assert.Null(await new ZowieProvider(t,t.Clock,t.Caps).ReadCwAsync(a));t.Complete();}

    [Theory]
    [InlineData(0x800a)] [InlineData(0x8008)]
    public async Task DwAndU2OpenReplyThenCommandAndCloseInTheSameSourceOrder(int pid)
    {var c=Dw(pid:pid);var r=Dw("r",true,pid);var s=new List<HidReplayStep>{Enum(0x04a5,c,r)};DwRead(s,c,r,DwReply());var t=new VendorMouseQueryTransport(s);t.Caps.Set(c,output:16);t.Caps.Set(r,input:16);var value=Assert.Single(await new ZowieProvider(t,t.Clock,t.Caps).PollAsync());Assert.Equal($"zowie:{pid:x4}",value.Key);Assert.Equal(ZowieProvider.PercentFor(3900),value.Level);Assert.Equal(pid==0x8008?"ZOWIE U2":"ZOWIE DW mouse",value.Name);t.Complete();}

    [Fact]
    public async Task DwDoesNotInventCwVoltageBoundsAndAcceptsItsSourcedScaledLayout()
    {var c=Dw();var r=Dw("r",true);var s=new List<HidReplayStep>();DwRead(s,c,r,DwReply(5120));var t=new VendorMouseQueryTransport(s);t.Caps.Set(c,output:16);t.Caps.Set(r,input:16);var value=await new ZowieProvider(t,t.Clock,t.Caps).ReadDwAsync([c,r],0x800a);Assert.Equal((100,true,5120),value);t.Complete();}

    [Fact]
    public async Task MissingReplyCollectionCannotOpenCommandOrSendAnyFallback()
    {var c=Dw();var t=new VendorMouseQueryTransport([]);t.Caps.Set(c,output:16);Assert.Null(await new ZowieProvider(t,t.Clock,t.Caps).ReadDwAsync([c],0x800a));t.Complete();}

    [Fact]
    public async Task DisappearanceDoesNotEraseSourceTrendHistory()
    {var t=new VendorMouseQueryTransport([Enum(0x04a5)]);var p=new ZowieProvider(t,t.Clock,t.Caps);p.UpdateTrend(0x800a,4300);var before=p.SnapshotState();Assert.Empty(await p.PollAsync());Assert.Equal(before.Trend,p.SnapshotState().Trend);t.Complete();}

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task LateDwReadOrFinalCloseCancellationRestoresTrendAndClosesBothHandles(bool close)
    {var c=Dw();var r=Dw("r",true);var s=new List<HidReplayStep>();DwRead(s,c,r,DwReply(4300));var t=new VendorMouseQueryTransport(s);t.Caps.Set(c,output:16);t.Caps.Set(r,input:16);var p=new ZowieProvider(t,t.Clock,t.Caps);var before=p.SnapshotState();using var token=new CancellationTokenSource();if(close){int closed=0;t.AfterClose=()=>{if(++closed==2)token.Cancel();};}else t.AfterRead=token.Cancel;await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>p.ReadDwAsync([c,r],0x800a,token.Token));Assert.Equal(before.Trend,p.SnapshotState().Trend);Assert.Empty(p.SnapshotState().Infos);t.Complete();}
    [Fact]
    public async Task FailedCommandOpenStillClosesThePreviouslyAcquiredReplyHandle()
    {var c=Dw();var r=Dw("r",true);var t=new VendorMouseQueryTransport([Open(r,"r"),Open(c,"c") with{Failure=new IOException("command disappeared")},Close("r")]);t.Caps.Set(c,output:16);t.Caps.Set(r,input:16);Assert.Null(await new ZowieProvider(t,t.Clock,t.Caps).ReadDwAsync([c,r],0x800a));t.Complete();}
}