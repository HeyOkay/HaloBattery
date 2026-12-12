using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Tests.Golden;
using Xunit;
using static HaloBattery.Tests.AuroraMouseWire;

namespace HaloBattery.Tests;

public sealed class LamzuTests
{
    [Fact]
    public void FeatureCommandIsExactlyTheSourceSixtyFiveByteReportZero()
    { Assert.Equal(AuroraRequest(), LamzuProvider.MakeRequest()); }

    [Theory]
    [InlineData(0,0)] [InlineData(100,1)] [InlineData(81,2)]
    public void MayaSourceParserAcceptsZeroFullAndAnyNonzeroCharge(byte level, byte charge)
    { Assert.Equal(((int)level, charge != 0), LamzuProvider.ParseFeature(AuroraReply(level,charge))); }

    [Theory]
    [InlineData(0xa1)] [InlineData(0xa2)]
    public void MayaSourceScansItsTagAndAcceptsA2UnlikeGlorious(byte status)
    { var r = AuroraReply(75,status:status); Assert.Equal((75,false),LamzuProvider.ParseFeature(r)); Assert.Equal((75,false),LamzuProvider.ParseFeature(r[1..])); }

    [Theory]
    [InlineData(0)] [InlineData(1)] [InlineData(7)] [InlineData(8)]
    public void TruncatedFeatureHasNoReading(int length)
    { Assert.Null(LamzuProvider.ParseFeature(AuroraReply()[..length])); }

    [Theory]
    [InlineData(1,0xa4)] [InlineData(6,0x82)] [InlineData(8,101)] [InlineData(8,255)]
    public void BadFeatureStatusCommandAndRangeAreRefused(int index, byte value)
    { var r=AuroraReply();r[index]=value;Assert.Null(LamzuProvider.ParseFeature(r)); }

    [Fact]
    public void MayaCollectionRequiresInterfaceTwoAndFfffButNotAnInventedUsageZeroGate()
    { var a=Maya();var wrong=a with {InterfaceNumber=1}; Assert.Equal(a,LamzuProvider.VendorCollection([wrong,a])); Assert.Null(LamzuProvider.VendorCollection([wrong,a with{UsagePage=0xffa0}])); Assert.NotNull(LamzuProvider.VendorCollection([a with{Usage=9}])); }

    [Fact]
    public async Task MayaCableWinsAndReceiverIsNeverOpened()
    { var a=Maya("receiver");var c=Maya("cable",0x001c);var s=new List<HidReplayStep>{Enum(0x373e,a,c)};MayaQuery(s,c,AuroraReply(71,1));var t=new AuroraMouseTransport(s);var r=Assert.Single(await new LamzuProvider(t,t.Clock).PollAsync());Assert.Equal(("lamzu","LAMZU Maya X",71,true,true,"mouse"),(r.Key,r.Name,r.Level,r.Charging,r.Online,r.Kind));t.Complete(); }

    [Theory]
    [InlineData(299999,true)] [InlineData(300000,false)]
    public async Task MayaSilentPresentCacheUsesStrictThreeHundredSecondBoundary(long age,bool retained)
    { var a=Maya();var s=new List<HidReplayStep>{Enum(0x373e,a)};MayaQuery(s,a,AuroraReply(81));s.Add(Enum(0x373e,a));MayaQuery(s,a,null);var t=new AuroraMouseTransport(s);var p=new LamzuProvider(t,t.Clock);await p.PollAsync();t.Clock.Milliseconds+=age-500;var r=await p.PollAsync();if(retained){var v=Assert.Single(r);Assert.Equal(81,v.Level);Assert.False(v.Online);Assert.True(v.Asleep);}else Assert.Empty(r);t.Complete(); }

    [Fact]
    public async Task UnknownMayaPidAndWrongCollectionNeverOpen()
    {var a=Maya(pid:0x0010);var t=new AuroraMouseTransport([Enum(0x373e,a),Enum(0x373e,Maya() with{InterfaceNumber=1})]);var p=new LamzuProvider(t,t.Clock);Assert.Empty(await p.PollAsync());Assert.Empty(await p.PollAsync());t.Complete();}

    // All five AtlantisProviderTest contexts in tests/test_device_pr348_lamzu.py.
    [Theory]
    [InlineData(0xf510,"LAMZU THORN","lamzu:3554f510","LAMZU Thorn (4K receiver)",false)]
    [InlineData(0xf50f,"LAMZU THORN","lamzu:3554f510","LAMZU Thorn (wired)",true)]
    [InlineData(0xf50f,"LAMZU Atlantis Pro","pulsar:3554f50d","LAMZU Atlantis Pro (wired)",true)]
    [InlineData(0xf50f,"LAMZU ATLANTIS wired","pulsar:3554f50d","LAMZU ATLANTIS wired",true)]
    [InlineData(0xf50f,"LAMZU ATLANTIß","pulsar:3554f50d","LAMZU ATLANTIß (wired)",true)]
    [InlineData(0xf50f,"LAMZU ATLANTIẞ","lamzu:3554f510","LAMZU Thorn (wired)",true)]
    [InlineData(0xf50f,"LAMZU ATLANTıS","pulsar:3554f50d","LAMZU ATLANTıS (wired)",true)]
    [InlineData(0xf50f,"LAMZU ATLANTİS","lamzu:3554f510","LAMZU Thorn (wired)",true)]
    public async Task ThornAndAtlantisSharedCablePidUseProductNameOnlyForAtlantisIdentity(int pid,string product,string key,string name,bool charging)
    {var a=Thorn(pid:pid,product:product);var s=new List<HidReplayStep>{Enum(0x3554,a)};ThornQuery(s,a,CompxReply(95,charging?(byte)1:(byte)0));var t=new AuroraMouseTransport(s);var r=Assert.Single(await new LamzuAtlantisProvider(t,t.Clock,t.Caps).PollAsync());Assert.Equal((key,name,95,charging,"lamzu"),(r.Key,r.Name,r.Level,r.Charging,r.Source));t.Complete();}

    [Fact]
    public async Task ThornCableWinsOverReceiverAndNeverSendsMayaFeatureCommand()
    {var r=Thorn("receiver");var c=Thorn("cable",0xf50f);var s=new List<HidReplayStep>{Enum(0x3554,r,c)};ThornQuery(s,c,CompxReply(95,1));var t=new AuroraMouseTransport(s);Assert.True(Assert.Single(await new LamzuAtlantisProvider(t,t.Clock,t.Caps).PollAsync()).Charging);t.Complete();}

    [Fact]
    public async Task OtherCompXPidIsNotOpenedOrQueriedForMetadata()
    {var t=new AuroraMouseTransport([Enum(0x3554,Thorn(pid:0xf58f))]);Assert.Empty(await new LamzuAtlantisProvider(t,t.Clock,t.Caps).PollAsync());Assert.Empty(t.Caps.Calls);t.Complete();}


    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task LateMayaReadOrCloseCancellationRetiresHandleAndRestoresLast(bool close)
    {var a=Maya();var s=new List<HidReplayStep>{Enum(0x373e,a)};MayaQuery(s,a,AuroraReply(73));s.Add(Enum(0x373e,a));MayaQuery(s,a,AuroraReply(99));var t=new AuroraMouseTransport(s);var p=new LamzuProvider(t,t.Clock);await p.PollAsync();var before=p.SnapshotState();using var c=new CancellationTokenSource();if(close)t.AfterClose=c.Cancel;else t.AfterRead=c.Cancel;await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>p.PollAsync(c.Token));Assert.Equal(before,p.SnapshotState());t.Complete();}

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task LateThornReadOrCloseCancellationRestoresLastAndOwnedCaps(bool close)
    {var a=Thorn();var s=new List<HidReplayStep>{Enum(0x3554,a)};ThornQuery(s,a,CompxReply(73));s.Add(Enum(0x3554,a));ThornQuery(s,a,CompxReply(99));var t=new AuroraMouseTransport(s);var p=new LamzuAtlantisProvider(t,t.Clock,t.Caps);await p.PollAsync();var before=p.SnapshotState();using var c=new CancellationTokenSource();if(close)t.AfterClose=c.Cancel;else{int reads=0;t.AfterRead=()=>{if(++reads==2)c.Cancel();};}await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>p.PollAsync(c.Token));Assert.Equal(before.Last,p.SnapshotState().Last);Assert.Equal(before.Caps.Count,p.SnapshotState().Caps.Count);t.Complete();}
    [Theory]
    [InlineData(0)] [InlineData(100)]
    public async Task ThornPreservesSourceZeroAndFullLevelAndExactPowerRequest(byte level)
    {var a=Thorn();var s=new List<HidReplayStep>();ThornQuery(s,a,CompxReply(level));var t=new AuroraMouseTransport(s);var r=await new LamzuAtlantisProvider(t,t.Clock,t.Caps).QueryAsync(a.Path);Assert.Equal(((int)level,false),r?.Power);t.Complete();}

    [Fact]
    public void ThornPickerPrefersControlButFallsBackToSourceFirstEvenWhenAllCapsAreWrong()
    {var a=Thorn("a") with{UsagePage=1,Usage=2};var b=Thorn("b");var t=new AuroraMouseTransport([]);var p=new LamzuAtlantisProvider(t,t.Clock,t.Caps);t.Caps.Set(a,output:17);t.Caps.Set(b,output:17);Assert.Equal(b,p.PickCompX([a,b]));t.Caps.Set(a,output:8);t.Caps.Set(b,output:8);p=new LamzuAtlantisProvider(t,t.Clock,t.Caps);Assert.Equal(a,p.PickCompX([a,b]));t.Complete();}

    [Theory]
    [InlineData(299999,true)] [InlineData(300000,false)]
    public async Task ThornPresentSilentCacheUsesPollStartTimeAndStrictAge(long age,bool retained)
    {var a=Thorn();var s=new List<HidReplayStep>{Enum(0x3554,a)};ThornQuery(s,a,CompxReply(73,1));s.Add(Enum(0x3554,a));ThornQuery(s,a,null);var t=new AuroraMouseTransport(s);var p=new LamzuAtlantisProvider(t,t.Clock,t.Caps);await p.PollAsync();t.Clock.Milliseconds=age;var r=await p.PollAsync();if(retained){var v=Assert.Single(r);Assert.Equal(73,v.Level);Assert.True(v.Charging);Assert.False(v.Online);Assert.True(v.Asleep);Assert.True(v.WakeOnInput);}else Assert.Empty(r);t.Complete();}

    [Fact]
    public async Task ThornRemovalDropsLastWhereMayaSourceRetainsItWithoutDisplayingAbsentDevice()
    {var a=Thorn();var s=new List<HidReplayStep>{Enum(0x3554,a)};ThornQuery(s,a,CompxReply(73));s.Add(Enum(0x3554));var t=new AuroraMouseTransport(s);var p=new LamzuAtlantisProvider(t,t.Clock,t.Caps);await p.PollAsync();Assert.NotNull(p.SnapshotState().Last);Assert.Empty(await p.PollAsync());Assert.Null(p.SnapshotState().Last);t.Complete();var m=Maya();s=[Enum(0x373e,m)];MayaQuery(s,m,AuroraReply(73));s.Add(Enum(0x373e));t=new AuroraMouseTransport(s);var maya=new LamzuProvider(t,t.Clock);await maya.PollAsync();var before=maya.SnapshotState();Assert.Empty(await maya.PollAsync());Assert.Equal(before,maya.SnapshotState());t.Complete();}

    [Fact]
    public async Task ThornEscapingOpenErrorRollsBackNewMetadataAndOtherProviderKeepsItsOwnCache()
    {var a=Thorn();var s=new List<HidReplayStep>{Enum(0x3554,a)};ThornQuery(s,a,CompxReply(73));s.Add(Enum(0x3554,a));s.Add(Open(a) with{Failure=new NotSupportedException("transaction fixture fault")});var t=new AuroraMouseTransport(s);var owner=new LamzuAtlantisProvider(t,t.Clock,t.Caps);await owner.PollAsync();var before=owner.SnapshotState();var other=new LamzuAtlantisProvider(t,t.Clock,t.Caps);await Assert.ThrowsAsync<NotSupportedException>(()=>other.PollAsync());Assert.Empty(other.SnapshotState().Caps);Assert.Null(other.SnapshotState().Last);Assert.Equal(before.Last,owner.SnapshotState().Last);Assert.Equal(before.Caps,owner.SnapshotState().Caps);t.Complete();}
    [Fact]
    public async Task MayaCancellationAtFreshTimestampRollsBackCacheAssignment()
    {var a=Maya();var s=new List<HidReplayStep>{Enum(0x373e,a)};MayaQuery(s,a,AuroraReply(99));var t=new AuroraMouseTransport(s);using var c=new CancellationTokenSource();t.Clock.OnTimeRead=c.Cancel;var p=new LamzuProvider(t,t.Clock);await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>p.PollAsync(c.Token));Assert.Null(p.SnapshotState());t.Complete();}
}