using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers.Generic;
using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Core.Transport;
using HaloBattery.Tests.Golden;
using NSubstitute;
using Xunit;
using static HaloBattery.Tests.ReceiverPushWire;

namespace HaloBattery.Tests;

public sealed class ReceiverPushPolicyNativeTests
{
    [Theory]
    [InlineData(0,2)] [InlineData(1,1)] [InlineData(2,3)]
    public async Task AuthoritativeCfgmgrAbsenceSkipsEveryHidApiAndCapsCall(int family,int skips)
    {var raw=Substitute.For<IHidTransport>();var caps=Substitute.For<IGenericHidReportCaps>();var presence=Substitute.For<IHidPresenceSource>();presence.InterfacePaths().Returns(new HashSet<string>{@"\\?\hid#vid_dead&pid_beef#fixture"});var t=new HidEnumerationCache(raw,presence);IDeviceProvider p=family switch{0=>new EweadnProvider(t),1=>new EweadnYdxProvider(t,caps:caps),_=>new AjazzProvider(t,caps:caps)};Assert.Empty(await p.PollAsync());Assert.Empty(raw.ReceivedCalls());Assert.Empty(caps.ReceivedCalls());Assert.Equal(0,t.NativeEnumerations);Assert.Equal(skips,t.AbsentSkips);}

    [Theory]
    [InlineData(0)] [InlineData(1)] [InlineData(2)]
    public async Task ForeignVendorWithKnownPidCannotReachOpenMetadataOrClaim(int family)
    {if(family==0){var a=Ew() with{VendorId=0xdead};var t=new ReceiverPushTransport([Enum(0x089d,a),Enum(0x088d)]);Assert.Empty(await new EweadnProvider(t,t.Clock).PollAsync());t.Complete();}else if(family==1){var a=Ydx() with{VendorId=0xdead};var t=new ReceiverPushTransport([Enum(0x04f3,a)]);Assert.Empty(await new EweadnYdxProvider(t,t.Clock).PollAsync());t.Complete();}else{var a=Aj() with{VendorId=0xdead};var b=Alt() with{VendorId=0xdead};var t=new ReceiverPushTransport([Enum(0x249a,a),Enum(0x248a),Enum(0x3151,b)]);Assert.Empty(await new AjazzProvider(t,t.Clock,t.Caps).PollAsync());Assert.Empty(t.Caps.Calls);t.Complete();}}

    [Theory]
    [InlineData(0)] [InlineData(1)] [InlineData(2)] [InlineData(3)]
    public async Task ImmediatePostOpenCancellationRetiresOwnedHandleBeforeAnyProtocolIo(int family)
    {var a=family switch{0=>Ew(),1=>Ydx(),2=>Aj(),_=>Alt()};var t=new ReceiverPushTransport([Open(a),Close()]);using var c=new CancellationTokenSource();t.AfterOpen=c.Cancel;await Assert.ThrowsAnyAsync<OperationCanceledException>(async()=>{if(family==0)await new EweadnProvider(t,t.Clock).ReadInfoAsync(a.Path,c.Token);else if(family==1)await new EweadnYdxProvider(t,t.Clock,monotonicSeconds:()=>0).ReadAsync([a,Ydx(collection:4)],1.5,cancellationToken:c.Token);else if(family==2)await new AjazzProvider(t,t.Clock,t.Caps).AskAsync(a,c.Token);else await new AjazzProvider(t,t.Clock,t.Caps).DiagnoseAj159Async(a,c.Token);});t.Complete();}

    [Fact]
    public async Task TheKysona5031ReceiverIsEnabledAfterThe615ConfirmationAndNamedAfterItsDongle()
    {
        // Python fa5ca055 (#615) replaced test_kysona_is_not_opened_even_with_valid_vendor_collections:
        // an HP Professor 1 on 3151:5031 answered the same read-only AJ-series exchange.
        Assert.Contains(((ushort)0x3151, (ushort)0x5031), AjazzProvider.EnabledAltTargets);
        var a = Info(0x3151, 0x5031, "alt", product: " 2.4G Wireless Mouse "); var s = new List<HidReplayStep> { Enum(0x249a), Enum(0x248a), Enum(0x3151, a) }; SeriesAsk(s, a, SeriesReply(75));
        var t = new ReceiverPushTransport(s); var r = Assert.Single(await new AjazzProvider(t, t.Clock, t.Caps).PollAsync());
        Assert.Equal(("ajazz:5031", "2.4G Wireless Mouse", (int?)75, "mouse", false), (r.Key, r.Name, r.Level, r.Kind, r.ChargingKnown)); t.Complete();
    }

    [Theory]
    [InlineData(null)] [InlineData("")] [InlineData("   ")]
    public void ANamelessKysonaReceiverIsAGenericWirelessMouseAndTheAj159KeepsItsName(string? product)
    {
        Assert.Equal("2.4G wireless mouse", AjazzProvider.AltLabel(0x5031, "Kysona Uranus", [Info(0x3151, 0x5031, product: product)]));
        Assert.Equal("2.4G wireless mouse", AjazzProvider.AltLabel(0x5031, "Kysona Uranus", []));
        Assert.Equal("AJAZZ AJ159 PRO", AjazzProvider.AltLabel(0x402d, "AJAZZ AJ159 PRO", [Info(0x3151, 0x402d, product: "Other")]));
    }

    [Theory]
    [InlineData(0x3151,0x5031,false)] [InlineData(0x3152,0x402d,true)] [InlineData(0x3151,0xffff,true)]
    public async Task ExplicitAlternateDiagnosticRejectsMissingAckAndUnknownTargetsBeforeAnyIo(int vid,int pid,bool ack)
    {var t=new ReceiverPushTransport([]);var targets=new HashSet<(ushort,ushort)>{((ushort)vid,(ushort)pid)};await Assert.ThrowsAnyAsync<ArgumentException>(()=>new AjazzProvider(t,t.Clock,t.Caps).PollExperimentalAltAsync(targets,ack));t.Complete();}

    [Fact]
    public async Task ExplicitKysonaDiagnosticUsesSourceOuterFlowAndTheOrdinaryPathNowReadsItToo()
    {var a=Alt(pid:0x5031);var s=new List<HidReplayStep>{Enum(0x249a),Enum(0x248a),Enum(0x3151,a)};SeriesAsk(s,a,SeriesReply());s.Add(Enum(0x249a));s.Add(Enum(0x248a));s.Add(Enum(0x3151,a));SeriesAsk(s,a,SeriesReply(64));var t=new ReceiverPushTransport(s);var p=new AjazzProvider(t,t.Clock,t.Caps);var experimental=await p.PollExperimentalAltAsync(new HashSet<(ushort,ushort)>{(0x3151,0x5031)},true);Assert.Equal("ajazz:5031",Assert.Single(experimental).Key);Assert.NotNull(p.SnapshotState().Alt[0x5031].Last);
     // #615 (Python fa5ca055): the ordinary poll reads the 5031 receiver as well
     var ordinary=Assert.Single(await p.PollAsync());Assert.Equal(("ajazz:5031",(int?)64,"2.4G wireless mouse"),(ordinary.Key,ordinary.Level,ordinary.Name));Assert.Contains(((ushort)0x3151,(ushort)0x5031),AjazzProvider.EnabledAltTargets);t.Complete();}

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task ActualRawNativeEweadnNegativeOutputIsIgnoredThroughNativeAndCacheWrappedBackend(bool cached)
    {var a=Ew();var script=new MockHidTransport([Open(a),Nonblock(true),Write(EwRequest(),-1),Read(33,120,EwInfo()),Close()]);var raw=new RawApi(script);IHidTransport transport=new HidApiNative(raw);if(cached)transport=new HidEnumerationCache(transport,Substitute.For<IHidPresenceSource>());Assert.Equal((70,false,"M156"),await new EweadnProvider(transport,new ReceiverPushClock()).ReadInfoAsync(a.Path));Assert.Equal(1,raw.Closed);Assert.Equal(0,raw.Errors);script.AssertComplete();}

    [Fact]
    public async Task ActualRawNativeAjazzNegativeRefusesOrdinaryAndEachSeriesLengthWithoutReads()
    {var a=Aj();var b=Alt();var script=new MockHidTransport([Open(a),Write(AjRequest(),-1),Close(),Open(b),Send(SeriesRequest(33),-1),Send(SeriesRequest(65),-1),Send(SeriesRequest(67),-1),Close()]);var raw=new RawApi(script);var transport=new HidApiNative(raw);var p=new AjazzProvider(transport,new ReceiverPushClock());var first=await p.AskAsync(a);var second=await p.AskSeriesAsync(b);Assert.Null(first.Reading);Assert.False(first.Accepted);Assert.Null(second.Reading);Assert.False(second.Accepted);Assert.Equal(2,raw.Closed);Assert.Equal(0,raw.Errors);script.AssertComplete();}

    [Fact]
    public async Task ProvenNativeYdxBackendMayUseReadOnlySupplementWhenFrozenApiCannotExposeCaps()
    {var i=Ydx();var f=Ydx(collection:4);var script=new MockHidTransport([Open(i,"i"),Open(f,"f"),Nonblock(true,"i"),Read(32,0,id:"i"),Nonblock(false,"i"),Feature(5,32,new byte[32],"f"),Read(32,100,YdxStatus(),"i"),Close("i"),Close("f")]);var raw=new RawApi(script);var transport=new HidApiNative(raw);var caps=new ReceiverPushCaps();caps.Set(i,input:32);caps.Set(f,feature:32);var p=new EweadnYdxProvider(transport,new ReceiverPushClock(),caps,()=>0);var r=await p.ReadAsync([i,f],1.5);Assert.False(r.Deferred);Assert.Equal(((int?)70,false,true,true),r.Reading);Assert.Equal(2,caps.Calls.Count);Assert.Equal(2,raw.Closed);script.AssertComplete();}

    [Fact]
    public async Task ProvenNativeAj159DiagnosticMayUseReadOnlySupplementWithoutChangingOpaqueBackendRules()
    {var a=Alt();var script=new MockHidTransport([Open(a),Send(SeriesRequest(65)),Feature(5,65,SeriesReply()),Close()]);var raw=new RawApi(script);var transport=new HidApiNative(raw);var caps=new ReceiverPushCaps();caps.Set(a,feature:65);Assert.Equal(((int?)70,true),await new AjazzProvider(transport,new ReceiverPushClock(),caps).DiagnoseAj159Async(a));Assert.Single(caps.Calls);Assert.Equal(1,raw.Closed);script.AssertComplete();}

    private sealed class RawApi(MockHidTransport script):IHidApi
    {
        private readonly Dictionary<nint,IHidDevice> handles=[];private int sequence;public int Closed,Errors;
        public nint OpenPath(byte[] path){Assert.Equal(0,path[^1]);nint h=++sequence;handles[h]=script.OpenPath(path[..^1]);return h;}
        public void Close(nint handle){Closed++;handles[handle].Dispose();handles.Remove(handle);}
        public int Write(nint handle,byte[] request)=>handles[handle].Write(request);
        public int SendFeatureReport(nint handle,byte[] request)=>handles[handle].SendFeatureReport(request);
        public int GetFeatureReport(nint handle,byte[] buffer){var r=handles[handle].GetFeatureReport(buffer[0],buffer.Length);r.CopyTo(buffer,0);return r.Length;}
        public int ReadTimeout(nint handle,byte[] buffer,int timeoutMilliseconds){var r=handles[handle].Read(buffer.Length,timeoutMilliseconds);r.CopyTo(buffer,0);return r.Length;}
        public int SetNonBlocking(nint handle,int value){handles[handle].SetNonBlocking(value!=0);return 0;}
        public string Error(nint handle){Errors++;return "arbitrary native failure";}
        public nint Enumerate(ushort vendorId,ushort productId)=>throw new InvalidOperationException("Direct helpers do not enumerate.");
        public void FreeEnumeration(nint head)=>throw new InvalidOperationException("No enumeration owned.");
        public int? GetReportDescriptor(nint handle,byte[] buffer)=>throw new InvalidOperationException("No descriptor query sourced for this native fixture.");
    }
}