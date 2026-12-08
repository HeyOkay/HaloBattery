using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers.Generic;
using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Core.Transport;
using HaloBattery.Tests.Golden;
using NSubstitute;
using Xunit;
using static HaloBattery.Tests.AuroraMouseWire;

namespace HaloBattery.Tests;

public sealed class AuroraMousePolicyNativeTests
{
    [Theory]
    [InlineData(0)] [InlineData(1)] [InlineData(2)] [InlineData(3)] [InlineData(4)]
    public async Task AuthoritativeCfgmgrVidAbsenceAvoidsEveryHidApiAndCapsCall(int family)
    {var raw=Substitute.For<IHidTransport>();var caps=Substitute.For<IGenericHidReportCaps>();var presence=Substitute.For<IHidPresenceSource>();presence.InterfacePaths().Returns(new HashSet<string>{@"\\?\hid#vid_dead&pid_beef#fixture"});var t=new HidEnumerationCache(raw,presence);IDeviceProvider p=family switch{0=>new LamzuProvider(t),1=>new LamzuAtlantisProvider(t,caps:caps),2=>new LamzuSwProvider(t,caps:caps),3=>new IoAuroraProvider(t,caps:caps),_=>new GloriousProvider(t,caps:caps)};Assert.Empty(await p.PollAsync());Assert.Empty(raw.ReceivedCalls());Assert.Empty(caps.ReceivedCalls());Assert.Equal(0,t.NativeEnumerations);Assert.Equal(family==2?0:1,t.AbsentSkips);}

    [Theory]
    [InlineData(null)] [InlineData("1")] [InlineData("true")] [InlineData("all")]
    public async Task OrdinaryPollUsedByProbeStaysHeldRegardlessOfExperimentalEnvironment(string? enabled)
    {string[] names=["HALO_PROBE","HALOBATTERY_EXPERIMENTAL_HID","HALOBATTERY_EXPERIMENTAL","HALOBATTERY_LAMZU_TACHI_EXPERIMENTAL"];var saved=names.Select(Environment.GetEnvironmentVariable).ToArray();try{foreach(var name in names)Environment.SetEnvironmentVariable(name,enabled);var t=new AuroraMouseTransport([]);var p=new LamzuSwProvider(t,t.Clock,t.Caps);Assert.Empty(await p.PollAsync());Assert.Empty(await p.PollAsync());Assert.Empty(LamzuSwProvider.EnabledPids);Assert.Contains(p.Diagnostics,line=>line.Contains("release hold",StringComparison.Ordinal));Assert.Empty(t.Caps.Calls);t.Complete();}finally{for(int i=0;i<names.Length;i++)Environment.SetEnvironmentVariable(names[i],saved[i]);}}

    [Theory]
    [InlineData(0)] [InlineData(1)] [InlineData(2)] [InlineData(3)] [InlineData(4)]
    public async Task CancellationImmediatelyAfterAcquiringHandleClosesBeforeAnyDeviceIo(int family)
    {var a=family switch{0=>Maya(),1=>Thorn(),2=>Tachi(),3=>Aurora(),_=>Glorious()};var s=new List<HidReplayStep>();if(family==2)s.Add(Enum(0x37b0,a));s.Add(Open(a));s.Add(Close());var t=new AuroraMouseTransport(s);using var c=new CancellationTokenSource();t.AfterOpen=c.Cancel;await Assert.ThrowsAnyAsync<OperationCanceledException>(async()=>{if(family==0)await new LamzuProvider(t,t.Clock).ReadAsync(a.Path,c.Token);else if(family==1)await new LamzuAtlantisProvider(t,t.Clock,t.Caps).QueryAsync(a.Path,c.Token);else if(family==2)await new LamzuSwProvider(t,t.Clock,t.Caps).ProbeExperimentalAsync(true,c.Token);else if(family==3)await new IoAuroraProvider(t,t.Clock,t.Caps).QueryAsync(a.Path,c.Token);else await new GloriousProvider(t,t.Clock,t.Caps).AskAsync(a.Path,65,c.Token);});t.Complete();}

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task MayaNativeNegativeFeatureIsIgnoredThroughTheActualNativeBackend(bool cached)
    {var a=Maya();var script=new MockHidTransport([Open(a),Send(result:-1),Feature(AuroraReply(73)),Close()]);var raw=new RawApi(script);IHidTransport t=new HidApiNative(raw);if(cached)t=new HidEnumerationCache(t,Substitute.For<IHidPresenceSource>());Assert.Equal((73,false),await new LamzuProvider(t,new AuroraMouseClock()).ReadAsync(a.Path));Assert.Equal(1,raw.Closed);Assert.Equal(0,raw.Errors);script.AssertComplete();}

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task ThornNativeNegativeOutputIsIgnoredThroughActualNativeOrCachedBackend(bool cached)
    {var a=Thorn();var script=new MockHidTransport([Open(a),Read(timeout:30),Write(-1),Read(CompxReply(73)),Close()]);var raw=new RawApi(script);IHidTransport t=new HidApiNative(raw);if(cached)t=new HidEnumerationCache(t,Substitute.For<IHidPresenceSource>());var r=await new LamzuAtlantisProvider(t,new AuroraMouseClock(),new AuroraMouseCaps()).QueryAsync(a.Path);Assert.Equal((73,false),r?.Power);Assert.Equal(1,raw.Closed);Assert.Equal(0,raw.Errors);script.AssertComplete();}

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task RawInjectedExceptionIsNeverReclassifiedAsNativeNegativeForMayaOrThorn(bool thorn)
    {var a=thorn?Thorn():Maya();var s=new List<HidReplayStep>{Open(a)};if(thorn){s.Add(Read(timeout:30));s.Add(Write() with{Failure=new IOException("injected")});}else s.Add(Send() with{Failure=new IOException("injected")});s.Add(Close());var t=new AuroraMouseTransport(s);IHidTransport cached=new HidEnumerationCache(t,Substitute.For<IHidPresenceSource>());if(thorn)Assert.Null(await new LamzuAtlantisProvider(cached,t.Clock,t.Caps).QueryAsync(a.Path));else Assert.Null(await new LamzuProvider(cached,t.Clock).ReadAsync(a.Path));t.Complete();}

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task GloriousNativeNegativeIsIncompleteWithoutClaimingAnotherAppRefusal(bool cached)
    {var a=Glorious();var script=new MockHidTransport([Open(a),Send(result:-1),Close()]);var raw=new RawApi(script);IHidTransport t=new HidApiNative(raw);if(cached)t=new HidEnumerationCache(t,Substitute.For<IHidPresenceSource>());var p=new GloriousProvider(t,new AuroraMouseClock(),new AuroraMouseCaps());Assert.Null(await p.AskAsync(a.Path,65));Assert.Empty(p.SnapshotState().Refused);Assert.Equal(1,raw.Closed);script.AssertComplete();}

    private sealed class RawApi(MockHidTransport script):IHidApi
    {
        private readonly Dictionary<nint,IHidDevice> handles=[];private int sequence;public int Closed,Errors;
        public nint OpenPath(byte[] path){Assert.Equal(0,path[^1]);nint h=++sequence;handles[h]=script.OpenPath(path[..^1]);return h;}
        public void Close(nint handle){Closed++;handles[handle].Dispose();handles.Remove(handle);}
        public int SendFeatureReport(nint handle,byte[] request)=>handles[handle].SendFeatureReport(request);
        public int Write(nint handle,byte[] request)=>handles[handle].Write(request);
        public int GetFeatureReport(nint handle,byte[] buffer){var r=handles[handle].GetFeatureReport(buffer[0],buffer.Length);r.CopyTo(buffer,0);return r.Length;}
        public int ReadTimeout(nint handle,byte[] buffer,int timeoutMilliseconds){var r=handles[handle].Read(buffer.Length,timeoutMilliseconds);r.CopyTo(buffer,0);return r.Length;}
        public string Error(nint handle){Errors++;return "arbitrary native failure";}
        public nint Enumerate(ushort vendorId,ushort productId)=>throw new InvalidOperationException("Direct helpers do not enumerate.");
        public void FreeEnumeration(nint head)=>throw new InvalidOperationException("No enumeration owned.");
        public int SetNonBlocking(nint handle,int nonBlocking)=>throw new InvalidOperationException("No mode switch sourced.");
        public int? GetReportDescriptor(nint handle,byte[] buffer)=>throw new InvalidOperationException("No descriptor query sourced.");
    }
}