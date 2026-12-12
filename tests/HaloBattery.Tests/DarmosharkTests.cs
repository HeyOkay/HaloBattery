using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Tests.Golden;
using Xunit;
using static HaloBattery.Tests.MouseActivityWire;

namespace HaloBattery.Tests;

public sealed class DarmosharkTests
{
    [Theory]
    [InlineData(true,0x41,0xde)] [InlineData(false,1,0x1e)]
    public void QueryUsesOnlySourcedBaseInfoPowerAndWholeFrameChecksum(bool wireless,byte operation,byte checksum)
    {var r=DarmosharkProvider.MakeQuery(wireless);Assert.Equal(DarmQuery(wireless),r);Assert.Equal(operation,r[0]);Assert.Equal(checksum,r[63]);Assert.Equal(0xa1,r.Sum(b=>b)&255);Assert.Equal(checksum,DarmosharkProvider.Checksum(r));}

    [Theory]
    [InlineData(0,false)] [InlineData(100,false)] [InlineData(67,false)] [InlineData(0,true)] [InlineData(100,true)] [InlineData(42,true)]
    public void BothSourceLayoutsPreserveZeroToHundredWithoutChargeInference(byte level,bool v2)
    {Assert.Equal((int)level,DarmosharkProvider.ParseReply(DarmReply(level,v2)));}

    [Theory]
    [InlineData(101,false)] [InlineData(255,false)] [InlineData(101,true)] [InlineData(255,true)]
    public void OutOfRangeLevelIsRefusedInEachLayout(byte level,bool v2)
    {Assert.Null(DarmosharkProvider.ParseReply(DarmReply(level,v2)));}

    [Theory]
    [InlineData(0)] [InlineData(4)] [InlineData(11)]
    public void RepliesShorterThanTwelveBytesCannotExposePower(int length)
    {Assert.Null(DarmosharkProvider.ParseReply(DarmReply()[..length]));}

    [Fact]
    public void SourceTwelveByteReplyDoesNotRequireOpcodeSequenceOrChecksumEcho()
    {var r=DarmReply(63);r[0]=0xc1;r[1]=0xff;r[2]=0x8e;r[63]=0xff;Assert.Equal(63,DarmosharkProvider.ParseReply(r));Assert.Equal(63,DarmosharkProvider.ParseReply(r[..12]));}

    [Theory]
    [InlineData(0,0x1f)] [InlineData(3,2)]
    public void WrongMaskedOperationAndPowerSubcommandAreRefused(int index,byte value)
    {var r=DarmReply();r[index]=value;Assert.Null(DarmosharkProvider.ParseReply(r));}

    [Fact]
    public void CandidatesRequireBothKnownPidAndDocumentedCollectionThenUseSourceInterfaceSort()
    {var r=Darmoshark("r",iface:1);var c0=Darmoshark("c0",true,0);var c2=Darmoshark("c2",true,2);var cn=Darmoshark("cn",true,-1);var wrong=r with{UsagePage=1};var unknown=r with{ProductId=0x7d97};Assert.Equal(new[]{cn,c2,c0,r},DarmosharkProvider.Candidates([r,c0,wrong,c2,unknown,cn]));Assert.Empty(DarmosharkProvider.Candidates([r with{Usage=2}]));}

    [Theory]
    [InlineData(false,"Darmoshark N5")] [InlineData(true,"Darmoshark N5 (USB cable)")]
    public async Task ReceiverAndCableShareSourceKeyButNeverGuessCharge(bool cable,string name)
    {var a=Darmoshark(cable:cable);var s=new List<HidReplayStep>{Enum(0x1915,a)};DarmRead(s,a,DarmReply(67));var t=new MouseActivityTransport(s);var r=Assert.Single(await new DarmosharkProvider(t,t.Clock).PollAsync());Assert.Equal(("darmoshark:n5",name,67,false,false,true,"mouse"),(r.Key,r.Name,r.Level,r.Charging,r.ChargingKnown,r.Online,r.Kind));t.Complete();}

    [Fact]
    public async Task CableIsAskedFirstAndFreshCableWinsWithoutOpeningReceiver()
    {var r=Darmoshark("r");var c=Darmoshark("c",true);var s=new List<HidReplayStep>{Enum(0x1915,r,c)};DarmRead(s,c,DarmReply(42,true));var t=new MouseActivityTransport(s);Assert.Equal(42,Assert.Single(await new DarmosharkProvider(t,t.Clock).PollAsync()).Level);t.Complete();}

    [Fact]
    public async Task SilentCableConsumesAllFourReadsThenReceiverMayAnswer()
    {var r=Darmoshark("r");var c=Darmoshark("c",true);var s=new List<HidReplayStep>{Enum(0x1915,r,c)};DarmRead(s,c,null,id:"c");DarmRead(s,r,DarmReply(67),id:"r");var t=new MouseActivityTransport(s);Assert.Equal(67,Assert.Single(await new DarmosharkProvider(t,t.Clock).PollAsync()).Level);t.Complete();}

    [Fact]
    public async Task Captured430AcknowledgementIsIgnoredBeforeItsSixtyThreePercentReply()
    {var a=Darmoshark();var ack=new byte[64];Convert.FromHexString("1F008101").CopyTo(ack,0);var captured=new byte[64];Convert.FromHexString("41008E0100003F00010203").CopyTo(captured,0);var t=new MouseActivityTransport([Open(a),Write(DarmQuery()),Read(ack,500),Read(captured,500),Close()]);Assert.Equal(63,await new DarmosharkProvider(t,t.Clock).ReadAsync(a));t.Complete();}

    [Theory]
    [InlineData(0)] [InlineData(1)] [InlineData(2)] [InlineData(3)] [InlineData(255)]
    public async Task UndocumentedStateByteNeverBecomesCharging(byte state)
    {var a=Darmoshark();var reply=DarmReply(55);reply[5]=state;var s=new List<HidReplayStep>{Enum(0x1915,a)};DarmRead(s,a,reply);var t=new MouseActivityTransport(s);var r=Assert.Single(await new DarmosharkProvider(t,t.Clock).PollAsync());Assert.False(r.Charging);Assert.False(r.ChargingKnown);t.Complete();}

    [Fact]
    public async Task AStatelessSilentDeviceDoesNotKeepHistoricalLevelOrCreateAnIcon()
    {var a=Darmoshark();var s=new List<HidReplayStep>{Enum(0x1915,a)};DarmRead(s,a,DarmReply(55));s.Add(Enum(0x1915,a));DarmRead(s,a,null);var t=new MouseActivityTransport(s);var p=new DarmosharkProvider(t,t.Clock);Assert.Single(await p.PollAsync());Assert.Empty(await p.PollAsync());t.Complete();}

    [Fact]
    public async Task ForeignPidAndCollectionNeverOpenAnyHandle()
    {var a=Darmoshark();var t=new MouseActivityTransport([Enum(0x1915,a with{ProductId=0x1234},a with{UsagePage=1},a with{Usage=2})]);Assert.Empty(await new DarmosharkProvider(t,t.Clock).PollAsync());t.Complete();}

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task LateReadOrFinalCloseCancellationNeverReturnsPowerAndClosesHandle(bool close)
    {var a=Darmoshark();var s=new List<HidReplayStep>();DarmRead(s,a,DarmReply());var t=new MouseActivityTransport(s);using var c=new CancellationTokenSource();if(close)t.AfterClose=c.Cancel;else t.AfterRead=c.Cancel;await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>new DarmosharkProvider(t,t.Clock).ReadAsync(a,c.Token));t.Complete();}

    [Fact]
    public async Task DeviceDisappearsDuringReadWithoutLeakingTheAcquiredHandle()
    {var a=Darmoshark();var t=new MouseActivityTransport([Open(a),Write(DarmQuery()),Read(timeout:500) with{Failure=new IOException("device disappeared")},Close()]);Assert.Null(await new DarmosharkProvider(t,t.Clock).ReadAsync(a));t.Complete();}
}