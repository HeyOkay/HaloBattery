using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Tests.Golden;
using Xunit;
using static HaloBattery.Tests.HeldStatefulMouseWire;

namespace HaloBattery.Tests;

public sealed class FinalmouseTests
{
    [Theory]
    [InlineData(36)] [InlineData(38)] [InlineData(5)] [InlineData(37)]
    public void ReadCommandsUseExactReportFourLengthAndHighCommandBit(int command)
    {Assert.Equal(UlxRequest(command),FinalmouseProvider.Request(command));}

    [Fact]
    public void PureFramerPreservesTheSourcedPayloadExampleWithoutCreatingAnyDeviceWrite()
    {Assert.Equal(UlxRequest(18,[1]),FinalmouseProvider.Request(18,new byte[]{1}));}

    [Fact]
    public void ParserMasksHighCommandBitAndUsesPayloadLengthRatherThanEchoLengthByte()
    {var r=UlxFrame(0x92,1);r[1]=0xff;var parsed=FinalmouseProvider.ParseFrame(r);Assert.Equal(18,parsed?.Command);Assert.Equal(new byte[]{1},parsed?.Payload);Assert.Null(FinalmouseProvider.ParseFrame([4,3,18,1,1]));Assert.Null(FinalmouseProvider.ParseFrame([5,5,38,3,80]));Assert.Null(FinalmouseProvider.ParseFrame([]));}

    [Theory]
    [InlineData(0,null)] [InlineData(65535,null)] [InlineData(2900,0)] [InlineData(3000,0)] [InlineData(3620,5)] [InlineData(3660,10)] [InlineData(3740,25)] [InlineData(3810,38)] [InlineData(3880,50)] [InlineData(4170,75)] [InlineData(4196,78)] [InlineData(4276,88)] [InlineData(4380,100)] [InlineData(4400,100)]
    public void XPanelCurveUsesSourceKnotsHalfUpRoundingAndInvalidVoltageSentinels(int mv,int? expected)
    {Assert.Equal(expected,FinalmouseProvider.VoltsToPercent(mv));Assert.Equal(expected,FinalmouseProvider.ParseVbat([(byte)(mv&255),(byte)(mv>>8)]));}

    [Theory]
    [InlineData(0,0)] [InlineData(100,100)] [InlineData(101,null)] [InlineData(255,null)]
    public void BatteryStatusRequiresThreeBytesButItsVoltageIsNotAnInventedValidityGate(byte level,int? expected)
    {Assert.Equal(expected,FinalmouseProvider.ParseBatteryStatus([level,0,0]));Assert.Null(FinalmouseProvider.ParseBatteryStatus([level,0]));Assert.Null(FinalmouseProvider.ParseVbat([1]));}

    [Fact]
    public async Task ValidStatusAsksLinkThenBatteryThenChargingWithoutVoltageFallback()
    {var a=Ulx();var s=new List<HidReplayStep>{Enum(0x361d,a)};UlxRead(s,a,80);var t=new HeldStatefulMouseTransport(s);var r=Assert.Single(await new FinalmouseProvider(t,t.Clock).PollAsync());Assert.Equal(("finalmouse:0100","Finalmouse UltralightX",80,false,true,"mouse"),(r.Key,r.Name,r.Level,r.Charging,r.Online,r.Kind));t.Complete();}

    [Theory]
    [InlineData(4196,78,false)] [InlineData(4276,88,true)]
    public async Task MissingBatteryStatusFallsBackToCapturedLittleEndianVoltageThenCharging(int mv,int expected,bool charging)
    {var a=Ulx();var s=new List<HidReplayStep>{Open(a)};UlxAsk(s,36,[1]);UlxAsk(s,38,null);UlxAsk(s,5,[(byte)(mv&255),(byte)(mv>>8)]);UlxAsk(s,37,[charging?(byte)1:(byte)0]);s.Add(Close());var t=new HeldStatefulMouseTransport(s);var r=await new FinalmouseProvider(t,t.Clock).ReadAsync(a.Path);Assert.Equal(((int?)expected,charging,(bool?)true),r);t.Complete();}

    [Fact]
    public async Task OutOfRangeStateOfChargeUsesVoltageInsteadOfClamping()
    {var a=Ulx();var s=new List<HidReplayStep>{Open(a)};UlxAsk(s,36,[1]);UlxAsk(s,38,[255,0,0]);UlxAsk(s,5,[0x28,0x0f]);UlxAsk(s,37,[0]);s.Add(Close());var t=new HeldStatefulMouseTransport(s);Assert.Equal(((int?)50,false,(bool?)true),await new FinalmouseProvider(t,t.Clock).ReadAsync(a.Path));t.Complete();}

    [Fact]
    public async Task UnknownLinkStillReadsBatteryButExplicitLinkDownStopsImmediately()
    {var a=Ulx();var s=new List<HidReplayStep>{Open(a)};UlxAsk(s,36,[]);UlxAsk(s,38,[70,0,0x10]);UlxAsk(s,37,[0]);s.Add(Close());s.Add(Open(a));UlxAsk(s,36,[0]);s.Add(Close());var t=new HeldStatefulMouseTransport(s);var p=new FinalmouseProvider(t,t.Clock);Assert.Equal(((int?)70,false,(bool?)true),await p.ReadAsync(a.Path));Assert.Equal(((int?)null,false,(bool?)false),await p.ReadAsync(a.Path));t.Complete();}

    [Theory]
    [InlineData(0,false)] [InlineData(1,true)] [InlineData(2,false)] [InlineData(255,false)]
    public async Task OnlyChargingPayloadOneIsInterpretedAsCharging(byte flag,bool expected)
    {var a=Ulx();var s=new List<HidReplayStep>();UlxRead(s,a,42,flag);var t=new HeldStatefulMouseTransport(s);Assert.Equal(((int?)42,expected,(bool?)true),await new FinalmouseProvider(t,t.Clock).ReadAsync(a.Path));t.Complete();}

    [Theory]
    [InlineData(299999,true)] [InlineData(300000,false)]
    public async Task FrozenSourceClockRetainsSilentPresentLevelOnlyStrictlyBeforeThreeHundredSeconds(long age,bool retained)
    {var a=Ulx();var s=new List<HidReplayStep>{Enum(0x361d,a)};UlxRead(s,a,80,1);s.Add(Enum(0x361d,a));s.Add(Open(a));UlxAsk(s,36,[0]);s.Add(Close());var t=new HeldStatefulMouseTransport(s);t.AdvanceReadTime=false;var p=new FinalmouseProvider(t,t.Clock);await p.PollAsync();t.Clock.Milliseconds=age;var values=await p.PollAsync();if(retained){var r=Assert.Single(values);Assert.Equal(80,r.Level);Assert.True(r.Charging);Assert.False(r.Online);Assert.True(r.Asleep);Assert.True(r.WakeOnInput);}else Assert.Empty(values);t.Complete();}

    [Fact]
    public async Task CableFirmwarePidAndNonVendorPagesNeverOpenOrSendAnything()
    {var a=Ulx(pid:0x0102);var b=Ulx() with{UsagePage=1};var t=new HeldStatefulMouseTransport([Enum(0x361d,a,b)]);Assert.Empty(await new FinalmouseProvider(t,t.Clock).PollAsync());t.Complete();}

    [Fact]
    public async Task UsageOneIsPreferredButNoOtherInterfaceOrProductStringGateIsInvented()
    {var a=Ulx("preferred") with{InterfaceNumber=9,Product="arbitrary source label"};var b=Ulx("fallback",usage:2);var s=new List<HidReplayStep>{Enum(0x361d,b,a)};UlxRead(s,a);var t=new HeldStatefulMouseTransport(s);Assert.Single(await new FinalmouseProvider(t,t.Clock).PollAsync());t.Complete();}

    [Fact]
    public async Task WrongReportAndUnrelatedCommandAreSkippedWithoutResendingTheRequest()
    {var a=Ulx();var t=new HeldStatefulMouseTransport([Open(a),Write(UlxRequest(36)),Read([1,0,5,0]),Read(UlxFrame(18,1)),Read(UlxFrame(36,1)),Close()]);using(var session=NativeHyperXSessionFactory.FromTransport(t).Open(a.Path))Assert.Equal(new byte[]{1},await new FinalmouseProvider(t,t.Clock).AskAsync(session,36));t.Complete();}

    [Fact]
    public async Task ReadErrorStopsTheCurrentDeviceWithoutVoltageOrChargingFallbackAndKeepsHistory()
    {var a=Ulx();var s=new List<HidReplayStep>{Enum(0x361d,a)};UlxRead(s,a,80);s.Add(Enum(0x361d,a));s.Add(Open(a));s.Add(Write(UlxRequest(36)));s.Add(Read() with{Failure=new IOException("device disappeared")});s.Add(Close());var t=new HeldStatefulMouseTransport(s);var p=new FinalmouseProvider(t,t.Clock);await p.PollAsync();var before=p.SnapshotState();var r=Assert.Single(await p.PollAsync());Assert.Equal(80,r.Level);Assert.False(r.Online);Assert.Equal(before,p.SnapshotState());t.Complete();}

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task LateChargeReadOrFinalCloseCancellationRestoresHistoryAndClosesHandle(bool close)
    {var a=Ulx();var s=new List<HidReplayStep>{Enum(0x361d,a)};UlxRead(s,a,80);s.Add(Enum(0x361d,a));UlxRead(s,a,99);var t=new HeldStatefulMouseTransport(s);var p=new FinalmouseProvider(t,t.Clock);await p.PollAsync();var before=p.SnapshotState();using var c=new CancellationTokenSource();if(close)t.AfterClose=c.Cancel;else{int reads=0;t.AfterRead=()=>{if(++reads==3)c.Cancel();};}await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>p.PollAsync(c.Token));Assert.Equal(before,p.SnapshotState());t.Complete();}

    [Fact]
    public async Task CancellationAtFreshTimestampRollsBackCacheAssignment()
    {var a=Ulx();var s=new List<HidReplayStep>{Enum(0x361d,a)};UlxRead(s,a,99);var t=new HeldStatefulMouseTransport(s);using var c=new CancellationTokenSource();t.Clock.OnTimeRead=()=>{if(t.Clock.Milliseconds>=150)c.Cancel();};var p=new FinalmouseProvider(t,t.Clock);await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>p.PollAsync(c.Token));Assert.Empty(p.SnapshotState());t.Complete();}
}