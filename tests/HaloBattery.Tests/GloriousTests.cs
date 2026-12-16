using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Tests.Golden;
using Xunit;
using static HaloBattery.Tests.AuroraMouseWire;

namespace HaloBattery.Tests;

public sealed class GloriousTests
{
    [Theory]
    [InlineData(0,7)] [InlineData(7,7)] [InlineData(64,64)] [InlineData(65,65)] [InlineData(128,128)]
    public void QueryUsesOnlySourcedCommandAndRequestedFeatureLength(int requested,int actual)
    {Assert.Equal(AuroraRequest(actual),GloriousProvider.MakeRequest(requested));}

    [Theory]
    [InlineData(0,0,false)] [InlineData(100,1,true)] [InlineData(75,2,true)] [InlineData(75,255,true)]
    public void ConfirmedAwakeZeroFullAndEveryNonzeroChargeAreAccepted(byte level,byte charge,bool expected)
    {Assert.Equal(((int)level,expected),GloriousProvider.ParseReply(AuroraReply(level,charge)));}

    [Theory]
    [InlineData(0)] [InlineData(0xa0)] [InlineData(0xa2)] [InlineData(0xa3)] [InlineData(0xa4)] [InlineData(0xff)]
    public void OnlyA1CanPublishPercentage(byte status)
    {Assert.Null(GloriousProvider.ParseReply(AuroraReply(0,status:status)));Assert.Null(GloriousProvider.ParseReply(AuroraReply(100,status:status)));Assert.True(GloriousProvider.IsBatteryFrame(AuroraReply(status:status)));}

    [Theory]
    [InlineData(0,1)] [InlineData(6,0x81)] [InlineData(8,101)] [InlineData(8,255)]
    public void WrongReportFunctionAndPercentageCannotBecomeReading(int index,byte value)
    {var r=AuroraReply();r[index]=value;Assert.Null(GloriousProvider.ParseReply(r));}

    [Theory]
    [InlineData(0)] [InlineData(1)] [InlineData(6)] [InlineData(7)] [InlineData(8)]
    public void TruncatedRepliesNeverPublishLevel(int length)
    {Assert.Null(GloriousProvider.ParseReply(AuroraReply()[..length]));}

    [Fact]
    public void CommandEchoCannotBeAConfirmedLiveZero()
    {Assert.Null(GloriousProvider.ParseReply(AuroraRequest()));Assert.Null(GloriousProvider.ParseReply(AuroraRequest(64)));}

    [Theory]
    [InlineData(0xa2)] [InlineData(0xa4)] [InlineData(0)]
    public async Task WakingAsleepAndEchoRetryOneMoreExactRequest(byte status)
    {var a=Glorious();var t=new AuroraMouseTransport([Open(a),Send(),Feature(AuroraReply(status:status)),Send(),Feature(AuroraReply(100,1)),Close()]);Assert.Equal((100,true),await new GloriousProvider(t,t.Clock,t.Caps).AskAsync(a.Path,65));Assert.Equal(new double[]{100,100},t.Clock.Delays);t.Complete();}

    [Theory]
    [InlineData(-1)] [InlineData(0)] [InlineData(12)] [InlineData(64)]
    public async Task ShortOrNegativeFeatureWriteNeverReadsQueuedFullBattery(int count)
    {var a=Glorious();var t=new AuroraMouseTransport([Open(a),Send(result:count),Close()]);Assert.Null(await new GloriousProvider(t,t.Clock,t.Caps).AskAsync(a.Path,65));t.Complete();}

    [Fact]
    public async Task RefusedCollectionContinuesToNextAndSuccessfulAnswerIsNotStale()
    {var a=Glorious("a");var b=Glorious("b",page:0xffff);var t=new AuroraMouseTransport([Enum(0x258a,a,b),Open(a),Send() with{Failure=new IOException("feature refused")},Close(),Open(b),Send(),Feature(AuroraReply()),Close()]);var r=Assert.Single(await new GloriousProvider(t,t.Clock,t.Caps).PollAsync());Assert.Equal(75,r.Level);Assert.False(r.PollingStale);t.Complete();}

    [Fact]
    public async Task RefusedDeviceDoesNotHideTheNextModelOrItsFreshValue()
    {var a=Glorious();var b=Glorious("b",0x2024);var t=new AuroraMouseTransport([Enum(0x258a,a,b),Open(a),Send() with{Failure=new IOException("feature refused")},Close(),Open(b),Send(),Feature(AuroraReply()),Close()]);var r=await new GloriousProvider(t,t.Clock,t.Caps).PollAsync();Assert.Equal(2,r.Count);Assert.Equal(("glorious:2022",(int?)null,false,true),(r[0].Key,r[0].Level,r[0].Online,r[0].PollingStale));Assert.Equal(("glorious:2024",(int?)75,true,false),(r[1].Key,r[1].Level,r[1].Online,r[1].PollingStale));t.Complete();}

    [Theory]
    [InlineData(0x2022,0x2011,"Glorious Model O Wireless")] [InlineData(0x2024,0x2013,"Glorious Model O- Wireless")]
    [InlineData(0x2023,0x2012,"Glorious Model D Wireless")] [InlineData(0x2025,0x2014,"Glorious Model D- Wireless")]
    public async Task AllFourSourceModelsUseTheirOwnCablePidAndIdentity(int pid,int wired,string name)
    {var a=Glorious(pid:pid);var c=Glorious("c",wired);var s=new List<HidReplayStep>{Enum(0x258a,a,c)};GloriousQuery(s,a,AuroraReply(75));var t=new AuroraMouseTransport(s);var r=Assert.Single(await new GloriousProvider(t,t.Clock,t.Caps).PollAsync());Assert.Equal(($"glorious:{pid:x4}",name,75,true,true),(r.Key,r.Name,r.Level,r.Charging,r.Online));t.Complete();}

    // qu1ncky/BatteryTray compx_page.rs @0d0cb99 (MIT): receiver/cable pairs read with the same report-0 query.
    [Theory]
    [InlineData(0x2027,0x2015,"Glorious Model O PRO Wireless")] [InlineData(0x2031,0x2018,"Glorious Series One PRO Wireless")]
    [InlineData(0x2039,0x201d,"Glorious Series 2 PRO")] [InlineData(0x2035,0x201b,"Glorious Model O 2 PRO 4K/8KHz")]
    [InlineData(0x2033,0x2019,"Glorious Model O 2 Wireless")] [InlineData(0x2036,0x201c,"Glorious Model D 2 PRO")]
    public async Task BatteryTrayReceiversAndCablesUseTheReportZeroQuery(int pid,int wired,string name)
    {var a=Glorious(pid:pid);var s=new List<HidReplayStep>{Enum(0x258a,a)};GloriousQuery(s,a,AuroraReply(64));var t=new AuroraMouseTransport(s);var r=Assert.Single(await new GloriousProvider(t,t.Clock,t.Caps).PollAsync());Assert.Equal(($"glorious:{pid:x4}",name,64,false,true),(r.Key,r.Name,r.Level,r.Charging,r.Online));t.Complete();
     var c=Glorious("c",wired);s=new List<HidReplayStep>{Enum(0x258a,a,c)};GloriousQuery(s,a,AuroraReply(64));t=new AuroraMouseTransport(s);r=Assert.Single(await new GloriousProvider(t,t.Clock,t.Caps).PollAsync());Assert.Equal(($"glorious:{pid:x4}",64,true),(r.Key,r.Level,r.Charging));t.Complete();}

    [Theory]
    [InlineData(0x2015)] [InlineData(0x2018)] [InlineData(0x2019)] [InlineData(0x201b)] [InlineData(0x201c)] [InlineData(0x201d)]
    public async Task NewCableIdsAloneAreNeverOpened(int wired)
    {var t=new AuroraMouseTransport([Enum(0x258a,Glorious(pid:wired))]);Assert.Empty(await new GloriousProvider(t,t.Clock,t.Caps).PollAsync());Assert.Empty(t.Caps.Calls);t.Complete();}

    [Fact]
    public async Task CableWithoutReceiverDoesNotCreateInventedReading()
    {var t=new AuroraMouseTransport([Enum(0x258a,Glorious(pid:0x2011))]);Assert.Empty(await new GloriousProvider(t,t.Clock,t.Caps).PollAsync());Assert.Empty(t.Caps.Calls);t.Complete();}

    [Fact]
    public async Task SilentReceiverWithCableIsOnlineAndChargingEvenWithoutHistoricalPercentage()
    {var a=Glorious();var s=new List<HidReplayStep>{Enum(0x258a,a,Glorious("c",0x2011))};GloriousQuery(s,a,null);var t=new AuroraMouseTransport(s);var r=Assert.Single(await new GloriousProvider(t,t.Clock,t.Caps).PollAsync());Assert.Null(r.Level);Assert.True(r.Online);Assert.True(r.Charging);t.Complete();}

    [Theory]
    [InlineData(299999,true)] [InlineData(300000,false)]
    public async Task UnwiredSilentCacheUsesStrictAgeBoundary(long age,bool retained)
    {var a=Glorious();var s=new List<HidReplayStep>{Enum(0x258a,a)};GloriousQuery(s,a,AuroraReply(73));s.Add(Enum(0x258a,a));GloriousQuery(s,a,null);var t=new AuroraMouseTransport(s);t.Clock.AdvanceDelays=false;var p=new GloriousProvider(t,t.Clock,t.Caps);await p.PollAsync();t.Clock.Milliseconds+=age;var r=Assert.Single(await p.PollAsync());Assert.Equal(retained?(int?)73:null,r.Level);Assert.False(r.Online);Assert.False(r.Charging);t.Complete();}

    [Fact]
    public async Task ForeignFrameSetsBusyOnlyForItsOwnModelAndA2DoesNotSetBusy()
    {var a=Glorious();var b=Glorious("b",0x2024);var foreign=AuroraReply();foreign[6]=0;var t=new AuroraMouseTransport([Enum(0x258a,a,b),Open(a),Send(),Feature(foreign),Send(),Feature(),Close(),Open(b),Send(),Feature(AuroraReply(status:0xa2)),Send(),Feature(),Close()]);var p=new GloriousProvider(t,t.Clock,t.Caps);var r=await p.PollAsync();Assert.Equal(2,r.Count);Assert.All(r,v=>Assert.False(v.Online));Assert.Equal(1,p.Diagnostics.Count(line=>line.Contains("another app",StringComparison.Ordinal)));t.Complete();}

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task LateFeatureOrCloseCancellationRollsBackAllPerModelState(bool close)
    {var a=Glorious();var s=new List<HidReplayStep>{Enum(0x258a,a)};GloriousQuery(s,a,AuroraReply(73));s.Add(Enum(0x258a,a));GloriousQuery(s,a,AuroraReply(99));var t=new AuroraMouseTransport(s);var p=new GloriousProvider(t,t.Clock,t.Caps);await p.PollAsync();var before=p.SnapshotState();using var c=new CancellationTokenSource();if(close)t.AfterClose=c.Cancel;else t.AfterRead=c.Cancel;await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>p.PollAsync(c.Token));Assert.Equal(before.Last,p.SnapshotState().Last);Assert.Equal(before.Busy,p.SnapshotState().Busy);Assert.Equal(before.Refused,p.SnapshotState().Refused);t.Complete();}
    [Fact]
    public void PickerPreservesVendorOrderWithinPreferredAndFallbackPartitions()
    {var a=Glorious("a");var b=Glorious("b");var c=Glorious("c");var nonVendor=Glorious("mouse",page:1);var t=new AuroraMouseTransport([]);t.Caps.Set(a,feature:64);t.Caps.Set(b,feature:65);var p=new GloriousProvider(t,t.Clock,t.Caps);Assert.Equal(new[]{b,c,a},p.Pick([a,nonVendor,b,c]));t.Complete();}

    [Fact]
    public async Task EscapingSecondDeviceFaultRestoresFirstDeviceCacheWrittenEarlierInSamePoll()
    {var a=Glorious();var b=Glorious("b",0x2024);var t=new AuroraMouseTransport([Enum(0x258a,a,b),Open(a),Send(),Feature(AuroraReply(99)),Close(),Open(b),Send(),Feature() with{Failure=new NotSupportedException("transaction fixture fault")},Close()]);var p=new GloriousProvider(t,t.Clock,t.Caps);await Assert.ThrowsAsync<NotSupportedException>(()=>p.PollAsync());Assert.Empty(p.SnapshotState().Last);Assert.Empty(p.SnapshotState().Busy);Assert.Empty(p.SnapshotState().Refused);t.Complete();}

    [Fact]
    public async Task CancellationAfterFreshCacheAssignmentRollsItBackBeforePublication()
    {var a=Glorious();var s=new List<HidReplayStep>{Enum(0x258a,a)};GloriousQuery(s,a,AuroraReply(99));var t=new AuroraMouseTransport(s);using var c=new CancellationTokenSource();t.Clock.OnTimeRead=c.Cancel;var p=new GloriousProvider(t,t.Clock,t.Caps);await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>p.PollAsync(c.Token));Assert.Empty(p.SnapshotState().Last);t.Complete();}
}