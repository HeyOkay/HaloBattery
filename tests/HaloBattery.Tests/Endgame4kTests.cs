using HaloBattery.Core.Providers.Vendors;
using Xunit;
using static HaloBattery.Tests.HeldStatefulMouseWire;
using P=HaloBattery.Core.Providers.Vendors.Endgame4kProtocol;

namespace HaloBattery.Tests;

public sealed class Endgame4kTests
{
    [Theory]
    [InlineData("receiver",0x1970)] [InlineData("wired",0x1968)] [InlineData("wired",0x1982)]
    public void EndpointIsOneExplicitTransportAndSourceDoesNotInventAnInterfaceGate(string transport,int pid)
    {var a=FourK(pid:pid) with{InterfaceNumber=9};Assert.Equal(a,Endgame4kProvider.SelectEndpoint([a],transport));}

    [Fact]
    public void CaseDuplicatesChooseLastEndpointButTwoReceiversAreNeverPairedOrGuessed()
    {var a=FourK("Receiver");var b=FourK("receiver");Assert.Equal(b,Endgame4kProvider.SelectEndpoint([a,b],"receiver"));Assert.Throws<P.ProtocolError>(()=>Endgame4kProvider.SelectEndpoint([a,FourK("other")],"receiver"));}

    [Theory]
    [InlineData(0)] [InlineData(1)] [InlineData(2)] [InlineData(3)] [InlineData(4)] [InlineData(5)] [InlineData(6)]
    public void ForeignIdentityCollectionAndUnsafePathsCannotSelectEndpoint(int kind)
    {var a=FourK();a=kind switch{0=>a with{VendorId=0x1234},1=>a with{ProductId=0x1961},2=>a with{UsagePage=0xff02},3=>a with{Usage=1},4=>a with{Path=[]},5=>a with{Path=[0x61,0,0x62]},_=>a with{Path=[0xc3,0x28]}};Assert.Throws<P.ProtocolError>(()=>Endgame4kProvider.SelectEndpoint([a],"receiver"));}

    [Theory]
    [InlineData("receiver",false)] [InlineData("wired",false)] [InlineData("auto",true)]
    public async Task MissingAcknowledgementOrUnselectedTransportRefusesBeforeEnumeration(string transport,bool ack)
    {var t=new HeldStatefulMouseTransport([]);await Assert.ThrowsAnyAsync<ArgumentException>(()=>new Endgame4kProvider(t,t.Clock,()=>0).ProbeExperimentalAsync(transport,ack));t.Complete();}

    [Theory]
    [InlineData(0)] [InlineData(75)] [InlineData(100)]
    public async Task ReceiverReadsIdentityThenExactlyOneBatteryAndNeverClaimsFreshnessOrCharging(byte level)
    {var a=FourK();var s=new List<HaloBattery.Tests.Golden.HidReplayStep>();FourKProbe(s,a,battery:A1Reply(level));var t=new HeldStatefulMouseTransport(s);var r=await new Endgame4kProvider(t,t.Clock,()=>0).ProbeExperimentalAsync("receiver",true);Assert.NotNull(r);Assert.Equal(("XM2w 4k","1968","01 10","receiver",(int?)level),(r.Model,r.MousePid,r.FirmwareBytes,r.Transport,r.Percentage));Assert.Null(r.Charging);Assert.False(r.ChargingKnown);Assert.Equal(new[]{(int)level},r.Samples);Assert.Equal("unverified",r.Freshness);Assert.Equal(new double[]{350,350},t.Clock.Delays);t.Complete();}

    [Fact]
    public async Task WiredIdentityMustMatchAndItsInferredChargingHasNoPercentageOrSamples()
    {var a=FourK("cable",0x1982);var s=new List<HaloBattery.Tests.Golden.HidReplayStep>();FourKProbe(s,a,A1Identity(0x1982),A1Reply(100));var t=new HeldStatefulMouseTransport(s);var r=await new Endgame4kProvider(t,t.Clock,()=>0).ProbeExperimentalAsync("wired",true);Assert.NotNull(r);Assert.Equal("XM2w 4k v2",r.Model);Assert.Equal("01 07",r.FirmwareBytes);Assert.Null(r.Percentage);Assert.True(r.Charging);Assert.False(r.ChargingKnown);Assert.Empty(r.Samples);Assert.Equal("USB connection inference",r.ChargingBasis);Assert.Equal("unverified",r.Freshness);t.Complete();}

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task UnsupportedIdentityOrWiredMismatchNeverSendsBattery(bool wired)
    {var a=FourK(pid:wired?0x1968:0x1970);var t=new HeldStatefulMouseTransport([Enum(0x3367,a),Open(a),Send(A1Request(14)),Feature(A1Identity(wired?0x1982:0x1972)),Close()]);Assert.Null(await new Endgame4kProvider(t,t.Clock,()=>0).ProbeExperimentalAsync(wired?"wired":"receiver",true));t.Complete();}

    // qu1ncky/BatteryTray mice_brands.rs @0d0cb99 (MIT) anchors B4 freshness on the 0E reply sent just before it: a
    // B4 "ok" that still carries the identity's 67 33 is that reply, and its 0x67 is refused as a level. Pins that
    // the held diagnostic reader already refuses it.
    [Fact]
    public async Task BatteryReplyStillHoldingTheIdentityIsRefusedAsStale()
    {var a=FourK();var s=new List<HaloBattery.Tests.Golden.HidReplayStep>();FourKProbe(s,a,battery:A1Identity());var t=new HeldStatefulMouseTransport(s);var p=new Endgame4kProvider(t,t.Clock,()=>0);Assert.Null(await p.ProbeExperimentalAsync("receiver",true));Assert.Contains(p.Diagnostics,line=>line.StartsWith("phase=battery",StringComparison.Ordinal));t.Complete();}

    [Fact]
    public async Task SuccessFromOneUnitIsNeverCachedForADifferentFailedUnit()
    {var a=FourK();var b=FourK("second");var s=new List<HaloBattery.Tests.Golden.HidReplayStep>();FourKProbe(s,a);s.Add(Enum(0x3367,b));s.Add(Open(b));s.Add(Send(A1Request(14)));s.Add(Feature(A1Reply(95,8)));s.Add(Close());var t=new HeldStatefulMouseTransport(s);var p=new Endgame4kProvider(t,t.Clock,()=>0);Assert.NotNull(await p.ProbeExperimentalAsync("receiver",true));Assert.Null(await p.ProbeExperimentalAsync("receiver",true));t.Complete();}

    [Fact]
    public async Task PrivateTransportExceptionTextDoesNotEscapeDiagnostics()
    {var a=FourK();var t=new HeldStatefulMouseTransport([Enum(0x3367,a),Open(a),Send(A1Request(14)) with{Failure=new IOException("PRIVATE-HID-PATH-SERIAL")},Close()]);var p=new Endgame4kProvider(t,t.Clock,()=>0);Assert.Null(await p.ProbeExperimentalAsync("receiver",true));Assert.DoesNotContain("PRIVATE",string.Join(" ",p.Diagnostics),StringComparison.Ordinal);t.Complete();}

    [Fact]
    public async Task CloseFailurePropagatesWithoutReturningAValidLookingDiagnosticReading()
    {var a=FourK();var s=new List<HaloBattery.Tests.Golden.HidReplayStep>();FourKProbe(s,a);s[^1]=Close() with{Failure=new IOException("PRIVATE-CLOSE")};var t=new HeldStatefulMouseTransport(s);var p=new Endgame4kProvider(t,t.Clock,()=>0);await Assert.ThrowsAsync<IOException>(()=>p.ProbeExperimentalAsync("receiver",true));Assert.DoesNotContain("PRIVATE",string.Join(" ",p.Diagnostics),StringComparison.Ordinal);t.Complete();}

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task LateBatteryOrFinalCloseCancellationNeverReturnsDiagnosticReading(bool close)
    {var a=FourK();var s=new List<HaloBattery.Tests.Golden.HidReplayStep>();FourKProbe(s,a);var t=new HeldStatefulMouseTransport(s);using var c=new CancellationTokenSource();if(close)t.AfterClose=c.Cancel;else{int reads=0;t.AfterRead=()=>{if(++reads==2)c.Cancel();};}await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>new Endgame4kProvider(t,t.Clock,()=>0).ProbeExperimentalAsync("receiver",true,c.Token));t.Complete();}
}