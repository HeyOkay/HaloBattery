using System.Security.Cryptography;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Tests.Golden;
using Xunit;
using static HaloBattery.Tests.ReceiverPushWire;

namespace HaloBattery.Tests;

public sealed class EweadnYdxTests
{
    private static string Key(HaloBattery.Core.Transport.HidDeviceInfo info)=>"eweadn_ydx:"+Convert.ToHexString(SHA1.HashData(EndgameWeProvider.ReceiverPath(info.Path))).ToLowerInvariant()[..12];

    [Theory]
    [InlineData(0,0,1,0,false,true,true)] [InlineData(100,0,1,100,false,true,true)] [InlineData(70,1,1,70,true,true,true)] [InlineData(70,2,1,100,false,true,true)] [InlineData(70,255,1,70,false,true,false)] [InlineData(255,255,0,null,false,false,false)]
    public void InputFourPreservesSourceOfflineAndKnownFullChargeSemantics(byte raw,byte charge,byte online,int? level,bool charging,bool linked,bool known)
    {Assert.Equal((level,charging,linked,known),EweadnYdxProvider.ParseStatus(YdxStatus(raw,charge,online)));}

    [Theory]
    [InlineData(101)] [InlineData(255)]
    public void InvalidRawPercentCannotBecomeFullFromChargeTwo(byte level)
    {Assert.Null(EweadnYdxProvider.ParseStatus(YdxStatus(level,2)));}

    [Theory]
    [InlineData(0)] [InlineData(1)] [InlineData(31)] [InlineData(33)]
    public void StatusRequiresExactlyThirtyTwoBytes(int length)
    {var r=new byte[length];YdxStatus().AsSpan(0,Math.Min(32,length)).CopyTo(r);Assert.Null(EweadnYdxProvider.ParseStatus(r));}

    [Fact]
    public void WrongReportAndUnknownLinkAreRefused()
    {var r=YdxStatus();r[0]=5;Assert.Null(EweadnYdxProvider.ParseStatus(r));Assert.Null(EweadnYdxProvider.ParseStatus(YdxStatus(online:2)));}

    [Fact]
    public void CompleteDescriptorRolesAndSplitMainItemsUseGlobalReportState()
    {Assert.Equal("input",EweadnYdxProvider.DescriptorRole(InputDescriptor()));Assert.Equal("feature",EweadnYdxProvider.DescriptorRole(FeatureDescriptor()));Assert.Equal("input",EweadnYdxProvider.DescriptorRole(Convert.FromHexString("8504750895108102A4850775019501B4950F8102")));}

    [Theory]
    [InlineData("85047508951F85078102")] [InlineData("85057508951F8507B102")] [InlineData("8504750895")] [InlineData("FE010000")] [InlineData("B4")] [InlineData("A4")] [InlineData("85047508951F80")]
    public void DescriptorSubstringsTruncationLongItemsAndInvalidPushPopFailClosed(string hex)
    {Assert.Null(EweadnYdxProvider.DescriptorRole(Convert.FromHexString(hex)));}

    [Fact]
    public void DescriptorMixedRolesOutputsWrongLengthsOrExcessiveDepthAreNotGuessed()
    {Assert.Null(EweadnYdxProvider.DescriptorRole([..InputDescriptor(),..FeatureDescriptor()]));Assert.Null(EweadnYdxProvider.DescriptorRole([..InputDescriptor(),0x91,2]));Assert.Null(EweadnYdxProvider.DescriptorRole(new byte[4097]));Assert.Null(EweadnYdxProvider.DescriptorRole(Enumerable.Repeat((byte)0xa4,17).ToArray()));Assert.Null(EweadnYdxProvider.DescriptorRole(Convert.FromHexString("85047508951E8102")));}

    [Theory]
    [InlineData(32,0,32)] [InlineData(64,0,0)] [InlineData(32,1,0)] [InlineData(-1,0,0)]
    public void RejectedNativeCapsNeverFallBackToAValidLegacyDescriptor(int input,int output,int feature)
    {var a=Ydx();var t=new ReceiverPushTransport([Open(a),Lengths(input,output,feature),Close()]);using(var dev=t.OpenPath(a.Path))Assert.Null(EweadnYdxProvider.CollectionRole(dev));t.Complete();}

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public void ExplicitLegacyBackendUsesOnlyDescriptorRole(bool feature)
    {var a=Ydx();var t=new ReceiverPushTransport([Open(a),Descriptor(feature?FeatureDescriptor():InputDescriptor()),Close()]);using(var dev=t.OpenPath(a.Path))Assert.Equal(feature?"feature":"input",EweadnYdxProvider.CollectionRole(dev,true));t.Complete();}

    [Fact]
    public async Task CachedCapsDetermineTwoRolesAndOnlyGetFiveTriggersFreshInputFour()
    {var i=Ydx();var f=Ydx(collection:4);var s=new List<HidReplayStep>{Enum(0x04f3,i,f)};YdxSetup(s,i,f);s.Add(Read(32,100,YdxStatus(),"i"));YdxClose(s);var t=new ReceiverPushTransport(s);var p=new EweadnYdxProvider(t,t.Clock,monotonicSeconds:()=>t.Clock.Milliseconds/1000d);var r=Assert.Single(await p.PollAsync());Assert.Equal(("EWEADN X23 Pro",70,false,true,true,true),(r.Name,r.Level,r.Charging,r.Online,r.ChargingKnown,r.WakeOnInput));Assert.Equal(Key(i),r.Key);Assert.Single(p.SnapshotState().Last);t.Complete();}

    [Fact]
    public async Task ThirtyTwoStaleFramesBoundDrainAndDeferWithoutTriggerOrBlockingModeReset()
    {var i=Ydx();var f=Ydx(collection:4);var s=new List<HidReplayStep>{Open(i,"i"),Lengths(input:32,id:"i"),Open(f,"f"),Lengths(feature:32,id:"f"),Nonblock(true,"i")};for(int n=0;n<32;n++)s.Add(Read(32,0,YdxStatus(99),"i"));YdxClose(s);var t=new ReceiverPushTransport(s);var r=await new EweadnYdxProvider(t,t.Clock,monotonicSeconds:()=>0).ReadAsync([i,f],1.5);Assert.True(r.Deferred);Assert.Null(r.Reading);t.Complete();}

    [Fact]
    public async Task ExpiredBudgetCannotOpenOrTriggerAnything()
    {var t=new ReceiverPushTransport([]);var p=new EweadnYdxProvider(t,t.Clock,monotonicSeconds:()=>0);var r=await p.ReadAsync([Ydx(),Ydx(collection:4)],-1);Assert.True(r.Deferred);t.Complete();}

    [Fact]
    public async Task LateResponseAfterItsBudgetIsDeferredInsteadOfFresh()
    {var i=Ydx();var f=Ydx(collection:4);var s=new List<HidReplayStep>();YdxSetup(s,i,f);s.Add(Read(32,100,YdxStatus(90),"i"));YdxClose(s);var t=new ReceiverPushTransport(s);double now=0;int reads=0;t.AfterRead=()=>{if(++reads==3)now=1.5;};var r=await new EweadnYdxProvider(t,t.Clock,monotonicSeconds:()=>now).ReadAsync([i,f],1.5);Assert.True(r.Deferred);Assert.Null(r.Reading);t.Complete();}

    [Fact]
    public async Task SilentFirstReceiverGetsOnlyItsFairRemainingBudgetAndCannotStarveSecond()
    {var i=Ydx();var f=Ydx(collection:4);var j=Ydx("second");var g=Ydx("second",4);var s=new List<HidReplayStep>{Enum(0x04f3,i,f,j,g)};YdxSetup(s,i,f);for(int n=0;n<7;n++)s.Add(Read(32,100,id:"i"));s.Add(Read(32,50,id:"i"));YdxClose(s);YdxSetup(s,j,g,"b");s.Add(Read(32,100,YdxStatus(),"bi"));YdxClose(s,"b");var t=new ReceiverPushTransport(s);var values=await new EweadnYdxProvider(t,t.Clock,monotonicSeconds:()=>t.Clock.Milliseconds/1000d).PollAsync();Assert.Equal(2,values.Count);Assert.Null(values[0].Level);Assert.False(values[0].Online);Assert.False(values[0].PollingStale);Assert.Equal(70,values[1].Level);Assert.True(values[1].Online);Assert.InRange(t.Clock.Milliseconds,750,1501);t.Complete();}

    [Fact]
    public async Task MaxReceiverByteOrderPruningRotationAndDeferredFlagsPreserveIndependentCacheMaps()
    {var infos=Enumerable.Range(0,257).SelectMany(n=>new[]{Ydx(n.ToString()),Ydx(n.ToString(),4)}).ToArray();var sorted=infos.Where((_,n)=>n%2==0).OrderBy(x=>Convert.ToHexString(EndgameWeProvider.ReceiverPath(x.Path)),StringComparer.Ordinal).ToArray();var dict=new Dictionary<string,DeviceStatus>();var ui=new Dictionary<string,object?>{{"tag","seed"}};foreach(var info in sorted){string key=Key(info);dict[key]=new(key,"EWEADN X23 Pro",70,true,true,"eweadn_ydx",Kind:"mouse",WakeOnInput:true,ChargingKnown:true,PollingPaused:true,UiParams:ui);}var t=new ReceiverPushTransport([Enum(0x04f3,infos),Enum(0x04f3)]);int calls=0;var p=new EweadnYdxProvider(t,t.Clock,monotonicSeconds:()=>calls++==0?0:2);p.RestoreState(new(999,dict));ui["tag"]="mutated";var values=await p.PollAsync();Assert.Equal(256,values.Count);Assert.Equal((999%256+1)%256,p.SnapshotState().Cursor);var kept=p.SnapshotState();Assert.Equal(256,kept.Last.Count);Assert.DoesNotContain(Key(sorted[^1]),kept.Last.Keys);Assert.All(values,r=>{Assert.False(r.Online);Assert.False(r.Charging);Assert.False(r.ChargingKnown);Assert.True(r.PollingStale);Assert.False(r.PollingPaused);Assert.False(r.WakeOnInput);Assert.Equal("seed",r.UiParams["tag"]);Assert.NotSame(r.UiParams,kept.Last[r.Key].UiParams);Assert.True(kept.Last[r.Key].Charging);Assert.False(kept.Last[r.Key].PollingStale);});Assert.Empty(await p.PollAsync());Assert.Empty(p.SnapshotState().Last);Assert.Equal(0,p.SnapshotState().Cursor);t.Complete();}

    [Theory]
    [InlineData(0)] [InlineData(1)] [InlineData(2)] [InlineData(3)] [InlineData(4)]
    public async Task StrictTargetGatesNeverOpenForeignOrOsCollections(int kind)
    {var i=Ydx();i=kind switch{0=>i with{VendorId=0xdead},1=>i with{ProductId=0x026e},2=>i with{InterfaceNumber=0},3=>i with{UsagePage=1},_=>i with{Usage=1}};var t=new ReceiverPushTransport([Enum(0x04f3,i)]);Assert.Empty(await new EweadnYdxProvider(t,t.Clock,monotonicSeconds:()=>0).PollAsync());t.Complete();}

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task LateInputOrFinalCloseCancellationRestoresCursorAndCacheAndRetiresBoth(bool close)
    {var i=Ydx();var f=Ydx(collection:4);var s=new List<HidReplayStep>{Enum(0x04f3,i,f)};YdxSetup(s,i,f);s.Add(Read(32,100,YdxStatus(),"i"));YdxClose(s);var t=new ReceiverPushTransport(s);var p=new EweadnYdxProvider(t,t.Clock,monotonicSeconds:()=>t.Clock.Milliseconds/1000d);using var c=new CancellationTokenSource();if(close){int closed=0;t.AfterClose=()=>{if(++closed==2)c.Cancel();};}else{int reads=0;t.AfterRead=()=>{if(++reads==3)c.Cancel();};}await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>p.PollAsync(c.Token));Assert.Equal(0,p.SnapshotState().Cursor);Assert.Empty(p.SnapshotState().Last);t.Complete();}
    [Fact]
    public async Task RejectedInjectedNullCapsNeverUseOptionalValidMetadataOrDescriptor()
    {var i=Ydx();var f=Ydx(collection:4);var t=new ReceiverPushTransport([Open(i,"i"),new(HidReplayOperation.GetReportLengths){DeviceId="i",ReportLengths=null},Close("i")]);t.Caps.Set(i,input:32);var p=new EweadnYdxProvider(t,t.Clock,t.Caps,()=>0);var result=await p.ReadAsync([i,f],1.5);Assert.False(result.Deferred);Assert.Null(result.Reading);Assert.Empty(t.Caps.Calls);t.Complete();}

    [Fact]
    public async Task SourceZeroReceiversLeftThrowsAfterGetAndFinallyClosesBoth()
    {var i=Ydx();var f=Ydx(collection:4);var s=new List<HidReplayStep>();YdxSetup(s,i,f);YdxClose(s);var t=new ReceiverPushTransport(s);await Assert.ThrowsAsync<DivideByZeroException>(()=>new EweadnYdxProvider(t,t.Clock,monotonicSeconds:()=>0).ReadAsync([i,f],1.5,0));t.Complete();}

    [Fact]
    public async Task ExplicitReadDelegateReceivesOrderedGroupsSharedDeadlineAndRemainingCount()
    {var i=Ydx();var f=Ydx(collection:4);var j=Ydx("second");var g=Ydx("second",4);var t=new ReceiverPushTransport([Enum(0x04f3,j,g,i,f)]);var calls=new List<(byte[] Path,double Deadline,int Left)>();var p=new EweadnYdxProvider(t,t.Clock,monotonicSeconds:()=>0,readOverride:(entries,deadline,left)=>{Assert.Equal(2,entries.Count);calls.Add((entries[0].Path.ToArray(),deadline,left));return new(false,(70,false,true,true));});var r=await p.PollAsync();Assert.Equal(2,r.Count);Assert.Equal(2,calls.Count);Assert.Equal(i.Path,calls[0].Path);Assert.Equal(j.Path,calls[1].Path);Assert.All(calls,c=>Assert.Equal(1.5,c.Deadline));Assert.Equal(new[]{2,1},calls.Select(c=>c.Left));Assert.Equal(2,p.SnapshotState().Last.Count);t.Complete();}

    [Fact]
    public async Task CancellationInsideReadDelegateRestoresPrePruneCacheAndCursor()
    {var i=Ydx();var f=Ydx(collection:4);var t=new ReceiverPushTransport([Enum(0x04f3,i,f)]);using var c=new CancellationTokenSource();int calls=0;var p=new EweadnYdxProvider(t,t.Clock,monotonicSeconds:()=>0,readOverride:(entries,deadline,left)=>{calls++;c.Cancel();return new(false,(70,false,true,true));});var old=new DeviceStatus("old-key","old",55,Source:"eweadn_ydx");p.RestoreState(new(3,new Dictionary<string,DeviceStatus>{{old.Key,old}}));await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>p.PollAsync(c.Token));Assert.Equal(1,calls);Assert.Equal(3,p.SnapshotState().Cursor);var restored=p.SnapshotState().Last[old.Key];Assert.Equal(old with{UiParams=restored.UiParams},restored);Assert.Equal(old.UiParams,restored.UiParams);t.Complete();}
    [Fact]
    public async Task FreshReadDelegateCannotGrowCacheBeyondFirstTwoHundredFiftySixSortedReceivers()
    {var infos=Enumerable.Range(0,257).SelectMany(n=>new[]{Ydx(n.ToString()),Ydx(n.ToString(),4)}).ToArray();var sorted=infos.Where((_,n)=>n%2==0).OrderBy(x=>Convert.ToHexString(EndgameWeProvider.ReceiverPath(x.Path)),StringComparer.Ordinal).ToArray();var t=new ReceiverPushTransport([Enum(0x04f3,infos)]);var calls=new List<(string Key,int Left)>();var p=new EweadnYdxProvider(t,t.Clock,monotonicSeconds:()=>0,readOverride:(entries,deadline,left)=>{Assert.Equal(1.5,deadline);calls.Add((Key(entries[0]),left));return new(false,(70,false,true,true));});var r=await p.PollAsync();Assert.Equal(256,r.Count);Assert.Equal(sorted.Take(256).Select(Key),calls.Select(c=>c.Key));Assert.Equal(Enumerable.Range(1,256).Reverse(),calls.Select(c=>c.Left));Assert.Equal(256,p.SnapshotState().Last.Count);Assert.DoesNotContain(Key(sorted[^1]),p.SnapshotState().Last.Keys);t.Complete();}

    [Fact]
    public async Task FirstCloseUnexpectedFailureStillClosesSecondAndRestoresPrePollState()
    {var i=Ydx();var f=Ydx(collection:4);var s=new List<HidReplayStep>{Enum(0x04f3,i,f)};YdxSetup(s,i,f);s.Add(Read(32,100,YdxStatus(),"i"));s.Add(Close("i") with{Failure=new NotSupportedException("close fixture")});s.Add(Close("f"));var t=new ReceiverPushTransport(s);var p=new EweadnYdxProvider(t,t.Clock,monotonicSeconds:()=>0);p.RestoreState(new(7,new Dictionary<string,DeviceStatus>{{"old",new("old","saved",55,Source:"eweadn_ydx")}}));await Assert.ThrowsAsync<NotSupportedException>(()=>p.PollAsync());Assert.Equal(7,p.SnapshotState().Cursor);Assert.Equal(new[]{"old"},p.SnapshotState().Last.Keys);t.Complete();}

}