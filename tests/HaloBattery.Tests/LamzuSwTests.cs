using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Tests.Golden;
using Xunit;
using static HaloBattery.Tests.AuroraMouseWire;

namespace HaloBattery.Tests;

public sealed class LamzuSwTests
{
    [Fact]
    public void OfficialAuroraCommandHasOneReportZeroAndSixtyFourPayloadBytes()
    {Assert.Equal(AuroraRequest(),LamzuSwProvider.MakeRequest());}

    [Theory]
    [InlineData(0,0,false,true)] [InlineData(100,1,true,true)] [InlineData(75,2,null,false)] [InlineData(75,255,null,false)]
    public void ReplyPreservesExactPercentageAndTriStateCharge(byte level,byte flag,bool? charging,bool known)
    {var expected=(Level:(int)level,Charging:charging,ChargingKnown:known);Assert.Equal(expected,LamzuSwProvider.ParseReply(AuroraReply(level,flag)));Assert.Equal(expected,LamzuSwProvider.ParseReply(AuroraReply(level,flag)[1..]));}

    [Theory]
    [InlineData(0)] [InlineData(8)] [InlineData(63)] [InlineData(66)] [InlineData(128)]
    public void OnlyCanonicalSixtyFourOrSixtyFiveByteRepliesAreAccepted(int length)
    {var r=new byte[length];AuroraReply().AsSpan(0,Math.Min(65,length)).CopyTo(r);Assert.Null(LamzuSwProvider.ParseReply(r));}

    [Theory]
    [InlineData(0,1)] [InlineData(1,0xa2)] [InlineData(1,0xa4)] [InlineData(3,1)] [InlineData(4,1)] [InlineData(6,0x82)] [InlineData(8,101)] [InlineData(8,255)]
    public void ReportTagTargetCommandAndLevelAreAllRequired(int index,byte value)
    {var r=AuroraReply();r[index]=value;Assert.Null(LamzuSwProvider.ParseReply(r));}

    [Fact]
    public void EndpointIsStrictAndCasefoldAliasesDoNotCreateTwoPhysicalChoices()
    {var a=Tachi();Assert.Equal(a,LamzuSwProvider.SelectEndpoint([a with{UsagePage=0xffa0},a]));var b=Tachi("A");Assert.Equal(b,LamzuSwProvider.SelectEndpoint([a,b]));Assert.Throws<ArgumentException>(()=>LamzuSwProvider.SelectEndpoint([a,Tachi("other")]));}

    [Theory]
    [InlineData(0)] [InlineData(1)] [InlineData(2)] [InlineData(3)] [InlineData(4)] [InlineData(5)] [InlineData(6)]
    public void WrongIdentityCollectionOrUnsafePathCannotSelect(int kind)
    {var a=Tachi();a=kind switch{0=>a with{VendorId=0x258a},1=>a with{ProductId=0x2022},2=>a with{InterfaceNumber=1},3=>a with{UsagePage=0xffa0},4=>a with{Usage=1},5=>a with{Path=[]},_=>a with{Path=[0x61,0,0x62]}};Assert.Throws<ArgumentException>(()=>LamzuSwProvider.SelectEndpoint([a]));}

    [Fact]
    public async Task DiagnosticWithoutExplicitAcknowledgementCannotEnumerateOrOpen()
    {var t=new AuroraMouseTransport([]);await Assert.ThrowsAsync<ArgumentException>(()=>new LamzuSwProvider(t,t.Clock,t.Caps).ProbeExperimentalAsync());t.Complete();}

    [Theory]
    [InlineData(128)] [InlineData(1041)] [InlineData(32768)]
    public async Task ExplicitDiagnosticPerformsOneSourcedReportAndOneGetUsingCachedCapacity(int capacity)
    {var a=Tachi();var t=new AuroraMouseTransport([Enum(0x37b0,a),Open(a),Lengths(0,0,capacity),Send(),Feature(AuroraReply(100,1),capacity),Close()]);var p=new LamzuSwProvider(t,t.Clock,t.Caps);var r=await p.ProbeExperimentalAsync(true);Assert.NotNull(r);Assert.Equal(100,r.Percentage);Assert.True(r.Charging);Assert.True(r.ChargingKnown);Assert.Equal(new double[]{100},t.Clock.Delays);t.Complete();}

    [Theory]
    [InlineData(0)] [InlineData(64)] [InlineData(32769)]
    public async Task DiagnosticInvalidCapacityClosesBeforeAnyCommand(int feature)
    {var a=Tachi();var t=new AuroraMouseTransport([Enum(0x37b0,a),Open(a),Lengths(0,0,feature),Close()]);Assert.Null(await new LamzuSwProvider(t,t.Clock,t.Caps).ProbeExperimentalAsync(true));t.Complete();}

    [Theory]
    [InlineData(-1)] [InlineData(0)] [InlineData(64)] [InlineData(66)]
    public async Task DiagnosticShortWriteNeverReadsCachedResponse(int result)
    {var a=Tachi();var t=new AuroraMouseTransport([Enum(0x37b0,a),Open(a),Lengths(0,0,65),Send(result:result),Close()]);Assert.Null(await new LamzuSwProvider(t,t.Clock,t.Caps).ProbeExperimentalAsync(true));t.Complete();}

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task DiagnosticLateReadOrFinalCloseCancellationNeverReturnsReading(bool close)
    {var a=Tachi();var t=new AuroraMouseTransport([Enum(0x37b0,a),Open(a),Lengths(0,0,65),Send(),Feature(AuroraReply()),Close()]);using var c=new CancellationTokenSource();if(close)t.AfterClose=c.Cancel;else t.AfterRead=c.Cancel;await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>new LamzuSwProvider(t,t.Clock,t.Caps).ProbeExperimentalAsync(true,c.Token));t.Complete();}
    [Theory]
    [InlineData("enumeration")] [InlineData("open")] [InlineData("send")] [InlineData("delay")] [InlineData("read")]
    public async Task DiagnosticFourSecondDeadlineCannotPublishLateReply(string phase)
    {var a=Tachi();var s=new List<HidReplayStep>{Enum(0x37b0,a)};if(phase!="enumeration"){s.Add(Open(a));if(phase!="open"){s.Add(Lengths(0,0,65));s.Add(Send());if(phase=="read")s.Add(Feature(AuroraReply()));}s.Add(Close());}var t=new AuroraMouseTransport(s);double now=0;if(phase=="enumeration")t.AfterEnumerate=_=>now=4;else if(phase=="open")t.AfterOpen=()=>now=4;else if(phase=="send")t.AfterSend=()=>now=4;else if(phase=="delay")t.Clock.AfterDelay=()=>now=4;else t.AfterRead=()=>now=4;var p=new LamzuSwProvider(t,t.Clock,t.Caps,()=>now);Assert.Null(await p.ProbeExperimentalAsync(true));Assert.Contains(p.Diagnostics,line=>line.Contains("budget exhausted",StringComparison.Ordinal));t.Complete();}

    [Fact]
    public async Task DiagnosticRefusesRfDelayWhenItWouldExactlyReachDeadline()
    {var a=Tachi();var t=new AuroraMouseTransport([Enum(0x37b0,a),Open(a),Lengths(0,0,65),Send(),Close()]);double now=0;t.AfterSend=()=>now=3.9;Assert.Null(await new LamzuSwProvider(t,t.Clock,t.Caps,()=>now).ProbeExperimentalAsync(true));Assert.Empty(t.Clock.Delays);t.Complete();}

    [Fact]
    public void InvalidUtf8CannotBecomeAnExperimentalEndpoint()
    {Assert.Throws<ArgumentException>(()=>LamzuSwProvider.SelectEndpoint([Tachi() with{Path=[0xc3,0x28]}]));}
    [Fact]
    public async Task DiagnosticNativeCloseFailurePropagatesWithoutReturningAReading()
    {var a=Tachi();var t=new AuroraMouseTransport([Enum(0x37b0,a),Open(a),Lengths(0,0,65),Send(),Feature(AuroraReply()),Close() with{Failure=new IOException("native close incomplete")}]);var p=new LamzuSwProvider(t,t.Clock,t.Caps);await Assert.ThrowsAsync<IOException>(()=>p.ProbeExperimentalAsync(true));Assert.Contains(p.Diagnostics,line=>line.Contains("native close incomplete",StringComparison.Ordinal));t.Complete();}
}