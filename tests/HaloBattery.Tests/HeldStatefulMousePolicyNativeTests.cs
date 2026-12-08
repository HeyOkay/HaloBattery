using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers.Generic;
using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Core.Transport;
using HaloBattery.Tests.Golden;
using NSubstitute;
using Xunit;
using static HaloBattery.Tests.HeldStatefulMouseWire;
using P=HaloBattery.Core.Providers.Vendors.Endgame4kProtocol;

namespace HaloBattery.Tests;

public sealed class HeldStatefulMousePolicyNativeTests
{
    [Theory]
    [InlineData(0)] [InlineData(1)] [InlineData(2)]
    public async Task AuthoritativeCfgmgrAbsenceAvoidsEveryHidApiAndCapsCall(int family)
    {var raw=Substitute.For<IHidTransport>();var caps=Substitute.For<IGenericHidReportCaps>();var presence=Substitute.For<IHidPresenceSource>();presence.InterfacePaths().Returns(new HashSet<string>{@"\\?\hid#vid_dead&pid_beef#fixture"});var t=new HidEnumerationCache(raw,presence);IDeviceProvider p=family switch{0=>new Endgame4kProvider(t),1=>new EndgameWeProvider(t),_=>new FinalmouseProvider(t)};Assert.Empty(await p.PollAsync());Assert.Empty(raw.ReceivedCalls());Assert.Empty(caps.ReceivedCalls());Assert.Equal(0,t.NativeEnumerations);Assert.Equal(family==0?0:1,t.AbsentSkips);}

    [Theory]
    [InlineData(null)] [InlineData("1")] [InlineData("true")] [InlineData("all")]
    public async Task OrdinaryPollUsedByProbeRemainsHeldRegardlessOfExperimentalEnvironment(string? enabled)
    {string[] names=["HALO_PROBE","HALOBATTERY_EXPERIMENTAL_HID","HALOBATTERY_ENDGAME_4K_EXPERIMENTAL"];var saved=names.Select(Environment.GetEnvironmentVariable).ToArray();try{foreach(string name in names)Environment.SetEnvironmentVariable(name,enabled);var t=new HeldStatefulMouseTransport([]);var p=new Endgame4kProvider(t,t.Clock,()=>0);Assert.Empty(await p.PollAsync());Assert.Empty(await p.PollAsync());Assert.Empty(Endgame4kProvider.EnabledPids);Assert.Contains(p.Diagnostics,line=>line.Contains("release hold",StringComparison.Ordinal));t.Complete();}finally{for(int i=0;i<names.Length;i++)Environment.SetEnvironmentVariable(names[i],saved[i]);}}

    [Theory]
    [InlineData(0)] [InlineData(1)] [InlineData(2)]
    public async Task ImmediatePostOpenCancellationClosesAcquiredHandleBeforeAnyProtocolIo(int family)
    {var a=family switch{0=>FourK(),1=>We("receiver&col02",true),_=>Ulx()};var steps=new List<HidReplayStep>();if(family==0)steps.Add(Enum(0x3367,a));if(family==1)steps.Add(Enum(0x3367,We(),a));steps.Add(Open(a,family==1?"r":"a"));steps.Add(Close(family==1?"r":"a"));var t=new HeldStatefulMouseTransport(steps);using var c=new CancellationTokenSource();t.AfterOpen=c.Cancel;await Assert.ThrowsAnyAsync<OperationCanceledException>(async()=>{if(family==0)await new Endgame4kProvider(t,t.Clock,()=>0).ProbeExperimentalAsync("receiver",true,c.Token);else if(family==1)await new EndgameWeProvider(t,t.Clock,()=>0).PollAsync(c.Token);else await new FinalmouseProvider(t,t.Clock).ReadAsync(a.Path,c.Token);});t.Complete();}

    [Fact]
    public async Task ActualRawNativeA1NegativeIsAProtocolShortWriteRatherThanAnInventedRead()
    {var a=FourK();var script=new MockHidTransport([Open(a),Send(A1Request(14),-1),Close()]);var raw=new RawApi(script);var transport=new HidApiNative(raw);using(var session=NativeHyperXSessionFactory.FromTransport(transport).Open(a.Path)){var reader=new P.Reader(session,new HeldStatefulMouseClock(),()=>0);await Assert.ThrowsAsync<P.ProtocolError>(()=>reader.ExchangeAsync(14));Assert.Equal(0,reader.SnapshotState().ReplyCount);}Assert.Equal(1,raw.Closed);Assert.Equal(0,raw.Errors);script.AssertComplete();}

    [Fact]
    public async Task ActualRawNativeWeNegativeRefusesBeforeInputAndCallerClosesBothBorrowedHandles()
    {var c=We();var r=We("receiver&col02",true);var script=new MockHidTransport([Open(r,"r"),Open(c,"c"),Send(WeRequest(4),-1,"c"),Close("c"),Close("r")]);var raw=new RawApi(script);var transport=new HidApiNative(raw);using(var reader=NativeHyperXSessionFactory.FromTransport(transport).Open(r.Path)){using(var sender=NativeHyperXSessionFactory.FromTransport(transport).Open(c.Path))Assert.Null(await new EndgameWeProvider(transport,new HeldStatefulMouseClock(),()=>0).QueryAsync(sender,reader,4));}Assert.Equal(2,raw.Closed);Assert.Equal(0,raw.Errors);script.AssertComplete();}

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task FinalmouseActualRawNegativeWritesRemainIgnoredThroughNativeAndCacheWrappedBackend(bool cached)
    {var a=Ulx();var script=new MockHidTransport([Open(a),Write(UlxRequest(36),-1),Read(UlxFrame(36,1)),Write(UlxRequest(38),-1),Read(UlxFrame(38,75,0,0x10)),Write(UlxRequest(37),-1),Read(UlxFrame(37,1)),Close()]);var raw=new RawApi(script);IHidTransport transport=new HidApiNative(raw);if(cached)transport=new HidEnumerationCache(transport,Substitute.For<IHidPresenceSource>());Assert.Equal(((int?)75,true,(bool?)true),await new FinalmouseProvider(transport,new HeldStatefulMouseClock()).ReadAsync(a.Path));Assert.Equal(1,raw.Closed);Assert.Equal(0,raw.Errors);script.AssertComplete();}

    [Fact]
    public async Task FinalmouseInjectedLinkWriteErrorStillUsesSourceBatteryFlowRatherThanPretendingNativeNegative()
    {var a=Ulx();var s=new List<HidReplayStep>{Open(a),Write(UlxRequest(36)) with{Failure=new IOException("injected")}};UlxAsk(s,38,[75,0,0x10]);UlxAsk(s,37,[0]);s.Add(Close());var t=new HeldStatefulMouseTransport(s);IHidTransport cached=new HidEnumerationCache(t,Substitute.For<IHidPresenceSource>());Assert.Equal(((int?)75,false,(bool?)true),await new FinalmouseProvider(cached,t.Clock).ReadAsync(a.Path));t.Complete();}

    private sealed class RawApi(MockHidTransport script):IHidApi
    {
        private readonly Dictionary<nint,IHidDevice> handles=[];private int sequence;public int Closed,Errors;
        public nint OpenPath(byte[] path){Assert.Equal(0,path[^1]);nint h=++sequence;handles[h]=script.OpenPath(path[..^1]);return h;}
        public void Close(nint handle){Closed++;handles[handle].Dispose();handles.Remove(handle);}
        public int Write(nint handle,byte[] request)=>handles[handle].Write(request);
        public int SendFeatureReport(nint handle,byte[] request)=>handles[handle].SendFeatureReport(request);
        public int GetFeatureReport(nint handle,byte[] buffer){var r=handles[handle].GetFeatureReport(buffer[0],buffer.Length);r.CopyTo(buffer,0);return r.Length;}
        public int ReadTimeout(nint handle,byte[] buffer,int timeoutMilliseconds){var r=handles[handle].Read(buffer.Length,timeoutMilliseconds);r.CopyTo(buffer,0);return r.Length;}
        public string Error(nint handle){Errors++;return "arbitrary native failure";}
        public nint Enumerate(ushort vendorId,ushort productId)=>throw new InvalidOperationException("Direct helpers do not enumerate.");
        public void FreeEnumeration(nint head)=>throw new InvalidOperationException("No enumeration owned.");
        public int SetNonBlocking(nint handle,int nonBlocking)=>throw new InvalidOperationException("No mode switch sourced.");
        public int? GetReportDescriptor(nint handle,byte[] buffer)=>throw new InvalidOperationException("No descriptor query sourced.");
    }
    [Theory]
    [InlineData(0)] [InlineData(1)] [InlineData(2)]
    public async Task ForeignVendorWithKnownPidCannotReachOpenOrClaimAReading(int family)
    {if(family==0){var a=FourK() with{VendorId=0xdead};var t=new HeldStatefulMouseTransport([Enum(0x3367,a)]);Assert.Null(await new Endgame4kProvider(t,t.Clock,()=>0).ProbeExperimentalAsync("receiver",true));t.Complete();}else if(family==1){var c=We() with{VendorId=0xdead};var r=We("receiver&col02",true) with{VendorId=0xdead};var t=new HeldStatefulMouseTransport([Enum(0x3367,c,r)]);Assert.Empty(await new EndgameWeProvider(t,t.Clock,()=>0).PollAsync());t.Complete();}else{var a=Ulx() with{VendorId=0xdead};var t=new HeldStatefulMouseTransport([Enum(0x361d,a)]);Assert.Empty(await new FinalmouseProvider(t,t.Clock).PollAsync());t.Complete();}}
}