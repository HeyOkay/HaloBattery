using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Tests.Golden;
using Xunit;
using static HaloBattery.Tests.AuroraMouseWire;

namespace HaloBattery.Tests;

public sealed class IoAuroraTests
{
    [Fact]
    public void QueryIsExactlySeventeenByteCompXPowerRequestWithSourceChecksum()
    {Assert.Equal(CompxRequest(),IoAuroraProvider.MakeRequest());Assert.Equal(0x55,IoAuroraProvider.MakeRequest().Sum(b=>b)&255);}

    [Theory]
    [InlineData(0,0,false,true)] [InlineData(100,0,false,true)] [InlineData(42,1,true,true)] [InlineData(42,2,true,true)] [InlineData(42,3,false,false)]
    public void PercentageAndChargerOtherAreNotClampedOrGuessed(byte level,byte power,bool charging,bool known)
    {Assert.Equal(((int)level,charging,known),IoAuroraProvider.PowerReply(CompxReply(level,power)));}

    [Theory]
    [InlineData(101,0)] [InlineData(255,0)] [InlineData(42,4)] [InlineData(42,255)]
    public void OutOfRangePowerAndPercentageAreRefused(byte level,byte power)
    {Assert.Null(IoAuroraProvider.PowerReply(CompxReply(level,power)));}

    [Theory]
    [InlineData(0)] [InlineData(1)] [InlineData(7)] [InlineData(16)]
    public void TruncatedInputCannotBecomeReading(int length)
    {Assert.Null(IoAuroraProvider.PowerReply(CompxReply()[..length]));}

    [Theory]
    [InlineData(0,9)] [InlineData(1,3)] [InlineData(16,0)]
    public void WrongReportCommandAndChecksumAreRefused(int index,byte value)
    {var r=CompxReply();r[index]=value;Assert.Null(IoAuroraProvider.PowerReply(r));}

    [Fact]
    public void ProductStringIsExactPerPidAndCandidateRequiresOneCapturedControlCollection()
    {var a=Aurora();var c=Aurora("c",true);Assert.True(IoAuroraProvider.IsAurora(a with{Product="  IO AURORA RECEIVER  "}));Assert.True(IoAuroraProvider.IsAurora(c));Assert.False(IoAuroraProvider.IsAurora(a with{Product="IO Aurora"}));Assert.False(IoAuroraProvider.IsAurora(c with{Product="IO Aurora Receiver"}));Assert.Null(IoAuroraProvider.Candidate([a,a with{Path="other"u8.ToArray()}]));Assert.Equal(a,IoAuroraProvider.Candidate([a with{UsagePage=1},a]));}

    [Theory]
    [InlineData(0)] [InlineData(1)] [InlineData(2)] [InlineData(3)] [InlineData(4)] [InlineData(5)] [InlineData(6)]
    public async Task ForeignIdentityProductOrCollectionNeverOpens(int kind)
    {var a=Aurora();a=kind switch{0=>a with{VendorId=0x1234},1=>a with{ProductId=0xf510},2=>a with{Product="IO Aurora clone"},3=>a with{InterfaceNumber=2},4=>a with{UsagePage=0xff03},5=>a with{Usage=1},_=>a with{Path=[]}};var t=new AuroraMouseTransport([Enum(0x3554,a)]);var r=await new IoAuroraProvider(t,t.Clock,t.Caps).PollAsync();Assert.All(r,v=>Assert.False(v.Online));Assert.Empty(t.Caps.Calls);t.Complete();}

    [Fact]
    public async Task CableWinsWithoutOpeningReceiverAndKeepsOneIdentity()
    {var a=Aurora();var c=Aurora("c",true);var s=new List<HidReplayStep>{Enum(0x3554,a,c)};AuroraQuery(s,c,CompxReply(73,1));var t=new AuroraMouseTransport(s);var r=Assert.Single(await new IoAuroraProvider(t,t.Clock,t.Caps).PollAsync());Assert.Equal(("io_aurora:fb08","IO Aurora",73,true,true),(r.Key,r.Name,r.Level,r.Charging,r.Online));t.Complete();}

    [Fact]
    public async Task FourStaleFramesCannotEnableAQueryOrFeatureFallback()
    {var a=Aurora();var s=new List<HidReplayStep>{Open(a),Lengths()};for(int i=0;i<4;i++)s.Add(Read(CompxReply(99),30));s.Add(Close());var t=new AuroraMouseTransport(s);Assert.Null(await new IoAuroraProvider(t,t.Clock,t.Caps).QueryAsync(a.Path));t.Complete();}

    [Fact]
    public async Task OnlyPostWriteFrameCanPublishAndOldFrameIsDiscarded()
    {var a=Aurora();var t=new AuroraMouseTransport([Open(a),Lengths(),Read(CompxReply(99,1),30),Read(timeout:30),Write(),Read(CompxReply(42)),Close()]);Assert.Equal((42,false,true),await new IoAuroraProvider(t,t.Clock,t.Caps).QueryAsync(a.Path));t.Complete();}

    [Theory]
    [InlineData(-1)] [InlineData(0)] [InlineData(16)] [InlineData(18)]
    public async Task IncompleteWriteNeverReadsInputOrFeature(int count)
    {var a=Aurora();var t=new AuroraMouseTransport([Open(a),Lengths(),Read(timeout:30),Write(count),Close()]);Assert.Null(await new IoAuroraProvider(t,t.Clock,t.Caps).QueryAsync(a.Path));t.Complete();}

    [Theory]
    [InlineData(17,false)] [InlineData(128,true)] [InlineData(127,false)] [InlineData(129,false)]
    public async Task PaddedNativeOutputRequiresExactOpenedHandleCapacity(int count,bool accepted)
    {var a=Aurora();var s=new List<HidReplayStep>{Open(a),Lengths(128,128,128),Read(timeout:30),Write(count)};if(accepted)s.Add(Read(CompxReply()));s.Add(Close());var t=new AuroraMouseTransport(s);var r=await new IoAuroraProvider(t,t.Clock,t.Caps).QueryAsync(a.Path);if(accepted)Assert.Equal((42,false,true),r);else Assert.Null(r);Assert.Empty(t.Caps.Calls);t.Complete();}

    [Theory]
    [InlineData(16,17,17)] [InlineData(17,16,17)] [InlineData(17,17,-1)] [InlineData(17,32769,17)]
    public async Task InvalidOpenedHandleCapsPreventEvenTheFlush(int input,int output,int feature)
    {var a=Aurora();var t=new AuroraMouseTransport([Open(a),Lengths(input,output,feature),Close()]);Assert.Null(await new IoAuroraProvider(t,t.Clock,t.Caps).QueryAsync(a.Path));t.Complete();}

    [Theory]
    [InlineData(0)] [InlineData(1)] [InlineData(8)]
    public async Task ShortOptionalFeatureDoesNotDisableInterruptAndNeverEnablesFeatureRead(int feature)
    {var a=Aurora();var t=new AuroraMouseTransport([Open(a),Lengths(17,17,feature),Read(timeout:30),Write(),Read(CompxReply()),Close()]);Assert.Equal((42,false,true),await new IoAuroraProvider(t,t.Clock,t.Caps).QueryAsync(a.Path));t.Complete();}

    [Fact]
    public async Task FeatureFallbackUsesOneGetAtCachedFeatureLength()
    {var a=Aurora();var t=new AuroraMouseTransport([Open(a),Lengths(128,128,128),Read(timeout:30),Write(128),Read(),Feature([..CompxReply(),..new byte[111]],128,8),Close()]);Assert.Equal((42,false,true),await new IoAuroraProvider(t,t.Clock,t.Caps).QueryAsync(a.Path));t.Complete();}

    [Theory]
    [InlineData(299999,true)] [InlineData(300000,false)]
    public async Task SilentCacheHasStrictBoundaryAndKeepsUnknownChargeUnknown(long age,bool retained)
    {var a=Aurora();var s=new List<HidReplayStep>{Enum(0x3554,a)};AuroraQuery(s,a,CompxReply(73,3));s.Add(Enum(0x3554,a));AuroraQuery(s,a,null);var t=new AuroraMouseTransport(s);var p=new IoAuroraProvider(t,t.Clock,t.Caps);await p.PollAsync();var before=p.SnapshotState();t.Clock.Milliseconds+=age-280;var r=Assert.Single(await p.PollAsync());Assert.Equal(retained?(int?)73:null,r.Level);Assert.False(r.Online);Assert.False(r.ChargingKnown);Assert.True(r.WakeOnInput);Assert.Equal(before,p.SnapshotState());t.Complete();}

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task FinalReadOrCloseCancellationRollsBackCacheAndDisposesHandle(bool close)
    {var a=Aurora();var s=new List<HidReplayStep>{Enum(0x3554,a)};AuroraQuery(s,a,CompxReply(73));s.Add(Enum(0x3554,a));AuroraQuery(s,a,CompxReply(99));var t=new AuroraMouseTransport(s);var p=new IoAuroraProvider(t,t.Clock,t.Caps);await p.PollAsync();var before=p.SnapshotState();using var c=new CancellationTokenSource();if(close)t.AfterClose=c.Cancel;else{int reads=0;t.AfterRead=()=>{if(++reads==2)c.Cancel();};}await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>p.PollAsync(c.Token));Assert.Equal(before,p.SnapshotState());t.Complete();}

    [Fact]
    public async Task DeviceDisappearsDuringReadWithoutRefreshingCacheOrLeakingHandle()
    {var a=Aurora();var t=new AuroraMouseTransport([Open(a),Lengths(),Read(timeout:30),Write(),Read() with{Failure=new IOException("device disappeared")},Close()]);Assert.Null(await new IoAuroraProvider(t,t.Clock,t.Caps).QueryAsync(a.Path));t.Complete();}
    [Fact]
    public async Task SilentCableTriesOnlyFreshReceiverAndDuplicateControlsNeverSelectArbitrarily()
    {var a=Aurora();var c=Aurora("c",true);var s=new List<HidReplayStep>{Enum(0x3554,a,c)};AuroraQuery(s,c,null);AuroraQuery(s,a,CompxReply(42));var t=new AuroraMouseTransport(s);Assert.Equal(42,Assert.Single(await new IoAuroraProvider(t,t.Clock,t.Caps).PollAsync()).Level);t.Complete();t=new AuroraMouseTransport([Enum(0x3554,a,a with{Path="other"u8.ToArray()})]);var r=Assert.Single(await new IoAuroraProvider(t,t.Clock,t.Caps).PollAsync());Assert.Null(r.Level);Assert.False(r.Online);t.Complete();}

    [Fact]
    public async Task LegacyBackendWithoutMetadataStillUsesSourceSeventeenByteRequest()
    {var a=Aurora();var t=new AuroraMouseTransport([Open(a),new(HidReplayOperation.GetReportLengths){DeviceId="a",ReportLengths=null},Read(timeout:30),Write(),Read(CompxReply()),Close()]);Assert.Equal((42,false,true),await new IoAuroraProvider(t,t.Clock).QueryAsync(a.Path));t.Complete();}

    [Fact]
    public async Task CancellationAtFreshTimestampRollsBackCacheAssignment()
    {var a=Aurora();var s=new List<HidReplayStep>{Enum(0x3554,a)};AuroraQuery(s,a,CompxReply(99));var t=new AuroraMouseTransport(s);using var c=new CancellationTokenSource();t.Clock.OnTimeRead=c.Cancel;var p=new IoAuroraProvider(t,t.Clock,t.Caps);await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>p.PollAsync(c.Token));Assert.Null(p.SnapshotState());t.Complete();}
}