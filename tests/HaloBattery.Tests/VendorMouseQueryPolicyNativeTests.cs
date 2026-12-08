using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers.Generic;
using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Core.Transport;
using HaloBattery.Tests.Golden;
using NSubstitute;
using Xunit;
using static HaloBattery.Tests.VendorMouseQueryWire;

namespace HaloBattery.Tests;

public sealed class VendorMouseQueryPolicyNativeTests
{
    [Theory]
    [InlineData(0)] [InlineData(1)] [InlineData(2)] [InlineData(3)]
    public async Task AuthoritativeCfgmgrAbsenceSkipsEveryHidApiAndCapsCall(int family)
    {var raw=Substitute.For<IHidTransport>();var caps=Substitute.For<IGenericHidReportCaps>();var presence=Substitute.For<IHidPresenceSource>();presence.InterfacePaths().Returns(new HashSet<string>{@"\\?\hid#vid_1462&pid_7d97#MYSTIC_LIGHT"});var t=new HidEnumerationCache(raw,presence);IDeviceProvider p=family switch{0=>new WraithProvider(t,caps:caps),1=>new ZowieProvider(t,caps:caps),2=>new MsiProvider(t,caps:caps),_=>new MoondropProvider(t,caps:caps)};Assert.Empty(await p.PollAsync());Assert.Empty(raw.ReceivedCalls());Assert.Empty(caps.ReceivedCalls());Assert.Equal(1,t.AbsentSkips);Assert.Equal(0,t.NativeEnumerations);}

    [Theory]
    [InlineData(0x1462,0x7d97)] [InlineData(0x0db0,0x7d97)] [InlineData(0x1462,0x1fc6)] [InlineData(0x1462,0x9e22)]
    public async Task MsiMysticLightAndForeignMsiVendorNeverOpenWriteOrClaimAnyStatus(int vid,int pid)
    {var a=Msi(pid,page:0xff0d,usage:0xb0) with{VendorId=(ushort)vid,Product="MYSTIC LIGHT"};var t=new VendorMouseQueryTransport([Enum(0x0db0,a)]);t.Caps.Set(a,input:65,output:65);Assert.Empty(await new MsiProvider(t,t.Clock,t.Caps).PollAsync());Assert.Empty(t.Caps.Calls);t.Complete();}

    [Theory]
    [InlineData(0)] [InlineData(1)] [InlineData(2)] [InlineData(3)]
    public async Task ImmediatePostOpenCancellationClosesOwnedHandleBeforeAnyProtocolIo(int family)
    {var a=family switch{0=>Wraith(),1=>Cw(),2=>Msi(),_=>Moon()};var t=new VendorMouseQueryTransport([Open(a),Close()]);t.Caps.Set(a,output:65);using var c=new CancellationTokenSource();t.AfterOpen=c.Cancel;await Assert.ThrowsAnyAsync<OperationCanceledException>(async()=>{if(family==0)await new WraithProvider(t,t.Clock,t.Caps).ProbeAsync([a],c.Token);else if(family==1)await new ZowieProvider(t,t.Clock,t.Caps).ReadCwAsync(a,c.Token);else if(family==2)await new MsiProvider(t,t.Clock,t.Caps).QueryProAsync(a,c.Token);else await new MoondropProvider(t,t.Clock,t.Caps).ReadAsync(a.Path,64,c.Token);});t.Complete();}

    [Theory]
    [InlineData(0,false)] [InlineData(0,true)] [InlineData(1,false)] [InlineData(1,true)] [InlineData(2,false)] [InlineData(2,true)] [InlineData(3,false)] [InlineData(3,true)] [InlineData(4,false)] [InlineData(4,true)]
    public async Task ActualRawNativeNegativeKeepsDistinctSourceIgnoreAndProRefusalPolicies(int family,bool cached)
    {var a=family switch{0=>Wraith(),1=>Cw(),2=>Msi(0x9e22,page:0xff0d,usage:0xb0),3=>Msi(),_=>Moon()};var s=new List<HidReplayStep>{Open(a)};if(family==0){s.Add(Send([9,0x8f],-1));s.Add(Feature([9,0x8f,0,18]));}else if(family==1){s.Add(Write(CwRequest(),-1));s.Add(Read(CwReply()));}else if(family==2){s.Add(Write(MsiRequest(),-1));s.Add(Read(MsiReply()));}else if(family==3)s.Add(Write(ProRequest(),-1));else{s.Add(Write(MoonRequest(),-1));s.Add(Read(MoonBattery()));}s.Add(Close());var script=new MockHidTransport(s);var raw=new RawApi(script);IHidTransport t=new HidApiNative(raw);if(cached)t=new HidEnumerationCache(t,Substitute.For<IHidPresenceSource>());var caps=new VendorMouseQueryCaps();caps.Set(a,input:65,output:65,feature:9);var clock=new VendorMouseQueryClock();if(family==0)Assert.Equal(18,await new WraithProvider(t,clock,caps).ProbeAsync([a]));else if(family==1)Assert.Equal((50,false,3900),await new ZowieProvider(t,clock,caps).ReadCwAsync(a));else if(family==2)Assert.Equal((86,false),await new MsiProvider(t,clock,caps).QueryAsync(a));else if(family==3)Assert.Null(await new MsiProvider(t,clock,caps).QueryProAsync(a));else Assert.Equal((true,(int?)50),await new MoondropProvider(t,clock,caps).ReadAsync(a.Path,64));Assert.Equal(1,raw.Closed);Assert.Equal(0,raw.Errors);script.AssertComplete();}

    [Theory]
    [InlineData(0)] [InlineData(1)] [InlineData(2)] [InlineData(3)]
    public async Task OpaqueInjectedIoExceptionNeverBecomesAnIgnoredNativeNegative(int family)
    {var a=family switch{0=>Wraith(),1=>Cw(),2=>Msi(0x9e22,page:0xff0d,usage:0xb0),_=>Moon()};var send=family==0?Send([9,0x8f]):Write(family==1?CwRequest():family==2?MsiRequest():MoonRequest());var t=new VendorMouseQueryTransport([Open(a),send with{Failure=new IOException("injected")},Close()]);t.Caps.Set(a,input:65,output:65,feature:9);IHidTransport cached=new HidEnumerationCache(t,Substitute.For<IHidPresenceSource>());if(family==0)Assert.Null(await new WraithProvider(cached,t.Clock,t.Caps).ProbeAsync([a]));else if(family==1)Assert.Null(await new ZowieProvider(cached,t.Clock,t.Caps).ReadCwAsync(a));else if(family==2)Assert.Null(await new MsiProvider(cached,t.Clock,t.Caps).QueryAsync(a));else Assert.Null(await new MoondropProvider(cached,t.Clock,t.Caps).ReadAsync(a.Path,64));t.Complete();}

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
}