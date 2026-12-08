using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Tests.Golden;
using Xunit;
using static HaloBattery.Tests.VendorMouseQueryWire;

namespace HaloBattery.Tests;

public sealed class MsiTests
{
    [Fact]
    public void LegacyAndProRequestsMatchOnlyTheTwoSourcedReadCommands()
    {Assert.Equal(MsiRequest(),MsiProvider.MakeRequest());Assert.Equal(MsiRequest(128),MsiProvider.MakeRequest(128));Assert.Equal(ProRequest(),MsiProvider.MakeProRequest());}

    [Theory]
    [InlineData(0,false)] [InlineData(100,false)] [InlineData(50,true)]
    public void LegacyParserAcceptsBothReportLayoutsAndZeroPercent(byte level,bool charging)
    {var r=MsiReply(level,charging);Assert.Equal(((int)level,charging),MsiProvider.ParseQuery(r));Assert.Equal(((int)level,charging),MsiProvider.ParseQuery([0,..r]));}

    [Fact]
    public void PrefixedFifteenByteSourceIndexErrorIsPreservedAsTypedException()
    {var shortPrefixed=new byte[15];shortPrefixed[1]=0x0f;shortPrefixed[2]=0x20;Assert.Throws<IndexOutOfRangeException>(()=>MsiProvider.ParseQuery(shortPrefixed));Assert.Equal((0,false),MsiProvider.ParseQuery(MsiReply(0)[..15]));}

    [Theory]
    [InlineData(0)] [InlineData(2)] [InlineData(14)]
    public void OtherShortLegacyRepliesAreRefusedBeforeIndexing(int length)
    {Assert.Null(MsiProvider.ParseQuery(MsiReply()[..length]));}

    [Theory]
    [InlineData(0,18)] [InlineData(77,57)] [InlineData(255,100)]
    public void Gm41CurveUsesSourceIntegerRoundingAndClamping(int raw,int expected)
    {Assert.Equal(expected,MsiProvider.Gm41Percent(raw));Assert.Equal((expected,false),MsiProvider.ParsePassive([(byte)0xa0,(byte)raw,7,0]));}

    [Fact]
    public void PassiveWrongHeaderAndTruncationNeverPublish()
    {Assert.Null(MsiProvider.ParsePassive([0xa0,1,7]));Assert.Null(MsiProvider.ParsePassive([0xa0,1,6,0]));Assert.Null(MsiProvider.ParsePassive([0xa1,1,7,0]));}

    [Theory]
    [InlineData(1,1,true)] [InlineData(100,1,true)] [InlineData(28,2,false)]
    public void ProCanonicalAndStrippedZeroReportLayoutsPreserveLevelAndCharge(byte level,byte power,bool charging)
    {var r=ProReply(level,power);Assert.Equal(((int)level,charging),MsiProvider.ParseProReply(r));Assert.Equal(((int)level,charging),MsiProvider.ParseProReply(r[1..]));}

    [Theory]
    [InlineData(0,1)] [InlineData(0,2)] [InlineData(101,1)] [InlineData(255,2)] [InlineData(50,0)] [InlineData(50,3)]
    public void ProRejectsZeroOutOfRangeAndUnknownPower(byte level,byte power)
    {Assert.Null(MsiProvider.ParseProReply(ProReply(level,power)));}

    [Fact]
    public void ProRejectsWrongTypeAndUnnormalizedSixtyFourByteTruncation()
    {var r=ProReply();r[7]=4;Assert.Null(MsiProvider.ParseProReply(r));Assert.Null(MsiProvider.ParseProReply(ProReply()[..64]));Assert.Null(MsiProvider.ParseProReply([]));}

    [Theory]
    [InlineData(0x1fc6,"MSI VERSA PRO WIRELESS","mouse")] [InlineData(0x1620,"MSI STRIKE PRO WIRELESS","keyboard")]
    public async Task BothProModelsUseExactRequestAndSourceKindWithoutCapsRequirements(int pid,string name,string kind)
    {var a=Msi(pid);var s=new List<HidReplayStep>{Enum(0x0db0,a)};ProQuery(s,a,ProReply(73,1));var t=new VendorMouseQueryTransport(s);var r=Assert.Single(await new MsiProvider(t,t.Clock,t.Caps,()=>1000).PollAsync());Assert.Equal(($"msi:{pid:x4}",name,73,true,true,kind),(r.Key,r.Name,r.Level,r.Charging,r.Online,r.Kind));Assert.Empty(t.Caps.Calls);t.Complete();}

    [Theory]
    [InlineData(0)] [InlineData(64)] [InlineData(65)] [InlineData(66)]
    public async Task ProNonnegativeShortAndPaddedWritesContinueWithoutGuessingAnotherCommand(int sent)
    {var a=Msi();var t=new VendorMouseQueryTransport([Open(a),Write(ProRequest(),sent),Read(ProReply(86,1),65),Close()]);Assert.Equal((86,true),await new MsiProvider(t,t.Clock,t.Caps,()=>t.Clock.UnixSeconds).QueryProAsync(a));t.Complete();}

    [Fact]
    public async Task ProNegativeWriteDoesNotReadAnyCachedFrame()
    {var a=Msi();var t=new VendorMouseQueryTransport([Open(a),Write(ProRequest(),-1),Close()]);Assert.Null(await new MsiProvider(t,t.Clock,t.Caps).QueryProAsync(a));t.Complete();}

    [Theory]
    [InlineData(300000,true)] [InlineData(300001,false)]
    public async Task MissingInterfaceKeepsStaleProAtInclusiveThreeHundredSecondsOnly(long age,bool retained)
    {var a=Msi();var s=new List<HidReplayStep>{Enum(0x0db0,a)};ProQuery(s,a,ProReply());s.Add(Enum(0x0db0,a with{UsagePage=1}));var t=new VendorMouseQueryTransport(s);double now=1000;var p=new MsiProvider(t,t.Clock,t.Caps,()=>now);await p.PollAsync();now=1000+age/1000d;var r=await p.PollAsync();if(retained){var value=Assert.Single(r);Assert.Equal(86,value.Level);Assert.False(value.Online);Assert.True(value.PollingStale);}else{Assert.Empty(r);Assert.Empty(p.SnapshotState());}t.Complete();}

    [Fact]
    public async Task ReenumeratedPathDoesNotReuseOldProStatusWhenFreshQueryFails()
    {var a=Msi(path:"old");var b=Msi(path:"new");var s=new List<HidReplayStep>{Enum(0x0db0,a)};ProQuery(s,a,ProReply());s.Add(Enum(0x0db0,b));s.Add(Open(b));s.Add(Write(ProRequest(),-1));s.Add(Close());var t=new VendorMouseQueryTransport(s);var p=new MsiProvider(t,t.Clock,t.Caps,()=>1000);await p.PollAsync();Assert.Empty(await p.PollAsync());Assert.Empty(p.SnapshotState());t.Complete();}

    [Fact]
    public async Task ProIsQueriedEveryPollAndActualRemovalClearsCache()
    {var a=Msi();var s=new List<HidReplayStep>{Enum(0x0db0,a)};ProQuery(s,a,ProReply(86));s.Add(Enum(0x0db0,a));ProQuery(s,a,ProReply(80));s.Add(Enum(0x0db0));var t=new VendorMouseQueryTransport(s);var p=new MsiProvider(t,t.Clock,t.Caps,()=>1000);Assert.Equal(86,Assert.Single(await p.PollAsync()).Level);Assert.Equal(80,Assert.Single(await p.PollAsync()).Level);Assert.Empty(await p.PollAsync());Assert.Empty(p.SnapshotState());t.Complete();}

    [Fact]
    public async Task LegacyReceiverWinsItsSharedKeyBeforeCableAsInSourceTable()
    {var r=Msi(0x0d3c,"r",0xff00);var c=Msi(0x0d3b,"c",0xff00);var t=new VendorMouseQueryTransport([Enum(0x0db0,c,r),Open(r),Write(MsiRequest()),Read(MsiReply(86)),Close()]);t.Caps.Set(r,input:65,output:65);t.Caps.Set(c,input:65,output:65);var v=Assert.Single(await new MsiProvider(t,t.Clock,t.Caps).PollAsync());Assert.Equal("2.4 GHz receiver",v.Via);Assert.Equal("msi:0d31",v.Key);t.Complete();}

    [Fact]
    public async Task Gm41IsPassiveAndNeverSendsAnyRequest()
    {var a=Msi(0x0d4c,page:0xff10,usage:6);var t=new VendorMouseQueryTransport([Enum(0x0db0,a),Open(a),Read([0xa0,0x4d,7,0]),Close()]);t.Caps.Set(a,input:7);var r=Assert.Single(await new MsiProvider(t,t.Clock,t.Caps).PollAsync());Assert.Equal(57,r.Level);Assert.False(r.Charging);t.Complete();}

    [Fact]
    public async Task LegacyPrefixBugClosesHandleAndRollsBackExistingProCacheTransaction()
    {var pro=Msi();var old=Msi(0x9e22,"old",0xff0d,0xb0);var malformed=new byte[15];malformed[1]=0x0f;malformed[2]=0x20;var s=new List<HidReplayStep>{Enum(0x0db0,pro)};ProQuery(s,pro,ProReply());s.Add(Enum(0x0db0,old,pro));s.Add(Open(old));s.Add(Write(MsiRequest()));s.Add(Read(malformed));s.Add(Close());var t=new VendorMouseQueryTransport(s);t.Caps.Set(old,input:65,output:65);var p=new MsiProvider(t,t.Clock,t.Caps,()=>1000);await p.PollAsync();var before=p.SnapshotState();await Assert.ThrowsAsync<IndexOutOfRangeException>(()=>p.PollAsync());AssertSameCache(before,p.SnapshotState());t.Complete();}

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task LateProReadOrFinalCloseCancellationRestoresProCacheAndClosesHandle(bool close)
    {var a=Msi();var s=new List<HidReplayStep>{Enum(0x0db0,a)};ProQuery(s,a,ProReply(86));s.Add(Enum(0x0db0,a));ProQuery(s,a,ProReply(99));var t=new VendorMouseQueryTransport(s);var p=new MsiProvider(t,t.Clock,t.Caps,()=>1000);await p.PollAsync();var before=p.SnapshotState();using var c=new CancellationTokenSource();if(close)t.AfterClose=c.Cancel;else t.AfterRead=c.Cancel;await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>p.PollAsync(c.Token));AssertSameCache(before,p.SnapshotState());t.Complete();}

    [Fact]
    public async Task ProForeignInterfacePageAndUsageCannotQuery()
    {var a=Msi();var t=new VendorMouseQueryTransport([Enum(0x0db0,a with{InterfaceNumber=2},a with{UsagePage=0xff00},a with{Usage=2})]);Assert.Empty(await new MsiProvider(t,t.Clock,t.Caps).PollAsync());Assert.Empty(t.Caps.Calls);t.Complete();}
    private static void AssertSameCache(IReadOnlyDictionary<string,MsiCachedReading> expected,IReadOnlyDictionary<string,MsiCachedReading> actual)
    {Assert.Equal(expected.Keys.OrderBy(k=>k,StringComparer.Ordinal),actual.Keys.OrderBy(k=>k,StringComparer.Ordinal));foreach(var item in expected){var got=actual[item.Key];Assert.Equal(item.Value.Path,got.Path);Assert.Equal(item.Value.Timestamp,got.Timestamp);Assert.Equal(item.Value.Status,got.Status);}}
    [Theory]
    [InlineData(0x9e22,false,false,0xff0d,0xb0,"msi:9e22")] [InlineData(0x0d3c,false,false,0xff00,1,"msi:0d31")] [InlineData(0x0d3b,true,false,0xff00,1,"msi:0d31")]
    [InlineData(0x0d4c,false,true,0xff10,6,"msi:0d41")] [InlineData(0x0d4b,true,true,0xff10,6,"msi:0d41")]
    public async Task EveryLegacyTableRowKeepsItsOwnProtocolCableViaAndZeroLevelOnlineRule(int pid,bool cable,bool passive,int page,int usage,string key)
    {var a=Msi(pid,page:page,usage:usage);var s=new List<HidReplayStep>{Enum(0x0db0,a),Open(a)};if(!passive)s.Add(Write(MsiRequest()));s.Add(Read(passive?[0xa0,0,7,0]:MsiReply(0)));s.Add(Close());var t=new VendorMouseQueryTransport(s);t.Caps.Set(a,input:65,output:65);var r=Assert.Single(await new MsiProvider(t,t.Clock,t.Caps).PollAsync());Assert.Equal(key,r.Key);Assert.Equal(passive?18:0,r.Level);Assert.Equal(passive||!cable,r.Online);Assert.Equal(cable?"USB cable":"2.4 GHz receiver",r.Via);Assert.False(r.Charging);t.Complete();}
}