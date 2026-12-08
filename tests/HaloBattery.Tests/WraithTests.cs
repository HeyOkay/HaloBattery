using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Tests.Golden;
using Xunit;
using static HaloBattery.Tests.VendorMouseQueryWire;

namespace HaloBattery.Tests;

public sealed class WraithTests
{
    [Theory]
    [InlineData(0,0,false)] [InlineData(100,0,false)] [InlineData(44,0x80,true)] [InlineData(100,0x80,true)]
    public void InputStatusUsesLowSevenBitsAndOneChargingBit(byte level,byte flag,bool expected)
    {Assert.Equal(((int)level,expected),WraithProvider.ParseStatus([9,(byte)(level|flag)]));}

    [Theory]
    [InlineData(0)] [InlineData(1)]
    public void TruncatedStatusCannotPublish(int length)
    {Assert.Null(WraithProvider.ParseStatus(new byte[length]));}

    [Fact]
    public void WrongReportAndOutOfRangeSevenBitLevelAreRefused()
    {Assert.Null(WraithProvider.ParseStatus([8,44]));Assert.Null(WraithProvider.ParseStatus([9,101]));Assert.Null(WraithProvider.ParseStatus([9,0xff]));}

    [Theory]
    [InlineData(18,"Wraith W1")] [InlineData(20,"Wraith W1 Freestyle")] [InlineData(1,"Wraith W1")]
    public void ModelDisplayNameHelperMatchesSourceWithoutAdmittingUnknownHardware(int model,string name)
    {Assert.Equal(name,WraithProvider.ModelName(model));}

    [Theory]
    [InlineData(18)] [InlineData(20)]
    public async Task ProbeUsesLastFeatureCollectionAndOnlyTheTwoSourcedModelValues(int model)
    {var first=Wraith("first");var last=Wraith("last");var t=new VendorMouseQueryTransport([Open(last),Send([9,0x8f]),Feature([9,0x8f,0,(byte)model]),Close()]);Assert.Equal(model,await new WraithProvider(t,t.Clock,t.Caps).ProbeAsync([first,last]));t.Complete();}

    [Fact]
    public async Task ExplicitForeignModelResponseStopsWithoutTryingEarlierCollection()
    {var first=Wraith("first");var last=Wraith("last");var t=new VendorMouseQueryTransport([Open(last),Send([9,0x8f]),Feature([9,0x8f,0,1]),Close()]);Assert.Null(await new WraithProvider(t,t.Clock,t.Caps).ProbeAsync([first,last]));t.Complete();}

    [Fact]
    public async Task RefusedLastCollectionMayProbeEarlierFeatureCollection()
    {var first=Wraith("first");var last=Wraith("last");var t=new VendorMouseQueryTransport([Open(last,"last"),Send([9,0x8f],id:"last") with{Failure=new IOException("gone")},Close("last"),Open(first),Send([9,0x8f]),Feature([9,0x8f,0,18]),Close()]);Assert.Equal(18,await new WraithProvider(t,t.Clock,t.Caps).ProbeAsync([first,last]));t.Complete();}

    [Fact]
    public async Task StatusKeepsAllInputReadersOpenAndSeparateCommandHandleThenClosesReadersFirst()
    {var a=Wraith("first");var b=Wraith("last");var t=new VendorMouseQueryTransport([Open(a,"r1"),Open(b,"r2"),Open(b,"cmd"),Send([9,0x86,0],id:"cmd"),Feature(id:"cmd"),Feature(id:"cmd"),Read(timeout:50,id:"r1"),Read([9,0xac],timeout:50,id:"r2"),Close("r1"),Close("r2"),Close("cmd")]);t.Caps.Set(a,input:2,feature:9);t.Caps.Set(b,input:2,feature:9);Assert.Equal((44,true),await new WraithProvider(t,t.Clock,t.Caps).ReadStatusAsync([a,b],[a,b],false));Assert.Equal(new double[]{200,150,20},t.Clock.Delays);t.Complete();}

    [Fact]
    public async Task ButtonStillPerformsBothGetDelaysEvenWhenFirstFeatureReadFails()
    {var a=Wraith();var t=new VendorMouseQueryTransport([Open(a),Send([9,0x86,4]),Feature() with{Failure=new IOException("no feature reply")},Feature(),Close()]);using(var session=NativeHyperXSessionFactory.FromTransport(t).Open(a.Path))Assert.True(await new WraithProvider(t,t.Clock,t.Caps).ButtonAsync(session,4));Assert.Equal(new double[]{150,20},t.Clock.Delays);t.Complete();}

    [Fact]
    public async Task NoInputReadersStillOpenAndCloseTheSourceCommandWithoutSendingStatusRequest()
    {var a=Wraith();var t=new VendorMouseQueryTransport([Open(a),Close()]);t.Caps.Set(a,input:0,feature:9);Assert.Null(await new WraithProvider(t,t.Clock,t.Caps).ReadStatusAsync([a],[a],true));t.Complete();}

    [Fact]
    public async Task ModelsAreReprobedEachPollAndCachedNameNeverClaimsANonW1Reply()
    {var a=Wraith();var t=new VendorMouseQueryTransport([Enum(0x093a,a),Open(a,"probe1"),Send([9,0x8f],id:"probe1"),Feature([9,0x8f,0,18],id:"probe1"),Close("probe1"),Open(a,"cmd"),Close("cmd"),Enum(0x093a,a),Open(a,"probe2"),Send([9,0x8f],id:"probe2"),Feature([9,0x8f,0,1],id:"probe2"),Close("probe2")]);t.Caps.Set(a,feature:9);var p=new WraithProvider(t,t.Clock,t.Caps);var first=Assert.Single(await p.PollAsync());Assert.Null(first.Level);Assert.False(first.Online);Assert.Empty(await p.PollAsync());Assert.Single(p.SnapshotState());t.Complete();}

    [Theory]
    [InlineData(0)] [InlineData(1)] [InlineData(2)]
    public async Task UnknownPidPageOrFeatureCapacityNeverOpens(int kind)
    {var a=Wraith();if(kind==0)a=a with{ProductId=0x1234};if(kind==1)a=a with{UsagePage=0xff04};var t=new VendorMouseQueryTransport([Enum(0x093a,a)]);t.Caps.Set(a,feature:kind==2?8:9);Assert.Empty(await new WraithProvider(t,t.Clock,t.Caps).PollAsync());t.Complete();}

    [Fact]
    public async Task LateFinalCommandCloseCancellationRollsBackNewModelCache()
    {var a=Wraith();var t=new VendorMouseQueryTransport([Enum(0x093a,a),Open(a,"probe"),Send([9,0x8f],id:"probe"),Feature([9,0x8f,0,18],id:"probe"),Close("probe"),Open(a,"cmd"),Close("cmd")]);t.Caps.Set(a,feature:9);using var c=new CancellationTokenSource();int closed=0;t.AfterClose=()=>{if(++closed==2)c.Cancel();};var p=new WraithProvider(t,t.Clock,t.Caps);await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>p.PollAsync(c.Token));Assert.Empty(p.SnapshotState());t.Complete();}
    [Fact]
    public async Task SilentStatusUsesExactSourceButtonOrderThenFourButtonZeroRetries()
    {var a=Wraith();var steps=new List<HidReplayStep>{Open(a,"r"),Open(a,"cmd")};foreach(int button in new[]{0,1,2,4,3,0,0,0,0}){steps.Add(Send([9,0x86,(byte)button],id:"cmd"));steps.Add(Feature(id:"cmd"));steps.Add(Feature(id:"cmd"));}steps.Add(Close("r"));steps.Add(Close("cmd"));var t=new VendorMouseQueryTransport(steps);t.Caps.Set(a,input:2,feature:9);t.Clock.TimeProbeStepMilliseconds=1000;Assert.Null(await new WraithProvider(t,t.Clock,t.Caps).ReadStatusAsync([a],[a],false));Assert.Equal(19,t.Clock.Delays.Count);t.Complete();}
}