using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers.Generic;
using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Core.Transport;
using HaloBattery.Tests.Golden;
using NSubstitute;
using Xunit;
using static HaloBattery.Tests.MouseActivityWire;

namespace HaloBattery.Tests;

public sealed class MouseActivityPolicyNativeTests
{
    [Theory]
    [InlineData(0)] [InlineData(1)] [InlineData(2)]
    public async Task AuthoritativeCfgmgrAbsenceAvoidsEveryHidApiAndReportCapsCall(int family)
    {var raw=Substitute.For<IHidTransport>();var caps=Substitute.For<IGenericHidReportCaps>();var presence=Substitute.For<IHidPresenceSource>();presence.InterfacePaths().Returns(new HashSet<string>{@"\\?\hid#vid_dead&pid_beef#fixture"});var t=new HidEnumerationCache(raw,presence);IDeviceProvider p=family switch{0=>new AtkNearlinkProvider(t,caps:caps),1=>new AkkoS9Provider(t),_=>new DarmosharkProvider(t)};Assert.Empty(await p.PollAsync());Assert.Empty(raw.ReceivedCalls());Assert.Empty(caps.ReceivedCalls());Assert.Equal(1,t.AbsentSkips);Assert.Equal(0,t.NativeEnumerations);}

    [Theory]
    [InlineData(0)] [InlineData(1)] [InlineData(2)]
    public async Task ImmediatePostOpenCancellationClosesOwnedHandleBeforeAnyProtocolIo(int family)
    {var a=family switch{0=>Nearlink(),1=>Akko(),_=>Darmoshark()};var t=new MouseActivityTransport([Open(a),Close()]);using var c=new CancellationTokenSource();t.AfterOpen=c.Cancel;await Assert.ThrowsAnyAsync<OperationCanceledException>(async()=>{if(family==0)await new AtkNearlinkProvider(t,t.Clock,t.Caps).QueryAsync(a.Path,5,c.Token);else if(family==1)await new AkkoS9Provider(t,t.Clock).ProbeAsync(a.Path,c.Token);else await new DarmosharkProvider(t,t.Clock).ReadAsync(a,c.Token);});t.Complete();}

    [Theory]
    [InlineData(0,false,-1,true)] [InlineData(0,true,-1,true)] [InlineData(0,false,0,true)] [InlineData(0,true,0,true)]
    [InlineData(1,false,-1,false)] [InlineData(1,true,-1,false)] [InlineData(1,false,0,true)] [InlineData(1,true,0,true)]
    [InlineData(2,false,-1,false)] [InlineData(2,true,-1,false)] [InlineData(2,false,0,true)] [InlineData(2,true,0,true)]
    public async Task ActualRawNativeNegativeAndZeroKeepEachSourcesDistinctPolicy(int family,bool cached,int count,bool accepted)
    {var a=family switch{0=>Nearlink(),1=>Akko(),_=>Darmoshark()};var s=new List<HidReplayStep>{Open(a)};if(family==0){s.Add(Read(timeout:30));s.Add(Write(NearRequest(),count));s.Add(Read(NearReply()));}else if(family==1){s.Add(Write(AkkoRequest(0x10),count));if(accepted){s.Add(Read(AkkoReply(0x10),400));s.Add(Write(AkkoRequest(0x12),count));s.Add(Read(AkkoReply(0x12,55),400));}else s.Add(Write(AkkoRequest(0x10),count));}else{s.Add(Write(DarmQuery(),count));if(accepted)s.Add(Read(DarmReply(),500));}s.Add(Close());var script=new MockHidTransport(s);var raw=new RawApi(script);IHidTransport t=new HidApiNative(raw);if(cached)t=new HidEnumerationCache(t,Substitute.For<IHidPresenceSource>());if(family==0)Assert.Equal(NearReply(),await new AtkNearlinkProvider(t,new MouseActivityClock(),new MouseActivityCaps()).QueryAsync(a.Path,5));else if(family==1){var got=await new AkkoS9Provider(t,new MouseActivityClock()).ProbeAsync(a.Path);if(accepted)Assert.Equal(("online",(int?)55),got);else Assert.Null(got);}else Assert.Equal(accepted?(int?)67:null,await new DarmosharkProvider(t,new MouseActivityClock()).ReadAsync(a));Assert.Equal(1,raw.Closed);Assert.Equal(0,raw.Errors);script.AssertComplete();}

    [Theory]
    [InlineData(0)] [InlineData(1)] [InlineData(2)]
    public async Task InjectedIOExceptionKeepsSourceAbortOrRetryAndNeverTurnsIntoIgnoredNativeNegative(int family)
    {var a=family switch{0=>Nearlink(),1=>Akko(),_=>Darmoshark()};var s=new List<HidReplayStep>{Open(a)};if(family==0){s.Add(Read(timeout:30));s.Add(Write(NearRequest()) with{Failure=new IOException("injected")});}else if(family==1){s.Add(Write(AkkoRequest(0x10)) with{Failure=new IOException("injected")});s.Add(Write(AkkoRequest(0x10)) with{Failure=new IOException("injected")});}else s.Add(Write(DarmQuery()) with{Failure=new IOException("injected")});s.Add(Close());var t=new MouseActivityTransport(s);IHidTransport cached=new HidEnumerationCache(t,Substitute.For<IHidPresenceSource>());if(family==0)Assert.Null(await new AtkNearlinkProvider(cached,t.Clock,t.Caps).QueryAsync(a.Path,5));else if(family==1)Assert.Null(await new AkkoS9Provider(cached,t.Clock).ProbeAsync(a.Path));else Assert.Null(await new DarmosharkProvider(cached,t.Clock).ReadAsync(a));t.Complete();}

    [Theory]
    [InlineData(0)] [InlineData(1)] [InlineData(2)]
    public async Task PreCanceledPollDoesNotEnumerateOpenOrRead(int family)
    {var t=new MouseActivityTransport([]);using var c=new CancellationTokenSource();c.Cancel();IDeviceProvider p=family switch{0=>new AtkNearlinkProvider(t,t.Clock,t.Caps),1=>new AkkoS9Provider(t,t.Clock),_=>new DarmosharkProvider(t,t.Clock)};await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>p.PollAsync(c.Token));Assert.Empty(t.Caps.Calls);t.Complete();}

    private sealed class RawApi(MockHidTransport script):IHidApi
    {
        private readonly Dictionary<nint,IHidDevice> handles=[];private int sequence;public int Closed,Errors;
        public nint OpenPath(byte[] path){Assert.Equal(0,path[^1]);nint h=++sequence;handles[h]=script.OpenPath(path[..^1]);return h;}
        public void Close(nint handle){Closed++;handles[handle].Dispose();handles.Remove(handle);}
        public int Write(nint handle,byte[] request)=>handles[handle].Write(request);
        public int ReadTimeout(nint handle,byte[] buffer,int timeoutMilliseconds){var r=handles[handle].Read(buffer.Length,timeoutMilliseconds);r.CopyTo(buffer,0);return r.Length;}
        public string Error(nint handle){Errors++;return "arbitrary native failure";}
        public nint Enumerate(ushort vendorId,ushort productId)=>throw new InvalidOperationException("Direct helpers do not enumerate.");
        public void FreeEnumeration(nint head)=>throw new InvalidOperationException("No enumeration owned.");
        public int SendFeatureReport(nint handle,byte[] request)=>throw new InvalidOperationException("No feature send sourced.");
        public int GetFeatureReport(nint handle,byte[] buffer)=>throw new InvalidOperationException("No feature GET sourced.");
        public int SetNonBlocking(nint handle,int nonBlocking)=>throw new InvalidOperationException("No mode switch sourced.");
        public int? GetReportDescriptor(nint handle,byte[] buffer)=>throw new InvalidOperationException("No descriptor query sourced.");
    }
}