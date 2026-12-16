using System.Security.Cryptography;
using System.Text;
using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Tests.Golden;
using Xunit;
using static HaloBattery.Tests.HeldStatefulMouseWire;

namespace HaloBattery.Tests;

public sealed class EndgameWeTests
{
    [Theory]
    [InlineData(4,"0804000000000000000000000000000049")] [InlineData(3,"080300000000000000000000000000004A")]
    public void OnlyTheTwoDocumentedFeatureQueriesHaveExactSeventeenByteChecksum(int command,string hex)
    {Assert.Equal(Convert.FromHexString(hex),EndgameWeProvider.QueryFrame(command));}

    [Theory]
    [InlineData(0)] [InlineData(7)] [InlineData(15)] [InlineData(255)]
    public void UndocumentedQueryOpcodesCannotBeBuilt(int command)
    {Assert.Throws<ArgumentException>(()=>EndgameWeProvider.QueryFrame(command));}

    [Fact]
    public void ReceiverPairingRemovesBothWindowsCollectionSuffixesButPreservesUnitIdentity()
    {var c="HID#VID_3367&PID_1961&MI_01&COL07#7&receiver_a&0&0006#{hid-guid}"u8.ToArray();var r="hid#vid_3367&pid_1961&mi_01&col05#7&receiver_a&0&0004#{hid-guid}"u8.ToArray();var other="hid#vid_3367&pid_1961&mi_01&col05#7&receiver_b&0&0004#{hid-guid}"u8.ToArray();Assert.Equal(EndgameWeProvider.ReceiverPath(c),EndgameWeProvider.ReceiverPath(r));Assert.NotEqual(EndgameWeProvider.ReceiverPath(c),EndgameWeProvider.ReceiverPath(other));Assert.Equal(new byte[]{(byte)'a',0xc0},EndgameWeProvider.ReceiverPath([(byte)'A',0xc0,(byte)'&',(byte)'C',(byte)'O',(byte)'L',(byte)'0',(byte)'4']));}

    [Theory]
    [InlineData(1)] [InlineData(10)]
    public void PayloadBoundsUseExactSourceSizeAndChecksum(int size)
    {var payload=Enumerable.Range(1,size).Select(x=>(byte)x).ToArray();Assert.Equal(payload,EndgameWeProvider.ReplyPayload(WeReply(4,payload),4));}

    [Theory]
    [InlineData(0,8)] [InlineData(1,3)] [InlineData(2,1)] [InlineData(3,1)] [InlineData(4,1)] [InlineData(5,0)] [InlineData(5,11)]
    public void WrongReportOpcodeAddressAndPayloadSizeAreRefusedEvenWithGoodChecksum(int index,byte value)
    {var r=WeReply(4,75,0);r[index]=value;WeChecksum(r);Assert.Null(EndgameWeProvider.ReplyPayload(r,4));}

    [Fact]
    public void WrongChecksumShortOrOversizedFramesAreNeverTrimmedIntoReplies()
    {var r=WeReply(4,75,0);Assert.Null(EndgameWeProvider.ReplyPayload(r[..16],4));Assert.Null(EndgameWeProvider.ReplyPayload([..r,0],4));r[16]^=1;Assert.Null(EndgameWeProvider.ReplyPayload(r,4));}

    [Theory]
    [InlineData(0,0,1,false,true,true)] [InlineData(100,0,1,false,true,true)] [InlineData(95,1,0,true,true,true)] [InlineData(75,0,0,false,false,true)] [InlineData(75,2,1,false,true,false)]
    public async Task BatteryThenLinkHaveSourceKnownChargeAndTransientLinkPolicies(byte level,byte power,byte link,bool charging,bool online,bool known)
    {var c=We();var r=We("receiver&col02",true);var s=new List<HidReplayStep>{Enum(0x3367,c,r),Open(r,"r"),Open(c,"c")};WeQuery(s,4,WeReply(4,level,power));WeQuery(s,3,WeReply(3,link));s.Add(Close("c"));s.Add(Close("r"));var t=new HeldStatefulMouseTransport(s);t.AdvanceReadTime=false;var v=Assert.Single(await new EndgameWeProvider(t,t.Clock,()=>0).PollAsync());Assert.Equal(((int?)level,charging,online,known,!online),(v.Level,v.Charging,v.Online,v.ChargingKnown,v.WakeOnInput));Assert.Equal("endgame_we:"+Convert.ToHexString(SHA256.HashData(c.Path)).ToLowerInvariant()[..16],v.Key);t.Complete();}

    // qu1ncky/BatteryTray oem_mouse.rs @0d0cb99 (MIT): the XM2we cable 3367:1960 takes the same feature
    // request and report-9 reply and is asked for the level only.
    private static HaloBattery.Core.Transport.HidDeviceInfo WeCable(string path="cable&col04",bool reply=false)=>Info(0x3367,0x1960,path,reply?0xff01:0xff02,reply?0:2);

    [Theory]
    [InlineData(80,0,false)] [InlineData(95,1,true)]
    public async Task CableAsksOnlyTheBatteryAndIsOnlineUnderItsOwnKey(byte level,byte power,bool charging)
    {var c=WeCable();var r=WeCable("cable&col02",true);var s=new List<HidReplayStep>{Enum(0x3367,c,r),Open(r,"r"),Open(c,"c")};WeQuery(s,4,WeReply(4,level,power));s.Add(Close("c"));s.Add(Close("r"));var t=new HeldStatefulMouseTransport(s);var v=Assert.Single(await new EndgameWeProvider(t,t.Clock,()=>0).PollAsync());
     Assert.Equal(((int?)level,charging,true,true,false,"USB cable","Endgame Gear XM2we"),(v.Level,v.Charging,v.Online,v.ChargingKnown,v.WakeOnInput,v.Via,v.Name));Assert.Equal("endgame_we:"+Convert.ToHexString(SHA256.HashData(c.Path)).ToLowerInvariant()[..16],v.Key);t.Complete();}

    [Fact]
    public async Task CableAndReceiverTogetherAreTwoIconsAndTheReceiverIsStillAsked()
    {var rc=We();var rr=We("receiver&col02",true);var cc=WeCable();var cr=WeCable("cable&col02",true);var s=new List<HidReplayStep>{Enum(0x3367,rc,rr,cc,cr),Open(rr,"r"),Open(rc,"c")};WeQuery(s,4,WeReply(4,75,0));WeQuery(s,3,WeReply(3,0));s.Add(Close("c"));s.Add(Close("r"));s.Add(Open(cr,"r"));s.Add(Open(cc,"c"));WeQuery(s,4,WeReply(4,76,1));s.Add(Close("c"));s.Add(Close("r"));var t=new HeldStatefulMouseTransport(s);var v=await new EndgameWeProvider(t,t.Clock,()=>0).PollAsync();
     Assert.Equal(2,v.Count);Assert.NotEqual(v[0].Key,v[1].Key);Assert.Equal((75,false,""),(v[0].Level,v[0].Online,v[0].Via));Assert.Equal((76,true,true,"USB cable"),(v[1].Level,v[1].Online,v[1].Charging,v[1].Via));t.Complete();}

    [Fact]
    public async Task MissingChargeByteStaysUnknownAndDoesNotInventAValue()
    {var c=We();var r=We("receiver&col02",true);var s=new List<HidReplayStep>{Enum(0x3367,c,r),Open(r,"r"),Open(c,"c")};WeQuery(s,4,WeReply(4,75));WeQuery(s,3,WeReply(3,1));s.Add(Close("c"));s.Add(Close("r"));var t=new HeldStatefulMouseTransport(s);var v=Assert.Single(await new EndgameWeProvider(t,t.Clock,()=>0).PollAsync());Assert.Equal(75,v.Level);Assert.False(v.Charging);Assert.False(v.ChargingKnown);t.Complete();}

    [Fact]
    public async Task DuplicateExactCommandPathsAreQueriedOnlyOnceWithTwoOwnedHandles()
    {var c=We();var r=We("receiver&col02",true);var s=new List<HidReplayStep>{Enum(0x3367,c,c,r),Open(r,"r"),Open(c,"c")};WeQuery(s,4,WeReply(4,75,0));WeQuery(s,3,WeReply(3,1));s.Add(Close("c"));s.Add(Close("r"));var t=new HeldStatefulMouseTransport(s);Assert.Single(await new EndgameWeProvider(t,t.Clock,()=>0).PollAsync());t.Complete();}

    [Fact]
    public async Task UnrelatedInputIsSkippedBeforeMatchingReplyWithoutAnotherFeatureWrite()
    {var c=We();var r=We("receiver&col02",true);var t=new HeldStatefulMouseTransport([Open(r,"r"),Open(c,"c"),Send(WeRequest(4),id:"c"),Read(WeReply(15,1),400,"r"),Read(WeReply(4,75,0),400,"r"),Close("c"),Close("r")]);using(var reader=NativeHyperXSessionFactory.FromTransport(t).Open(r.Path)){using(var sender=NativeHyperXSessionFactory.FromTransport(t).Open(c.Path))Assert.Equal(new byte[]{75,0},await new EndgameWeProvider(t,t.Clock,()=>0).QueryAsync(sender,reader,4));}t.Complete();}

    [Theory]
    [InlineData(-1)] [InlineData(0)] [InlineData(16)] [InlineData(18)]
    public async Task AnyNonexactFeatureSendSkipsInputAndLeavesBorrowedHandlesCallerOwned(int count)
    {var c=We();var r=We("receiver&col02",true);var t=new HeldStatefulMouseTransport([Open(r,"r"),Open(c,"c"),Send(WeRequest(4),count,"c"),Close("c"),Close("r")]);using(var reader=NativeHyperXSessionFactory.FromTransport(t).Open(r.Path)){using(var sender=NativeHyperXSessionFactory.FromTransport(t).Open(c.Path))Assert.Null(await new EndgameWeProvider(t,t.Clock,()=>0).QueryAsync(sender,reader,4));}t.Complete();}

    [Theory]
    [InlineData(0)] [InlineData(1)] [InlineData(2)] [InlineData(3)]
    public async Task WrongModelCollectionOrPhysicalReceiverNeverOpensAnything(int kind)
    {var c=We();var r=We("receiver&col02",true);if(kind==0)c=c with{ProductId=0x1970};if(kind==1)c=c with{Usage=0};if(kind==2)c=c with{UsagePage=0xff01};if(kind==3)r=r with{Path="other&col02"u8.ToArray()};var t=new HeldStatefulMouseTransport([Enum(0x3367,c,r)]);Assert.Empty(await new EndgameWeProvider(t,t.Clock,()=>0).PollAsync());t.Complete();}

    [Fact]
    public async Task SourceHasNoRetainedCacheAndStillAsksLinkAfterInvalidBattery()
    {var c=We();var r=We("receiver&col02",true);var s=new List<HidReplayStep>{Enum(0x3367,c,r),Open(r,"r"),Open(c,"c")};WeQuery(s,4,WeReply(4,75,0));WeQuery(s,3,WeReply(3,1));s.Add(Close("c"));s.Add(Close("r"));s.Add(Enum(0x3367,c,r));s.Add(Open(r,"r"));s.Add(Open(c,"c"));WeQuery(s,4,WeReply(4,101,0));WeQuery(s,3,WeReply(3,0));s.Add(Close("c"));s.Add(Close("r"));var t=new HeldStatefulMouseTransport(s);var p=new EndgameWeProvider(t,t.Clock,()=>0);Assert.Single(await p.PollAsync());Assert.Empty(await p.PollAsync());t.Complete();}

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task LateLinkReadOrFinalCloseCancellationPublishesNothingAndClosesBoth(bool close)
    {var c=We();var r=We("receiver&col02",true);var s=new List<HidReplayStep>{Enum(0x3367,c,r),Open(r,"r"),Open(c,"c")};WeQuery(s,4,WeReply(4,75,0));WeQuery(s,3,WeReply(3,1));s.Add(Close("c"));s.Add(Close("r"));var t=new HeldStatefulMouseTransport(s);using var cancel=new CancellationTokenSource();if(close){int closed=0;t.AfterClose=()=>{if(++closed==2)cancel.Cancel();};}else{int reads=0;t.AfterRead=()=>{if(++reads==2)cancel.Cancel();};}await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>new EndgameWeProvider(t,t.Clock,()=>0).PollAsync(cancel.Token));t.Complete();}

    [Fact]
    public async Task FailedCommandOpenStillClosesAlreadyAcquiredReader()
    {var c=We();var r=We("receiver&col02",true);var t=new HeldStatefulMouseTransport([Enum(0x3367,c,r),Open(r,"r"),Open(c,"c") with{Failure=new IOException("gone")},Close("r")]);Assert.Empty(await new EndgameWeProvider(t,t.Clock,()=>0).PollAsync());t.Complete();}

    [Fact]
    public async Task EnumerationNonIoFailureEscapesAsInSourceRatherThanBeingSilentlyHardened()
    {var t=new HeldStatefulMouseTransport([Enum(0x3367) with{Failure=new NotSupportedException("source non-IO failure")}]);await Assert.ThrowsAsync<NotSupportedException>(()=>new EndgameWeProvider(t,t.Clock,()=>0).PollAsync());t.Complete();}
    [Theory]
    [InlineData("HID#H&COL07\n#I&0006#GUID","hid#h\n#i#guid")]
    [InlineData("HID#H&COL07#I&0006\n#GUID","hid#h#i\n#guid")]
    [InlineData("HID#H&COL07\n\n#I&0006#GUID","hid#h\n\n#i&0006#guid")]
    [InlineData("HID#H&COL07\r\n#I&0006#GUID","hid#h\r\n#i&0006#guid")]
    [InlineData("HID#H&COL07#I&0006\n\n#GUID","hid#h#i&0006\n\n#guid")]
    [InlineData("HID#H&COL07#I&0006\r\n#GUID","hid#h#i&0006\r\n#guid")]
    public void ReceiverPathPreservesPythonRegexDollarSingleLfSemantics(string path,string expected)
    {Assert.Equal(Encoding.UTF8.GetBytes(expected),EndgameWeProvider.ReceiverPath(Encoding.UTF8.GetBytes(path)));}

    [Fact]
    public async Task EscapingNonIoCommandCloseFailureStillRetiresAcquiredReaderAndPublishesNothing()
    {var c=We();var r=We("receiver&col02",true);var s=new List<HidReplayStep>{Enum(0x3367,c,r),Open(r,"r"),Open(c,"c")};WeQuery(s,4,WeReply(4,75,0));WeQuery(s,3,WeReply(3,1));s.Add(Close("c") with{Failure=new NotSupportedException("command close fixture fault")});s.Add(Close("r"));var t=new HeldStatefulMouseTransport(s);await Assert.ThrowsAsync<NotSupportedException>(()=>new EndgameWeProvider(t,t.Clock,()=>0).PollAsync());t.Complete();}
}