using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Tests.Golden;
using Xunit;
using static HaloBattery.Tests.MouseActivityWire;

namespace HaloBattery.Tests;

public sealed class AkkoS9Tests
{
    [Theory]
    [InlineData(0x10,"4B43")] [InlineData(0x12,"7112")]
    public void OnlyTheTwoCapturedReadCommandsHaveExactSixtyFourByteFrames(int command,string trailer)
    {var r=AkkoS9Provider.MakeRequest(command);Assert.Equal(AkkoRequest(command),r);Assert.Equal(trailer,Convert.ToHexString(r[^2..]));}

    [Theory]
    [InlineData("0210010001",0x71e1)] [InlineData("0212010063",0xc267)]
    public void ChecksumMatchesIndependentCapturedFrames(string prefix,int expected)
    {var r=new byte[62];Convert.FromHexString(prefix).CopyTo(r,0);Assert.Equal(expected,AkkoS9Provider.FrameChecksum(r));}

    [Theory]
    [InlineData(1,1)] [InlineData(99,99)] [InlineData(100,100)] [InlineData(0,null)] [InlineData(101,null)] [InlineData(188,null)] [InlineData(255,null)]
    public void SourceBatteryRangeIsOneToHundredAndZeroMeansNoNumber(byte value,int? expected)
    {Assert.Equal(expected,AkkoS9Provider.ParseBattery(AkkoReply(0x12,value)));}

    [Fact]
    public void UndocumentedByteThreeIsNotAnInventedBatteryValidityGate()
    {Assert.Equal(77,AkkoS9Provider.ParseBattery(AkkoReply(0x12,77,1)));Assert.Equal(77,AkkoS9Provider.ParseBattery(AkkoReply(0x12,77,255)));}

    [Theory]
    [InlineData(0,false)] [InlineData(1,true)] [InlineData(2,null)] [InlineData(255,null)]
    public void LinkHasOnlyTwoKnownStates(byte value,bool? expected)
    {Assert.Equal(expected,AkkoS9Provider.ParseLink(AkkoReply(0x10,value)));}

    [Theory]
    [InlineData(0)] [InlineData(4)] [InlineData(63)]
    public void TruncatedRepliesHaveNoLinkOrBattery(int length)
    {Assert.Null(AkkoS9Provider.ParseBattery(AkkoReply(0x12,99)[..length]));Assert.Null(AkkoS9Provider.ParseLink(AkkoReply(0x10)[..length]));}

    [Theory]
    [InlineData(0,3)] [InlineData(1,0x10)] [InlineData(2,0)] [InlineData(63,0)]
    public void WrongReportCommandAckAndChecksumAreRefused(int index,byte value)
    {var r=AkkoReply(0x12,99);r[index]=value;Assert.Null(AkkoS9Provider.ParseBattery(r));}

    [Fact]
    public void SourceParsesOnlyFirstSixtyFourBytesAndDoesNotInterpretTrailingGarbage()
    {var r=AkkoReply(0x12,99);Assert.Equal(r,AkkoS9Provider.ParseReply([..r,0xff,0xff],0x12));}

    [Fact]
    public async Task CapturedExchangeIsLinkThenBatteryWithHeadsetKindAndUnknownCharging()
    {var a=Akko();var s=new List<HidReplayStep>{Enum(0x36eb,a)};AkkoProbe(s,a,AkkoReply(0x10),AkkoReply(0x12,99));var t=new MouseActivityTransport(s);var r=Assert.Single(await new AkkoS9Provider(t,t.Clock).PollAsync());Assert.Equal(("akko:1087","Akko S9 Ultra",99,false,true,false,"headset"),(r.Key,r.Name,r.Level,r.Charging,r.Online,r.ChargingKnown,r.Kind));t.Complete();}

    [Fact]
    public async Task HeadsetPageWinsOverConsumerRegardlessOfEnumerationOrderOrInterfaceNumber()
    {var a=Akko("headset") with{InterfaceNumber=9};var b=Akko("consumer",0xc);var s=new List<HidReplayStep>{Enum(0x36eb,b,a)};AkkoProbe(s,a,AkkoReply(0x10),AkkoReply(0x12,88));var t=new MouseActivityTransport(s);Assert.Equal(88,Assert.Single(await new AkkoS9Provider(t,t.Clock).PollAsync()).Level);t.Complete();}

    [Fact]
    public async Task SilentHeadsetPageRetriesTwiceThenConsumerPageCanAnswer()
    {var a=Akko("headset");var b=Akko("consumer",0xc);var s=new List<HidReplayStep>{Enum(0x36eb,a,b)};AkkoProbe(s,a,null);AkkoProbe(s,b,AkkoReply(0x10),AkkoReply(0x12,88));var t=new MouseActivityTransport(s);Assert.Equal(88,Assert.Single(await new AkkoS9Provider(t,t.Clock).PollAsync()).Level);Assert.Equal(new double[]{50},t.Clock.Delays);t.Complete();}

    [Fact]
    public async Task DuplicateExactPathsAcrossAllowedPagesAreOpenedOnlyOnce()
    {var a=Akko();var b=a with{UsagePage=0xc};var s=new List<HidReplayStep>{Enum(0x36eb,b,a)};AkkoProbe(s,a,null);var t=new MouseActivityTransport(s);Assert.False(Assert.Single(await new AkkoS9Provider(t,t.Clock).PollAsync()).Online);t.Complete();}

    [Fact]
    public async Task CablePresenceWinsWithoutOpeningOrWritingEitherDevice()
    {var a=Akko();var c=Akko("c",pid:0x0087);var t=new MouseActivityTransport([Enum(0x36eb,a,c)]);var r=Assert.Single(await new AkkoS9Provider(t,t.Clock).PollAsync());Assert.Null(r.Level);Assert.True(r.Online);Assert.True(r.Charging);Assert.True(r.ChargingKnown);t.Complete();}

    [Theory]
    [InlineData(299999,true,false)] [InlineData(300000,false,false)] [InlineData(299999,true,true)] [InlineData(300000,false,true)]
    public async Task FrozenSourceClockPreservesStrictThreeHundredSecondBoundaryForSleepAndCable(long age,bool kept,bool cable)
    {var a=Akko();var s=new List<HidReplayStep>{Enum(0x36eb,a)};AkkoProbe(s,a,AkkoReply(0x10),AkkoReply(0x12,77));s.Add(Enum(0x36eb,cable?Akko("c",pid:0x0087):a));if(!cable)AkkoProbe(s,a,AkkoReply(0x10,0));var t=new MouseActivityTransport(s);var p=new AkkoS9Provider(t,t.Clock);await p.PollAsync();t.Clock.Milliseconds=age;var r=Assert.Single(await p.PollAsync());Assert.Equal(kept?(int?)77:null,r.Level);Assert.Equal(cable,r.Online);Assert.Equal(cable,r.Charging);Assert.Equal(cable,r.ChargingKnown);t.Complete();}

    [Fact]
    public async Task FreshLinkWithoutNumberStaysOnlineAndDoesNotDisplayHistoricalLevel()
    {var a=Akko();var s=new List<HidReplayStep>{Enum(0x36eb,a)};AkkoProbe(s,a,AkkoReply(0x10),AkkoReply(0x12,77));s.Add(Enum(0x36eb,a));AkkoProbe(s,a,AkkoReply(0x10),AkkoReply(0x12,0,1));var t=new MouseActivityTransport(s);var p=new AkkoS9Provider(t,t.Clock);await p.PollAsync();var before=p.SnapshotState();var r=Assert.Single(await p.PollAsync());Assert.Null(r.Level);Assert.True(r.Online);Assert.Equal(before,p.SnapshotState());t.Complete();}

    [Fact]
    public async Task LinkDownDoesNotSendBatteryOrTryAnotherCollection()
    {var a=Akko();var s=new List<HidReplayStep>{Enum(0x36eb,a,Akko("b",0xc))};AkkoProbe(s,a,AkkoReply(0x10,0));var t=new MouseActivityTransport(s);Assert.False(Assert.Single(await new AkkoS9Provider(t,t.Clock).PollAsync()).Online);t.Complete();}

    [Fact]
    public async Task JunkLinkRetriesAfterFiftyMillisecondsThenReadsBattery()
    {var a=Akko();var t=new MouseActivityTransport([Open(a),Write(AkkoRequest(0x10)),Read(new byte[64],400),Write(AkkoRequest(0x10)),Read(AkkoReply(0x10),400),Write(AkkoRequest(0x12)),Read(AkkoReply(0x12,55),400),Close()]);Assert.Equal(("online",(int?)55),await new AkkoS9Provider(t,t.Clock).ProbeAsync(a.Path));Assert.Equal(new double[]{50},t.Clock.Delays);t.Complete();}

    [Theory]
    [InlineData(0)] [InlineData(1)] [InlineData(2)]
    public async Task UnknownPidPageOrUsageNeverOpens(int kind)
    {var a=Akko();a=kind switch{0=>a with{ProductId=0x1088},1=>a with{UsagePage=1},_=>a with{Usage=2}};var t=new MouseActivityTransport([Enum(0x36eb,a)]);var r=await new AkkoS9Provider(t,t.Clock).PollAsync();Assert.All(r,v=>Assert.False(v.Online));t.Complete();}

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task LateBatteryOrFinalCloseCancellationRestoresHistoryAndRetiresHandle(bool close)
    {var a=Akko();var s=new List<HidReplayStep>{Enum(0x36eb,a)};AkkoProbe(s,a,AkkoReply(0x10),AkkoReply(0x12,77));s.Add(Enum(0x36eb,a));AkkoProbe(s,a,AkkoReply(0x10),AkkoReply(0x12,99));var t=new MouseActivityTransport(s);var p=new AkkoS9Provider(t,t.Clock);await p.PollAsync();var before=p.SnapshotState();using var c=new CancellationTokenSource();if(close)t.AfterClose=c.Cancel;else{int reads=0;t.AfterRead=()=>{if(++reads==2)c.Cancel();};}await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>p.PollAsync(c.Token));Assert.Equal(before,p.SnapshotState());t.Complete();}

    [Fact]
    public async Task CancellationAtFreshTimestampRollsBackHistoryBeforeReturning()
    {var a=Akko();var s=new List<HidReplayStep>{Enum(0x36eb,a)};AkkoProbe(s,a,AkkoReply(0x10),AkkoReply(0x12,99));var t=new MouseActivityTransport(s);using var c=new CancellationTokenSource();t.Clock.OnTimeRead=c.Cancel;var p=new AkkoS9Provider(t,t.Clock);await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>p.PollAsync(c.Token));Assert.Null(p.SnapshotState());t.Complete();}
}