using System.Security.Cryptography;
using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Tests.Golden;
using Xunit;
using static HaloBattery.Tests.ControllerStreamWire;
using static HaloBattery.Tests.KeyboardTransactionsWire;

namespace HaloBattery.Tests;

public sealed class ShieldTests
{
    [Theory]
    [InlineData(0,0)] [InlineData(100,100)] [InlineData(101,null)]
    public void BatteryRequiresExactReportLengthHeaderAndRange(byte raw,int? expected)
    {
        Assert.Equal(expected,ShieldProvider.ParseBattery(ShieldBattery(raw)));
        Assert.Equal(expected,ShieldProvider.ParseBattery(ShieldBattery(raw,33)));
        foreach(int length in new[]{0,3,14,32,34,64,66})Assert.Null(ShieldProvider.ParseBattery(new byte[length]));
        var r=ShieldBattery();r[2]=1;Assert.Null(ShieldProvider.ParseBattery(r));r[2]=0;r[1]=58;Assert.Null(ShieldProvider.ParseBattery(r));
    }
    [Theory]
    [InlineData(1,2,2,true)] [InlineData(1,2,3,false)] [InlineData(0,2,2,false)]
    [InlineData(1,2,0,null)] [InlineData(2,2,2,null)] [InlineData(1,3,2,null)] [InlineData(1,2,7,null)]
    public void ChargerUnknownIsDistinctFromNotCharging(byte connected,byte type,byte state,bool? expected)
    {Assert.Equal(expected,ShieldProvider.ParseCharger(ShieldCharger(connected,type,state)));}
    [Fact]
    public void BoardSerialUsesFourteenRawBytesNotTheHidSerialOrBoardRevision()
    {
        var r=ShieldBoard();Assert.Equal(Convert.ToHexString("controller0001"u8).ToLowerInvariant(),ShieldProvider.ParseSerial(r));r[3]=99;r[4]=87;Assert.Equal(Convert.ToHexString("controller0001"u8).ToLowerInvariant(),ShieldProvider.ParseSerial(r));Assert.Null(ShieldProvider.ParseSerial(ShieldBoard("")));
        Assert.Null(ShieldProvider.ParseSerial(ShieldBattery()));Assert.Null(ShieldProvider.ParseSerial(r[..19]));
    }
    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task OnlyThreeLiteralQueriesSkipNoiseAndCloseBeforeReturning(bool padded)
    {
        var d=Shield();var s=new List<HidReplayStep>{Enum(0x0955,d),Open(d)};
        foreach(byte command in new byte[]{7,58,16}){s.Add(Write(ShieldRequest(command)));s.Add(Read(65,1000,[1,99]));s.Add(Read(65,1000,command==7?ShieldBattery(73,padded?65:33):command==58?ShieldCharger(length:padded?65:33):ShieldBoard(length:padded?65:33)));}
        s.Add(Close());var t=new KeyboardTransactionsTransport(s){AdvanceReadTime=false};
        var r=Assert.Single(await new ShieldProvider(t,t.Clock,()=>0).PollAsync());Assert.Equal(73,r.Level);Assert.True(r.Charging);Assert.True(r.ChargingKnown);Assert.Equal("gamepad",r.Kind);Assert.Equal("shield",r.Source);t.Complete();
    }
    private static void Query(List<HidReplayStep> s,byte command,byte[] reply){s.Add(Write(ShieldRequest(command)));s.Add(Read(65,1000,reply));}
    private static void Pad(List<HidReplayStep> s,HaloBattery.Core.Transport.HidDeviceInfo d,byte level=73,byte state=2,string serial="controller0001")
    {s.Add(Open(d));Query(s,7,ShieldBattery(level));Query(s,58,ShieldCharger(state:state));Query(s,16,ShieldBoard(serial));s.Add(Close());}
    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task BoardIdentityIsRereadAtSamePortAndNoBatteryCacheSurvivesFailure(bool chargerFailure)
    {
        var d=Shield();var s=new List<HidReplayStep>{Enum(0x0955,d)};Pad(s,d);s.Add(Enum(0x0955,d));s.Add(Open(d));Query(s,7,ShieldBattery(40));
        if(chargerFailure)s.Add(Write(ShieldRequest(58)) with{Failure=new IOException("charger disappeared")});else Query(s,58,ShieldCharger(1,2,0));
        Query(s,16,ShieldBoard("controller0002"));s.Add(Close());s.Add(Enum(0x0955,d));s.Add(Open(d));s.Add(Write(ShieldRequest(7)) with{Failure=new IOException("unplug")});s.Add(Close());
        var t=new KeyboardTransactionsTransport(s){AdvanceReadTime=false};var p=new ShieldProvider(t,t.Clock,()=>0);var first=Assert.Single(await p.PollAsync());var second=Assert.Single(await p.PollAsync());Assert.NotEqual(first.Key,second.Key);Assert.Equal(40,second.Level);Assert.False(second.ChargingKnown);Assert.Empty(await p.PollAsync());t.Complete();
    }
    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task PhysicalBoardUsbWinsOverBluetoothInEitherEnumerationOrder(bool usbFirst)
    {
        var bt=Shield("VID&00020955_PID&7214");var usb=Shield("vid_0955&pid_7214");var s=new List<HidReplayStep>{Enum(0x0955,usbFirst?usb:bt,usbFirst?bt:usb)};Pad(s,usbFirst?usb:bt,usbFirst?(byte)65:(byte)73);Pad(s,usbFirst?bt:usb,usbFirst?(byte)73:(byte)65);var t=new KeyboardTransactionsTransport(s){AdvanceReadTime=false};var r=Assert.Single(await new ShieldProvider(t,t.Clock,()=>0).PollAsync());Assert.Equal(65,r.Level);Assert.Equal("",r.Via);Assert.StartsWith("shield:board:",r.Key);t.Complete();
    }
    [Fact]
    public async Task MissingBoardSerialKeepsDistinctPathFallbacksAndHidSerialIsOnlyFallback()
    {
        var a=Shield("a");var b=Shield("b");var s=new List<HidReplayStep>{Enum(0x0955,a,b)};Pad(s,a,serial:"");Pad(s,b,serial:"");var t=new KeyboardTransactionsTransport(s){AdvanceReadTime=false};var r=await new ShieldProvider(t,t.Clock,()=>0).PollAsync();Assert.Equal(2,r.Count);Assert.NotEqual(r[0].Key,r[1].Key);Assert.Equal("shield:"+Convert.ToHexString(SHA256.HashData(a.Path)).ToLowerInvariant()[..16],r[0].Key);t.Complete();
    }
    [Theory]
    [InlineData(-1)] [InlineData(32)] [InlineData(34)]
    public async Task IncompleteOutputAbortsBeforeAnyInputOrOtherQuery(int sent)
    {var d=Shield();var t=new KeyboardTransactionsTransport([Open(d),Write(ShieldRequest(7),result:sent),Close()]);Assert.Null(await new ShieldProvider(t,t.Clock,()=>0).ReadAsync(d.Path));t.Complete();}
    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task CancellationAfterReadOrAfterCloseRejectsLateReading(bool onClose)
    {
        var d=Shield();var s=new List<HidReplayStep>();if(onClose)Pad(s,d);else{s.Add(Open(d));Query(s,7,ShieldBattery());s.Add(Close());}var t=new KeyboardTransactionsTransport(s){AdvanceReadTime=false};using var c=new CancellationTokenSource();if(onClose)t.AfterClose=c.Cancel;else t.AfterRead=c.Cancel;await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>new ShieldProvider(t,t.Clock,()=>0).ReadAsync(d.Path,c.Token));t.Complete();
    }
    [Fact]
    public async Task ForeignPidNeverOpensRegardlessProductName()
    {var d=Shield() with{ProductId=0x7215,Product="NVIDIA SHIELD Controller"};var t=new KeyboardTransactionsTransport([Enum(0x0955,d)]);Assert.Empty(await new ShieldProvider(t,t.Clock,()=>0).PollAsync());t.Complete();}
    [Fact]
    public async Task SilentBatteryUsesOneSecondDeadlineAndClosesWithoutChargerOrBoardWrites()
    {var d=Shield();var t=new KeyboardTransactionsTransport([Open(d),Write(ShieldRequest(7)),Read(65,1000),Close()]);Assert.Null(await new ShieldProvider(t,t.Clock,()=>t.Clock.Milliseconds/1000d).ReadAsync(d.Path));Assert.Equal(1000,t.Clock.Milliseconds);t.Complete();}
    [Fact]
    public async Task MatchingHeaderStopsQueryButMalformedLengthIsNotAcceptedAsBattery()
    {var d=Shield();var t=new KeyboardTransactionsTransport([Open(d),Write(ShieldRequest(7)),Read(65,1000,[3,7,0,100]),Close()]);Assert.Null(await new ShieldProvider(t,t.Clock,()=>0).ReadAsync(d.Path));t.Complete();}
    [Theory]
    [InlineData("\u0130","i\u0307")]
    [InlineData("\u039f\u03a3","\u03bf\u03c2")]
    [InlineData("\u039f\u03a3\u0391","\u03bf\u03c3\u03b1")]
    [InlineData("\ufb03","\ufb03")]
    [InlineData("\u00df","\u00df")]
    [InlineData("\u13a0","\uab70")]
    [InlineData("\u039f\u03a3\u0301","\u03bf\u03c2\u0301")]
    [InlineData("\u039f\u03a3\u0301\u0391","\u03bf\u03c3\u0301\u03b1")]
    [InlineData("A\u03a3\u0345","a\u03c2\u0345")]
    public void FallbackIdentityUsesPythonLowerWithoutCasefoldAndHonoursFinalSigmaContext(string input,string expected)
    {Assert.Equal(expected,ShieldIdentity.Lower(input));}
    [Theory]
    [InlineData("\u0130","i\u0307")]
    [InlineData("\u039f\u03a3\u0301","\u03bf\u03c2\u0301")]
    public async Task MissingBoardIdentityUsesPythonLowerOfActualHidSerial(string serial,string expected)
    {
        var d=Shield(serial:serial);var steps=new List<HidReplayStep>{Enum(0x0955,d)};Pad(steps,d,serial:"");var t=new KeyboardTransactionsTransport(steps){AdvanceReadTime=false};var result=Assert.Single(await new ShieldProvider(t,t.Clock,()=>0).PollAsync());Assert.Equal("shield:"+expected,result.Key);Assert.Equal(73,result.Level);t.Complete();
    }}
