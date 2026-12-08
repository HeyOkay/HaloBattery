using System.Security.Cryptography;
using System.Text;
using HaloBattery.Core.Providers.Vendors;
using Xunit;
using static HaloBattery.Tests.ControllerStreamWire;

namespace HaloBattery.Tests;

public sealed class SteamTests
{
    private static SteamProvider Provider(SteamUnitBus b,int maxReports=4096)=>new(b,b.Clock,()=>b.Clock.Milliseconds/1000d,maxReports:maxReports);
    [Theory]
    [InlineData(1,false)] [InlineData(2,true)] [InlineData(4,true)] [InlineData(0,null)] [InlineData(3,null)] [InlineData(255,null)]
    public void ChargeStatesAndBatteryStructHaveNoClamping(int state,bool? expected)
    {
        Assert.Equal(expected,SteamProvider.ParseCharge(state));var p=SteamProvider.ParseBattery(SteamBattery((byte)state));Assert.Equal(expected is not null,p is not null);
        Assert.Null(SteamProvider.ParseBattery(SteamBattery((byte)state,95,14)));Assert.Null(SteamProvider.ParseBattery(SteamBattery((byte)state,101)));Assert.Null(SteamProvider.ParseBattery([0x42,1,95]));
    }
    [Theory]
    [InlineData(0)] [InlineData(100)]
    public void ExactBatteryEndpointsAreValidAndMalformedTypedFieldsAreRefused(byte level)
    {
        Assert.Equal(((int)level,false),SteamProvider.ParseBattery(SteamBattery(1,level)));Assert.Null(SteamProvider.ParseBatteryValues([0x43,1,null,0,0,0,0,0,0,0,0,0,0,0,0]));Assert.Null(SteamProvider.ParseBatteryValues([0x43,1,-1,0,0,0,0,0,0,0,0,0,0,0,0]));
    }
    [Fact]
    public void EndpointHashesAsciiLoweredInstanceBytesAndDropsOnlyFinalAmpersandComponent()
    {
        var a=Steam("Puck-A");var otherCollection=a with{Path=Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(a.Path).Replace("&0000","&1234").ToUpperInvariant())};Assert.Equal(SteamProvider.Endpoint(a.Path),SteamProvider.Endpoint(otherCollection.Path));Assert.Equal(Convert.ToHexString(SHA256.HashData("puck-a"u8)).ToLowerInvariant(),SteamProvider.Endpoint(a.Path));
        Assert.NotEqual(SteamProvider.Endpoint(Encoding.UTF8.GetBytes("Ä")),SteamProvider.Endpoint(Encoding.UTF8.GetBytes("ä")));// Python bytes.lower does not Unicode-fold UTF8.
    }
    [Fact]
    public async Task PassiveBatteryStopsOnFirstValidStructWithoutDrainingLaterState()
    {
        var d=Steam();var b=new SteamUnitBus{Infos=[d]};var slot=b.Add(d,[0x42],[0x45],SteamBattery(),[0x47]);var r=Assert.Single(await Provider(b).PollAsync());Assert.Equal(95,r.Level);Assert.True(r.Online);Assert.False(r.Charging);Assert.Equal("dongle",r.Via);Assert.Equal(3,slot.Reads);Assert.Single(slot.Frames);b.Complete();
    }
    [Fact]
    public async Task DelayedBatteryPastQuietWindowIsHeardAndAllSlotsShareOneFiveSecondBudget()
    {
        var infos=Enumerable.Range(2,4).Select(i=>Steam("puck",iface:i)).ToArray();var b=new SteamUnitBus{Infos=infos};foreach(var d in infos)b.Add(d,[0x42]);b.Slots[Convert.ToHexString(infos[0].Path)].Frames.Clear();for(int i=0;i<400;i++)b.Slots[Convert.ToHexString(infos[0].Path)].Frames.Enqueue([0x42]);b.Slots[Convert.ToHexString(infos[0].Path)].Frames.Enqueue(SteamBattery(2,80));var r=await Provider(b).PollAsync();Assert.Equal(4,r.Count);Assert.Contains(r,x=>x.Level==80&&x.Charging);Assert.InRange(b.Clock.Milliseconds,5000,5020);b.Complete();
    }
    [Fact]
    public async Task QuietUnlearnedSlotCostsOnlyPointFourSeconds()
    {var d=Steam();var b=new SteamUnitBus{Infos=[d]};b.Add(d);Assert.Empty(await Provider(b).PollAsync());Assert.InRange(b.Clock.Milliseconds,400,410);b.Complete();}
    [Theory]
    [InlineData(0x42)] [InlineData(0x45)] [InlineData(0x47)] [InlineData(0x79)]
    public async Task LiveStateOrWirelessConnectShowsPendingWithoutInventedLevel(byte rid)
    {
        var d=Steam();var b=new SteamUnitBus{Infos=[d]};b.Add(d,rid==0x79?[rid,2]:[rid]);var r=Assert.Single(await Provider(b).PollAsync());Assert.Null(r.Level);Assert.True(r.Online);Assert.Equal("state.pending",r.UiMessage);Assert.InRange(b.Clock.Milliseconds,5000,5010);b.Complete();
    }
    [Fact]
    public async Task InvalidBatteryStillSignalsConnectedButNeverInventsBatteryOrCharging()
    {var d=Steam();var b=new SteamUnitBus{Infos=[d]};b.Add(d,SteamBattery(1,150));var r=Assert.Single(await Provider(b).PollAsync());Assert.Null(r.Level);Assert.True(r.Online);Assert.False(r.Charging);b.Complete();}
    [Fact]
    public async Task QuietCacheHasNoExpiryButDisconnectAndPhysicalRemovalClearIt()
    {
        var d=Steam();var b=new SteamUnitBus{Infos=[d]};var s=b.Add(d,SteamBattery(2,80));var p=Provider(b);Assert.True(Assert.Single(await p.PollAsync()).Charging);b.Clock.Milliseconds+=6*3600*1000;var grey=Assert.Single(await p.PollAsync());Assert.Equal(80,grey.Level);Assert.False(grey.Online);Assert.False(grey.Charging);s.Frames.Enqueue([0x46,1]);Assert.Empty(await p.PollAsync());Assert.Empty(p.SnapshotState().Last);Assert.Empty(await p.PollAsync());s.Frames.Enqueue(SteamBattery());await p.PollAsync();b.Infos=[];Assert.Empty(await p.PollAsync());Assert.Empty(p.SnapshotState().Last);b.Infos=[d];Assert.Empty(await p.PollAsync());b.Complete();
    }
    [Fact]
    public async Task SingletonAliasIsCopiedAndPermanentAmbiguityNeverReassignedAfterOnePuckLeaves()
    {
        var a=Steam("a");var c=Steam("c");var b=new SteamUnitBus{Infos=[a]};b.Add(a,SteamBattery());b.Add(c,SteamBattery(4,100));var p=Provider(b);var first=Assert.Single(await p.PollAsync());Assert.Equal(first.Key,p.LegacyKeyAliases["steam:1304:2"]);b.Infos=[a,c];await p.PollAsync();Assert.Empty(p.LegacyKeyAliases);b.Infos=[a];await p.PollAsync();Assert.Empty(p.LegacyKeyAliases);Assert.Contains("steam:1304:2",p.SnapshotState().Ambiguous);b.Complete();
    }
    [Theory]
    [InlineData(0)] [InlineData(1)] [InlineData(2)]
    public async Task CollectionPreferenceIsExactVendorThenAnyVendorThenGamepad(int rank)
    {
        var exact=Steam();var vendor=exact with{UsagePage=0xff01,Usage=2,Path=[..exact.Path,(byte)'v']};var gamepad=exact with{UsagePage=1,Usage=5,Path=[..exact.Path,(byte)'g']};var mouse=exact with{UsagePage=1,Usage=2,Path=[..exact.Path,(byte)'m']};var chosen=rank==0?exact:rank==1?vendor:gamepad;var b=new SteamUnitBus{Infos=rank==0?[mouse,gamepad,vendor,exact]:rank==1?[mouse,gamepad,vendor]:[mouse,gamepad]};foreach(var d in b.Infos)b.Add(d,SteamBattery());Assert.Equal(95,Assert.Single(await Provider(b).PollAsync()).Level);Assert.Equal(1,b.Slots[Convert.ToHexString(chosen.Path)].Opens);Assert.Equal(1,b.Slots.Values.Sum(x=>x.Opens));b.Complete();
    }
    [Fact]
    public async Task WiredOnlyKnownVendorCollectionIsReadAndBluetoothOldOrForeignNeverOpen()
    {
        var usb=Steam("usb",0x1302,0);var refused=new[]{Steam("bt",0x1303,-1),Steam("old",0x1142),Steam("unknown",0x9999),Steam("foreign") with{VendorId=0x1234},Steam("mouse",0x1302,0,1,2),Steam("wrongusage",0x1302,0,0xff00,2),Steam("negative",0x1302,-1),Steam("btbus",0x1302,0) with{BusType=2,BusTypePresent=true},Steam("noslot",iface:1)};var b=new SteamUnitBus{Infos=[usb,..refused]};var slot=b.Add(usb,SteamBattery(4,100));var r=Assert.Single(await Provider(b).PollAsync());Assert.Equal("usb",r.Via);Assert.Equal(100,r.Level);Assert.Equal(1,slot.Reads);b.Complete();
    }
    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task NonblockingOrOpenFailureKeepsOtherSlotAndNeverReadsFailedOne(bool open)
    {
        var a=Steam("failed");var d=Steam("healthy");var b=new SteamUnitBus{Infos=[a,d]};var bad=b.Add(a,SteamBattery());if(open)bad.OpenFailure=new IOException("gone");else bad.NonblockingFailure=new IOException("cannot nonblock");b.Add(d,SteamBattery(4,100));Assert.Equal(100,Assert.Single(await Provider(b).PollAsync()).Level);Assert.Equal(0,bad.Reads);b.Complete();
    }
    [Fact]
    public async Task CostlyOpensStillPermitFirstQueuedBatteryAfterQuietDeadline()
    {var a=Steam("a");var d=Steam("b");var b=new SteamUnitBus{Infos=[a,d]};b.Add(a,SteamBattery()).OpenDelayMs=300;b.Add(d,SteamBattery(4,100)).OpenDelayMs=300;Assert.Equal(2,(await Provider(b).PollAsync()).Count);Assert.InRange(b.Clock.Milliseconds,608,610);b.Complete();}
    [Fact]
    public async Task BusySlotCannotStarveReadySiblingAndPerSlotReportLimitIs4096()
    {
        var a=Steam("busy");var d=Steam("ready");var b=new SteamUnitBus{Infos=[a,d]};var busy=b.Add(a);busy.Endless=[0x42];busy.FrameDelayMs=0;var ready=b.Add(d,SteamBattery(4,100));var r=await Provider(b).PollAsync();Assert.Contains(r,x=>x.Level==100);Assert.Equal(4096,busy.Reads);Assert.Equal(1,ready.Reads);Assert.True(b.ReadOrder.FindIndex(x=>x.Path==Convert.ToHexString(d.Path))<2);b.Complete();
    }
    [Fact]
    public async Task SlotCapacitySixteenUsesAllEligibleEndpointsToRetireAmbiguousLegacyAlias()
    {
        var infos=Enumerable.Range(0,17).Select(i=>Steam("puck-"+i)).ToArray();var b=new SteamUnitBus{Infos=infos.Reverse().ToArray()};foreach(var d in infos)b.Add(d,SteamBattery());var p=Provider(b);Assert.Equal(16,(await p.PollAsync()).Count);Assert.Equal(16,b.Slots.Values.Sum(x=>x.Opens));Assert.Equal(16,p.SnapshotState().Last.Count);Assert.Empty(p.LegacyKeyAliases);Assert.Contains("steam:1304:2",p.SnapshotState().Ambiguous);b.Complete();
    }
    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task CancellationAfterReadOrAllHandleCloseRollsBackCacheAndAliasRetirement(bool close)
    {
        var a=Steam("a");var d=Steam("b");var b=new SteamUnitBus{Infos=[a]};var sa=b.Add(a,SteamBattery());var sd=b.Add(d,SteamBattery(4,100));var p=Provider(b);await p.PollAsync();var before=p.SnapshotState();sa.Frames.Enqueue(SteamBattery(2,40));b.Infos=[a,d];using var c=new CancellationTokenSource();if(close)sd.AfterClose=c.Cancel;else sd.AfterRead=c.Cancel;await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>p.PollAsync(c.Token));var after=p.SnapshotState();Assert.Equal(before.Last.OrderBy(x=>x.Key),after.Last.OrderBy(x=>x.Key));Assert.Equal(before.Aliases.OrderBy(x=>x.Key),after.Aliases.OrderBy(x=>x.Key));Assert.Equal(before.Ambiguous.OrderBy(x=>x),after.Ambiguous.OrderBy(x=>x));b.Complete();
    }
    [Fact]
    public async Task ReadIoFailureRetainsOnlyGreyKnownValueAndClosesAllHandles()
    {var d=Steam();var b=new SteamUnitBus{Infos=[d]};var s=b.Add(d,SteamBattery());var p=Provider(b);await p.PollAsync();s.ReadFailure=new IOException("unplugged");var r=Assert.Single(await p.PollAsync());Assert.Equal(95,r.Level);Assert.False(r.Online);Assert.False(r.Charging);b.Complete();}
    [Fact]
    public async Task EscapingUnexpectedReadFailureRollsBackNewAmbiguityAndKeepsPreviousBattery()
    {
        var a=Steam("a");var d=Steam("b");var b=new SteamUnitBus{Infos=[a]};var sa=b.Add(a,SteamBattery());var sd=b.Add(d);var p=Provider(b);await p.PollAsync();var before=p.SnapshotState();b.Infos=[a,d];sa.Frames.Enqueue(SteamBattery(2,20));sd.ReadFailure=new ApplicationException("unexpected failure");await Assert.ThrowsAsync<ApplicationException>(()=>p.PollAsync());var after=p.SnapshotState();Assert.Equal(before.Last.OrderBy(x=>x.Key),after.Last.OrderBy(x=>x.Key));Assert.Equal(before.Aliases.OrderBy(x=>x.Key),after.Aliases.OrderBy(x=>x.Key));Assert.Empty(after.Ambiguous);b.Complete();
    }}
