using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Tests.Golden;
using Xunit;
using static HaloBattery.Tests.ReceiverPushWire;

namespace HaloBattery.Tests;

public sealed class EweadnTests
{
    [Fact]
    public void RequestIsExactThirtyThreeByteReadInfoWithSourceChecksum()
    {var r=EweadnProvider.MakeRequest();Assert.Equal(EwRequest(),r);Assert.Equal(33,r.Length);Assert.Equal(r[32],r[5..32].Sum(b=>b)&255);}

    [Theory]
    [InlineData(0,0)] [InlineData(100,1)] [InlineData(70,255)]
    public void InfoPreservesZeroFullAndSourceChargeTruthiness(byte level,byte charge)
    {Assert.Equal(((int)level,charge!=0,"M156"),EweadnProvider.ParseInfo(EwInfo(level,charge)));}

    [Fact]
    public void InfoUsesOnlySourceGatesAndPrintableAsciiIdentity()
    {var r=EwInfo();r[2]=0xff;r[3]=0;r[14]=0xff;r[31]=0xff;r[4]=0;r[5]=(byte)'A';r[6]=0xff;r[7]=(byte)' ';Assert.Equal((70,false,"A"),EweadnProvider.ParseInfo(r));Assert.Equal((70,false,"M156"),EweadnProvider.ParseInfo(EwInfo()[..15]));}

    [Theory]
    [InlineData(0,0x31)] [InlineData(0,0xd1)] [InlineData(1,2)] [InlineData(13,101)] [InlineData(13,255)]
    public void OtherCommandsIncludingProseD1PushAndInvalidStatusOrLevelAreNotInfo(int index,byte value)
    {var r=EwInfo();r[index]=value;Assert.Null(EweadnProvider.ParseInfo(r));Assert.Null(EweadnProvider.ParseInfo([0xd1,1,70]));}

    [Theory]
    [InlineData(0)] [InlineData(3)] [InlineData(14)]
    public void TruncatedInfoIsRefused(int length)
    {Assert.Null(EweadnProvider.ParseInfo(EwInfo()[..length]));}

    [Theory]
    [InlineData("M156","Wireless-Receiver","EWEADN S9")] [InlineData("M302","Wireless-Receiver","EWEADN H2")] [InlineData("ABCD","  My mouse  ","My mouse")] [InlineData("ABCD","","EWEADN mouse")]
    public async Task KnownIdNamesAndUnknownProductFallbackFollowSource(string id,string product,string expected)
    {var a=Ew(product:product);var s=new List<HidReplayStep>{Enum(0x089d,a),Enum(0x088d)};EwRead(s,a,EwInfo(id:id));var t=new ReceiverPushTransport(s);var r=Assert.Single(await new EweadnProvider(t,t.Clock).PollAsync());Assert.Equal(expected,r.Name);Assert.Equal(70,r.Level);Assert.True(r.Online);Assert.True(r.WakeOnInput);t.Complete();}

    [Fact]
    public async Task SleepReplyRetriesExactlyThreeTimesWithNonblockingAndNoUninventedSleeps()
    {var a=Ew();var s=new List<HidReplayStep>();EwRead(s,a,null);var t=new ReceiverPushTransport(s);Assert.Null(await new EweadnProvider(t,t.Clock).ReadInfoAsync(a.Path));Assert.Empty(t.Clock.Delays);t.Complete();}

    [Fact]
    public async Task EmptyReadUsesThreePointEighteenSecondWindowsAndOneHundredTwentyMsReads()
    {var a=Ew();var s=new List<HidReplayStep>{Open(a),Nonblock(true)};for(int i=0;i<3;i++){s.Add(Write(EwRequest()));s.Add(Read(33,120));s.Add(Read(33,120));}s.Add(Close());var t=new ReceiverPushTransport(s);Assert.Null(await new EweadnProvider(t,t.Clock).ReadInfoAsync(a.Path));Assert.Equal(720,t.Clock.Milliseconds);t.Complete();}

    [Fact]
    public async Task NonblockingRefusalIsIgnoredButReadAndFinallyCloseStillRun()
    {var a=Ew();var t=new ReceiverPushTransport([Open(a),Nonblock(true) with{Failure=new IOException("unsupported")},Write(EwRequest()),Read(33,120,EwInfo()),Close()]);Assert.Equal((70,false,"M156"),await new EweadnProvider(t,t.Clock).ReadInfoAsync(a.Path));t.Complete();}

    [Fact]
    public async Task SilentPresentReceiverRetainsLevelIndefinitelyAndClearsCharging()
    {var a=Ew();var s=new List<HidReplayStep>{Enum(0x089d,a),Enum(0x088d)};EwRead(s,a,EwInfo(70,1,"M302"));s.Add(Enum(0x089d,a));s.Add(Enum(0x088d));EwRead(s,a,null);var t=new ReceiverPushTransport(s);var p=new EweadnProvider(t,t.Clock);await p.PollAsync();t.Clock.Milliseconds=86400000;var r=Assert.Single(await p.PollAsync());Assert.Equal(("EWEADN H2",70,false,false,true),(r.Name,r.Level,r.Charging,r.Online,r.WakeOnInput));t.Complete();}

    [Fact]
    public async Task SilentFirstReceiverShowsSourceDefaultNameAndUnknownLevel()
    {var a=Ew(product:"different name");var s=new List<HidReplayStep>{Enum(0x089d,a),Enum(0x088d)};EwRead(s,a,null);var t=new ReceiverPushTransport(s);var r=Assert.Single(await new EweadnProvider(t,t.Clock).PollAsync());Assert.Equal("EWEADN S9",r.Name);Assert.Null(r.Level);Assert.False(r.Online);t.Complete();}

    [Fact]
    public async Task WiredTransportIsHeldAndNeverUsedAsFallback()
    {var a=Ew();var w=Ew("wire",true);var s=new List<HidReplayStep>{Enum(0x089d,a),Enum(0x088d,w)};EwRead(s,a,null);var t=new ReceiverPushTransport(s);Assert.False(Assert.Single(await new EweadnProvider(t,t.Clock).PollAsync()).Online);t.Complete();t=new ReceiverPushTransport([Enum(0x089d),Enum(0x088d,w)]);Assert.Empty(await new EweadnProvider(t,t.Clock).PollAsync());t.Complete();}

    [Theory]
    [InlineData(0)] [InlineData(1)] [InlineData(2)] [InlineData(3)]
    public async Task ForeignIdentityOrCollectionNeverOpens(int kind)
    {var a=Ew();a=kind switch{0=>a with{VendorId=0xdead},1=>a with{ProductId=0x1234},2=>a with{UsagePage=0xff00},_=>a with{Usage=0x11}};var t=new ReceiverPushTransport([Enum(0x089d,a),Enum(0x088d)]);Assert.Empty(await new EweadnProvider(t,t.Clock).PollAsync());t.Complete();}

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task LateReadOrFinalCloseCancellationRestoresHistoryAndClosesHandle(bool close)
    {var a=Ew();var s=new List<HidReplayStep>{Enum(0x089d,a),Enum(0x088d)};EwRead(s,a,EwInfo());s.Add(Enum(0x089d,a));s.Add(Enum(0x088d));EwRead(s,a,EwInfo(99));var t=new ReceiverPushTransport(s);var p=new EweadnProvider(t,t.Clock);await p.PollAsync();var before=p.SnapshotState();using var c=new CancellationTokenSource();if(close)t.AfterClose=c.Cancel;else t.AfterRead=c.Cancel;await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>p.PollAsync(c.Token));Assert.Equal(before,p.SnapshotState());t.Complete();}
}