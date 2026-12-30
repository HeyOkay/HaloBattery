using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Tests.Golden;
using Xunit;
using static HaloBattery.Tests.VendorMouseQueryWire;

namespace HaloBattery.Tests;

public sealed class MoondropTests
{
    [Theory]
    [InlineData(0x27,64)] [InlineData(0x31,64)] [InlineData(0x27,4)] [InlineData(0x31,0)]
    public void OnlySourcedReadPrefixesAreSentAtRequestedCapacity(int command,int length)
    {Assert.Equal(MoonRequest(command,length),MoondropProvider.MakeRequest(command,length));}

    [Theory]
    [InlineData(0,0,false)] [InlineData(100,1,true)] [InlineData(50,255,true)]
    public void BatteryPreservesZeroFullAndSourceLinkTruthiness(byte level,byte link,bool linked)
    {Assert.Equal((linked,(int)level),MoondropProvider.ParseBattery(MoonBattery(level,link)));}

    [Theory]
    [InlineData(0)] [InlineData(1)] [InlineData(9)]
    public void ShortBatteryCannotPublish(int length)
    {Assert.Null(MoondropProvider.ParseBattery(MoonBattery()[..length]));}

    [Theory]
    [InlineData(0,0x4a)] [InlineData(1,0x81)] [InlineData(2,0x31)] [InlineData(3,5)] [InlineData(9,101)] [InlineData(9,255)]
    public void WrongBatteryReportDirectionCommandLengthAndRangeAreRefused(int index,byte value)
    {var r=MoonBattery();r[index]=value;Assert.Null(MoondropProvider.ParseBattery(r));}

    [Theory]
    [InlineData(0,false)] [InlineData(1,true)] [InlineData(255,true)]
    public void LinkHasSourceBooleanSemantics(byte link,bool expected)
    {Assert.Equal(expected,MoondropProvider.ParseLink(MoonLink(link)));}

    [Fact]
    public void LinkRequiresAllHeaderFieldsAndAtLeastOnePayloadByte()
    {Assert.Null(MoondropProvider.ParseLink([0x4b,0x80,0x31]));Assert.Null(MoondropProvider.ParseLink([0x4b,0x80,0x31,0,1]));Assert.Null(MoondropProvider.ParseLink([0x4b,0x80,0x27,1,1]));}

    [Fact]
    public async Task ValidDongleBatteryIsAHeadsetReadingAndSuppressesCablePathInference()
    {var a=Moon("single-no-col");var s=new List<HidReplayStep>{Enum(0x35d8,a)};MoonRead(s,a,MoonBattery());var t=new VendorMouseQueryTransport(s);t.Caps.Set(a,input:64,output:64);var r=Assert.Single(await new MoondropProvider(t,t.Clock,t.Caps).PollAsync());Assert.Equal(("moondrop:gm01","MOONDROP GM01 Pro",50,false,true,"headset","2.4 GHz receiver"),(r.Key,r.Name,r.Level,r.Charging,r.Online,r.Kind,r.Via));t.Complete();}

    [Fact]
    public async Task BatteryLinkDownIsOfflineWithoutNumberAndDoesNotAskLinkAgain()
    {var a=Moon();var s=new List<HidReplayStep>{Enum(0x35d8,a)};MoonRead(s,a,MoonBattery(linked:0));var t=new VendorMouseQueryTransport(s);t.Caps.Set(a,input:64,output:64);var r=Assert.Single(await new MoondropProvider(t,t.Clock,t.Caps).PollAsync());Assert.Null(r.Level);Assert.False(r.Online);t.Complete();}

    [Fact]
    public async Task SilentBatteryUsesOnlySourcedLinkFallbackAndKeepsMissingNumberDistinctFromZero()
    {var a=Moon();var t=new VendorMouseQueryTransport([Enum(0x35d8,a),Open(a),Write(MoonRequest()),Read(),Read(),Write(MoonRequest(0x31)),Read(MoonLink()),Close()]);t.Caps.Set(a,input:64,output:64);var r=Assert.Single(await new MoondropProvider(t,t.Clock,t.Caps).PollAsync());Assert.Null(r.Level);Assert.True(r.Online);Assert.False(r.Charging);t.Complete();}

    [Fact]
    public async Task MatchingHeaderButInvalidBatteryPayloadMovesToLinkWithoutGuessingAnotherBatteryQuery()
    {var a=Moon();var bad=MoonBattery(101);var t=new VendorMouseQueryTransport([Open(a),Write(MoonRequest()),Read(bad),Write(MoonRequest(0x31)),Read(MoonLink()),Close()]);Assert.Equal((true,(int?)null),await new MoondropProvider(t,t.Clock,t.Caps).ReadAsync(a.Path,64));t.Complete();}

    [Theory]
    [InlineData("single-no-col",true,"USB cable")] [InlineData("dongle&COL01",false,"")]
    public async Task CableInferenceRunsOnlyAfterNoControlAnswer(string path,bool cable,string? via)
    {var a=Moon(path);var t=new VendorMouseQueryTransport([Enum(0x35d8,a)]);t.Caps.Set(a,input:0,output:0);var r=Assert.Single(await new MoondropProvider(t,t.Clock,t.Caps).PollAsync());Assert.Null(r.Level);Assert.Equal(cable,r.Charging);Assert.Equal(cable,r.Online);Assert.Equal(via,r.Via);t.Complete();}

    // Before #965 only interface 3 was read, so only an interface 3 consumer path without a
    // &col marker could suggest the USB cable. No capture shows the cable on interface 4: a
    // single-collection interface 4 path that gives no control answer (lengths refused, or
    // opened and silent) is an offline headset row, never "USB cable, charging". The same
    // path on interface 3 still takes the cable inference.
    [Theory]
    [InlineData(3,true,"USB cable")] [InlineData(4,false,"")]
    public async Task CableInferenceStaysOnInterface3(int iface,bool cable,string via)
    {var a=Moon("single-no-col",iface);var t=new VendorMouseQueryTransport([Enum(0x35d8,a)]);t.Caps.Set(a,input:0,output:0);var r=Assert.Single(await new MoondropProvider(t,t.Clock,t.Caps).PollAsync());Assert.Equal((null,cable,cable,via),(r.Level,r.Charging,r.Online,r.Via));t.Complete();}

    [Fact]
    public async Task SilentInterface4ControlCollectionWithoutColMarkerIsNotACable()
    {var a=Moon("single-no-col",4);var t=new VendorMouseQueryTransport([Enum(0x35d8,a),Open(a),Write(MoonRequest()),Read(),Read(),Write(MoonRequest(0x31)),Read(),Read(),Close()]);t.Caps.Set(a,input:64,output:64);var r=Assert.Single(await new MoondropProvider(t,t.Clock,t.Caps).PollAsync());Assert.Equal(((int?)null,false,false,""),(r.Level,r.Charging,r.Online,r.Via));t.Complete();}

    [Fact]
    public async Task CableFallbackNeverKeepsAHistoricalBatteryLevel()
    {var a=Moon();var c=Moon("cable-no-col");var s=new List<HidReplayStep>{Enum(0x35d8,a)};MoonRead(s,a,MoonBattery(75));s.Add(Enum(0x35d8,c));var t=new VendorMouseQueryTransport(s);t.Caps.Set(a,input:64,output:64);t.Caps.Set(c,input:0,output:0);var p=new MoondropProvider(t,t.Clock,t.Caps);Assert.Equal(75,Assert.Single(await p.PollAsync()).Level);var r=Assert.Single(await p.PollAsync());Assert.Null(r.Level);Assert.True(r.Charging);t.Complete();}

    [Theory]
    [InlineData(0)] [InlineData(1)] [InlineData(2)] [InlineData(3)]
    public async Task ForeignPidInterfaceAndPageNeverOpenOrInspectCaps(int kind)
    {var a=Moon();a=kind switch{0=>a with{ProductId=0x0134},1=>a with{InterfaceNumber=2},2=>a with{UsagePage=1},_=>a with{InterfaceNumber=5}};var t=new VendorMouseQueryTransport([Enum(0x35d8,a)]);Assert.Empty(await new MoondropProvider(t,t.Clock,t.Caps).PollAsync());Assert.Empty(t.Caps.Calls);t.Complete();}

    [Theory]
    [InlineData(3)] [InlineData(4)]
    public async Task ConsumerCollectionIsReadOnInterface3Or4(int iface)
    {var a=Moon(iface:iface);var s=new List<HidReplayStep>{Enum(0x35d8,a)};MoonRead(s,a,MoonBattery());var t=new VendorMouseQueryTransport(s);t.Caps.Set(a,input:64,output:64);var r=Assert.Single(await new MoondropProvider(t,t.Clock,t.Caps).PollAsync());Assert.Equal(50,r.Level);Assert.Equal("2.4 GHz receiver",r.Via);t.Complete();}

    // #965 review (HeyOkay): interface 4 is read only for the 000C:0001 collection the
    // owner's capture answered on. Another consumer usage on interface 4 is never opened,
    // and its caps are never inspected, even when Windows can't tell its report lengths
    // (unknown lengths pass the length checks by design).
    [Theory]
    [InlineData(0x0003)] [InlineData(0x0005)]
    public async Task Interface4ConsumerCollectionWithAnotherUsageIsNeverOpened(int usage)
    {var a=Moon("rx&mi_04&col01",4) with{Usage=(ushort)usage};var t=new VendorMouseQueryTransport([Enum(0x35d8,a)]);Assert.Empty(await new MoondropProvider(t,t.Clock,t.Caps).PollAsync());Assert.Empty(t.Caps.Calls);t.Complete();}

    // Interface 3 keeps the rule it had before #965: any consumer usage there is read.
    [Theory]
    [InlineData(0x0001)] [InlineData(0x0005)]
    public async Task Interface3KeepsReadingAnyConsumerUsage(int usage)
    {var a=Moon("rx&mi_03",3) with{Usage=(ushort)usage};var s=new List<HidReplayStep>{Enum(0x35d8,a)};MoonRead(s,a,MoonBattery());var t=new VendorMouseQueryTransport(s);t.Caps.Set(a,input:64,output:64);var r=Assert.Single(await new MoondropProvider(t,t.Clock,t.Caps).PollAsync());Assert.Equal(50,r.Level);Assert.Equal("2.4 GHz receiver",r.Via);t.Complete();}

    // The owner's enumeration from #965 (interface 3 FF02:0002 with 65-byte reports,
    // interface 4 collection 3 000C:0001 with 64-byte reports) plus an unrelated interface 4
    // consumer collection listed BEFORE the right one with unknown report lengths: only the
    // 000C:0001 collection is inspected and opened, and it answers 4b 80 27 06 .. 01 32.
    [Fact]
    public async Task MixedGm01EnumerationOpensOnlyTheInterface4ConsumerControlCollection()
    {
        var vendor=Info(0x35d8,0x0133,"rx&mi_03",0xff02,2,3,"MOONDROP GM01 Pro");
        var other=Moon("rx&mi_04&col01",4) with{Usage=0x0005};
        var control=Moon("rx&mi_04&col03",4);
        var reply=MoonBattery(0x32,1);
        var s=new List<HidReplayStep>{Enum(0x35d8,vendor,other,control)};MoonRead(s,control,reply);
        var t=new VendorMouseQueryTransport(s);t.Caps.Set(vendor,input:65,output:65);t.Caps.Set(control,input:64,output:64);
        var r=Assert.Single(await new MoondropProvider(t,t.Clock,t.Caps).PollAsync());
        Assert.Equal(("moondrop:gm01",50,true,false,"2.4 GHz receiver"),(r.Key,r.Level,r.Online,r.Charging,r.Via));
        Assert.All(t.Caps.Calls,p=>Assert.Equal(control.Path,p));Assert.NotEmpty(t.Caps.Calls);t.Complete();
    }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task LateReadOrFinalCloseCancellationNeverReturnsPowerAndClosesHandle(bool close)
    {var a=Moon();var s=new List<HidReplayStep>();MoonRead(s,a,MoonBattery());var t=new VendorMouseQueryTransport(s);using var c=new CancellationTokenSource();if(close)t.AfterClose=c.Cancel;else t.AfterRead=c.Cancel;await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>new MoondropProvider(t,t.Clock,t.Caps).ReadAsync(a.Path,64,c.Token));t.Complete();}
}