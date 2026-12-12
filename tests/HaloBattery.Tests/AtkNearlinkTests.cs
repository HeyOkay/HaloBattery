using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Tests.Golden;
using Xunit;
using static HaloBattery.Tests.MouseActivityWire;

namespace HaloBattery.Tests;

public sealed class AtkNearlinkTests
{
    [Theory]
    [InlineData(1,5)] [InlineData(258,4)] [InlineData(65535,5)] [InlineData(65536,5)]
    public void RequestHasLittleEndianCodeAndSourcedCommandWithoutChecksum(int code,int report)
    {Assert.Equal(NearRequest(code,report),AtkNearlinkProvider.MakeRequest(code,report));}

    [Theory]
    [InlineData(0,0,false)] [InlineData(100,1,true)] [InlineData(91,255,true)]
    public void NativePercentRangeIncludesZeroAndAllNonzeroChargingFlags(byte level,byte power,bool charging)
    {Assert.Equal(((int)level,charging),AtkNearlinkProvider.ParsePower(NearReply(level,power),5));}

    [Fact]
    public void SourceDoesNotRequireRequestCodeEchoOrInventChecksumValidation()
    {var r=NearReply(code:0xdead);r[63]=0xff;Assert.Equal((91,false),AtkNearlinkProvider.ParsePower(r,5));}

    [Theory]
    [InlineData(0)] [InlineData(3)] [InlineData(10)] [InlineData(63)]
    public void ShortPowerFrameIsRefused(int length)
    {Assert.Null(AtkNearlinkProvider.ParsePower(NearReply()[..length],5));}

    [Theory]
    [InlineData(0,4)] [InlineData(3,255)] [InlineData(8,101)] [InlineData(8,255)]
    public void WrongReportAsleepCommandAndOutOfRangePercentAreRefused(int index,byte value)
    {var r=NearReply();r[index]=value;Assert.Null(AtkNearlinkProvider.ParsePower(r,5));}

    [Fact]
    public void NextCodeStartsAtOneWrapsUshortAndNeverEmitsZero()
    {var t=new MouseActivityTransport([]);var p=new AtkNearlinkProvider(t,t.Clock,t.Caps);for(int i=1;i<=65535;i++)Assert.Equal(i,p.NextCode());Assert.Equal(1,p.NextCode());t.Complete();}

    [Theory]
    [InlineData(false,5,"ATK X1 Ultimate (2.4 GHz)","atk_nearlink:108c")]
    [InlineData(true,4,"ATK X1 Ultimate (wired)","atk_nearlink:108b")]
    public async Task EachSourcePidUsesItsOwnCollectionReportAndSeparateIdentity(bool cable,int report,string name,string key)
    {var a=Nearlink(cable:cable);var s=new List<HidReplayStep>{Enum(0x373b,a)};NearQuery(s,a,NearReply(97,cable?(byte)1:(byte)0,report),report:report);var t=new MouseActivityTransport(s);var r=Assert.Single(await new AtkNearlinkProvider(t,t.Clock,t.Caps).PollAsync());Assert.Equal((key,name,97,cable,true,"mouse"),(r.Key,r.Name,r.Level,r.Charging,r.Online,r.Kind));t.Complete();}

    [Fact]
    public async Task SimultaneousReceiverAndCableRemainTwoSourceIdentitiesInModelOrder()
    {var r=Nearlink("r");var c=Nearlink("c",true);var s=new List<HidReplayStep>{Enum(0x373b,c,r)};NearQuery(s,r,NearReply(91),id:"r");NearQuery(s,c,NearReply(97,1,4,code:2),code:2,report:4,id:"c");var t=new MouseActivityTransport(s);var values=await new AtkNearlinkProvider(t,t.Clock,t.Caps).PollAsync();Assert.Equal(new[]{"atk_nearlink:108c","atk_nearlink:108b"},values.Select(v=>v.Key));Assert.Equal(new int?[]{91,97},values.Select(v=>v.Level));t.Complete();}

    [Theory]
    [InlineData(0)] [InlineData(13)] [InlineData(63)] [InlineData(65)]
    public async Task KnownWrongOutputCapsNeverFallBackToAnotherVendorPage(int length)
    {var a=Nearlink();var b=a with{Path="other"u8.ToArray(),UsagePage=0xffb2};var t=new MouseActivityTransport([Enum(0x373b,a,b)]);t.Caps.Set(a,output:length);t.Caps.Set(b,output:64);Assert.Empty(await new AtkNearlinkProvider(t,t.Clock,t.Caps).PollAsync());Assert.Single(t.Caps.Calls);t.Complete();}

    [Fact]
    public void UnknownCapsAreCachedAndInterfaceNumberIsNotAnInventedGate()
    {var a=Nearlink() with{InterfaceNumber=9};var t=new MouseActivityTransport([]);var p=new AtkNearlinkProvider(t,t.Clock,t.Caps);Assert.Equal(a,p.Pick([a],0xffb3));Assert.Equal(a,p.Pick([a],0xffb3));Assert.Single(t.Caps.Calls);Assert.Single(p.SnapshotState().Caps);t.Complete();}

    [Fact]
    public async Task MissingControlPageWrongUsageAndUnknownPidNeverOpenOrQueryUnrelatedCaps()
    {var a=Nearlink();var t=new MouseActivityTransport([Enum(0x373b,a with{UsagePage=0xffb2}),Enum(0x373b,a with{Usage=2}),Enum(0x373b,a with{ProductId=0x1234})]);var p=new AtkNearlinkProvider(t,t.Clock,t.Caps);for(int i=0;i<3;i++)Assert.Empty(await p.PollAsync());Assert.Empty(t.Caps.Calls);t.Complete();}

    [Fact]
    public async Task FourStaleFramesAreDrainedThenSourceStillWritesPowerRequest()
    {var a=Nearlink();var s=new List<HidReplayStep>{Open(a)};for(int i=0;i<4;i++)s.Add(Read(NearReply(99),30));s.Add(Write(NearRequest()));s.Add(Read(NearReply(42)));s.Add(Close());var t=new MouseActivityTransport(s);Assert.Equal(NearReply(42),await new AtkNearlinkProvider(t,t.Clock,t.Caps).QueryAsync(a.Path,5));t.Complete();}

    [Fact]
    public async Task AsleepEventIsSkippedAndDoesNotPreventLaterLiveAnswer()
    {var a=Nearlink();var t=new MouseActivityTransport([Open(a),Read(timeout:30),Write(NearRequest()),Read(NearReply(command:255)),Read(NearReply(41)),Close()]);Assert.Equal(NearReply(41),await new AtkNearlinkProvider(t,t.Clock,t.Caps).QueryAsync(a.Path,5));Assert.Equal(new double[]{20},t.Clock.Delays);t.Complete();}

    [Fact]
    public async Task PresentSilentReceiverRetainsLevelIndefinitelyAndRemovalAloneDropsIt()
    {var a=Nearlink();var s=new List<HidReplayStep>{Enum(0x373b,a)};NearQuery(s,a,NearReply());s.Add(Enum(0x373b,a));NearQuery(s,a,null,2);s.Add(Enum(0x373b));var t=new MouseActivityTransport(s);var p=new AtkNearlinkProvider(t,t.Clock,t.Caps);await p.PollAsync();t.Clock.Milliseconds=86400000;var r=Assert.Single(await p.PollAsync());Assert.Equal(91,r.Level);Assert.False(r.Online);Assert.True(r.Asleep);Assert.True(r.WakeOnInput);Assert.Empty(await p.PollAsync());Assert.Empty(p.SnapshotState().Last);t.Complete();}

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task LateReadOrFinalCloseCancellationRestoresRequestCodeLastAndCaps(bool close)
    {var a=Nearlink();var s=new List<HidReplayStep>{Enum(0x373b,a)};NearQuery(s,a,NearReply(73));s.Add(Enum(0x373b,a));NearQuery(s,a,NearReply(99),2);var t=new MouseActivityTransport(s);var p=new AtkNearlinkProvider(t,t.Clock,t.Caps);await p.PollAsync();var before=p.SnapshotState();using var c=new CancellationTokenSource();if(close)t.AfterClose=c.Cancel;else{int reads=0;t.AfterRead=()=>{if(++reads==2)c.Cancel();};}await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>p.PollAsync(c.Token));var after=p.SnapshotState();Assert.Equal(before.RequestCode,after.RequestCode);Assert.Equal(before.Last,after.Last);Assert.Equal(before.Caps,after.Caps);t.Complete();}

    [Fact]
    public async Task EscapingSecondDeviceFaultRollsBackEarlierFirstDeviceCommit()
    {var r=Nearlink("r");var c=Nearlink("c",true);var s=new List<HidReplayStep>{Enum(0x373b,r,c)};NearQuery(s,r,NearReply(),id:"r");s.Add(Open(c,"c"));s.Add(Read(timeout:30,id:"c"));s.Add(Write(NearRequest(2,4),id:"c") with{Failure=new NotSupportedException("transaction fixture fault")});s.Add(Close("c"));var t=new MouseActivityTransport(s);var p=new AtkNearlinkProvider(t,t.Clock,t.Caps);await Assert.ThrowsAsync<NotSupportedException>(()=>p.PollAsync());Assert.Equal(0,p.SnapshotState().RequestCode);Assert.Empty(p.SnapshotState().Last);Assert.Empty(p.SnapshotState().Caps);t.Complete();}
    [Theory]
    [InlineData(-2,65535)] [InlineData(-1,1)] [InlineData(65535,1)] [InlineData(int.MaxValue,1)]
    public void RestoredCounterUsesPythonModuloAndAlwaysSkipsZero(int restored,int expected)
    {var t=new MouseActivityTransport([]);var p=new AtkNearlinkProvider(t,t.Clock,t.Caps);p.RestoreState(p.SnapshotState() with{RequestCode=restored});Assert.Equal(expected,p.NextCode());t.Complete();}

    [Theory]
    [InlineData(-2,65535)] [InlineData(-1,1)] [InlineData(65535,1)] [InlineData(int.MaxValue,1)]
    public async Task LateCancellationRestoresEvenAnImportedOutOfRangeCounter(int restored,int emitted)
    {var a=Nearlink();var s=new List<HidReplayStep>();NearQuery(s,a,NearReply(code:emitted),emitted);var t=new MouseActivityTransport(s);var p=new AtkNearlinkProvider(t,t.Clock,t.Caps);p.RestoreState(p.SnapshotState() with{RequestCode=restored});using var c=new CancellationTokenSource();t.AfterClose=c.Cancel;await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>p.QueryAsync(a.Path,5,c.Token));Assert.Equal(restored,p.SnapshotState().RequestCode);t.Complete();}

    [Fact]
    public void CancelledMetadataSelectionRestoresOnlyItsOwnProviderCache()
    {var a=Nearlink();var t=new MouseActivityTransport([]);var first=new AtkNearlinkProvider(t,t.Clock,t.Caps);Assert.NotNull(first.Pick([a],0xffb3));var before=first.SnapshotState();var second=new AtkNearlinkProvider(t,t.Clock,t.Caps);using var c=new CancellationTokenSource();t.Caps.AfterGet=c.Cancel;Assert.ThrowsAny<OperationCanceledException>(()=>second.Pick([a],0xffb3,c.Token));Assert.Empty(second.SnapshotState().Caps);Assert.Equal(before.Caps,first.SnapshotState().Caps);t.Complete();}
}