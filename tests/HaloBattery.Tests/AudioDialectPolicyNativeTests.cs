using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers.Generic;
using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Core.Transport;
using HaloBattery.Tests.Golden;
using NSubstitute;
using Xunit;
using static HaloBattery.Tests.KeyboardTransactionsWire;
using static HaloBattery.Tests.AudioDialectTestWire;

namespace HaloBattery.Tests;

public sealed class AudioDialectPolicyNativeTests
{
    [Theory]
    [InlineData(0)] [InlineData(1)] [InlineData(2)] [InlineData(3)]
    public async Task AbsentTargetVidsAvoidHidCapsSkullSessionsAndForeignComOpen(int family)
    {
        var raw=Substitute.For<IHidTransport>();var caps=Substitute.For<IGenericHidReportCaps>();var sessions=Substitute.For<ISkullcandySessionFactory>();var ports=Substitute.For<ISonyInzoneSerialTransport>();ports.Ports().Returns(new SonyInzonePort[]{new("COMforeign",0x1234,0x0e53),new("COMheld",0x054c,0x0fa8)});var presence=Substitute.For<IHidPresenceSource>();presence.InterfacePaths().Returns(new HashSet<string>{@"\\?\hid#vid_dead&pid_beef#fixture"});var t=new HidEnumerationCache(raw,presence);IDeviceProvider p=family switch{0=>new SonyH9IIProvider(t,caps:caps),1=>new SonyInzoneProvider(t,serial:ports),2=>new PlantronicsProvider(t),_=>new SkullcandyProvider(t,sessions:sessions)};Assert.Empty(await p.PollAsync());Assert.Empty(raw.ReceivedCalls());Assert.Empty(caps.ReceivedCalls());Assert.Empty(sessions.ReceivedCalls());ports.DidNotReceive().Open(Arg.Any<string>(),Arg.Any<int>(),Arg.Any<int>(),Arg.Any<int>());Assert.Equal(0,t.NativeEnumerations);Assert.Equal(1,t.AbsentSkips);
    }
    [Theory]
    [InlineData(0,false)] [InlineData(0,true)] [InlineData(1,false)] [InlineData(1,true)] [InlineData(2,false)] [InlineData(2,true)]
    public async Task RawNativeMinusOneRejectsH9iiButH5AndPlantronicsFollowIgnoredCountSourceRules(int family,bool cached)
    {
        var a=family switch{0=>H9II(),1=>H5(),_=>Poly()};var s=new List<HidReplayStep>{Open(a)};
        if(family==0){s.Add(Read(64,1));s.Add(Write(H9IIRequest(),result:-1));}else if(family==1){s.Add(Write(H5Request(),result:-1));s.Add(Read(64,250,H5Reply()));}else{ s.Add(Write([6,1],result:-1));s.Add(Write(PolyFrame(address:0),result:-1));s.Add(Read(64,1000,PolyReply(address:0)));s.Add(Write(PolyFrame(),result:-1));s.Add(Read(64,1000,PolyReply()));s.Add(Write(PolyFrame(2,10,26),result:-1));s.Add(Read(64,1000,PolyReply(3,10,26)));}s.Add(Close());var script=new MockHidTransport(s);var raw=new RawHid(script);IHidTransport t=new HidApiNative(raw);if(cached)t=new HidEnumerationCache(t,Substitute.For<IHidPresenceSource>());bool? known=cached?true:null;var clock=new KeyboardTransactionsClock();var caps=new KeyboardTransactionsCaps();caps.Set(a,64,64);
        if(family==0)Assert.Null(await new SonyH9IIProvider(t,clock,caps,()=>clock.Milliseconds/1000d).ReadAsync(a.Path,1));else if(family==1)Assert.Equal(((int?)50,(bool?)false),await new SonyInzoneProvider(t,clock,nativeWriteErrorsAsNegative:known).QueryHidAsync(a.Path));else Assert.Equal((70,false),await new PlantronicsProvider(t,clock,known).QueryAsync(a.Path));Assert.Equal(family==2?4:1,raw.Errors);Assert.Equal(1,raw.Closed);script.AssertComplete();
    }
    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task UnprovenInjectedWriteExceptionDoesNotBecomeIgnoredNativeMinusOne(bool plantronics)
    {
        var a=plantronics?Poly():H5();var s=new List<HidReplayStep>{Open(a)};if(plantronics)s.Add(Write([6,1]));s.Add(Write(plantronics?PolyFrame(address:0):H5Request()) with{Failure=new IOException("raw injected output failure")});s.Add(Close());var t=new KeyboardTransactionsTransport(s);IHidTransport cached=new HidEnumerationCache(t,Substitute.For<IHidPresenceSource>());if(plantronics)Assert.Null(await new PlantronicsProvider(cached,t.Clock).QueryAsync(a.Path));else Assert.Null(await new SonyInzoneProvider(cached,t.Clock).QueryHidAsync(a.Path));t.Complete();
    }
    [Fact]
    public async Task NativeSkullAdapterUsesExactSameHandleForBaselineIrqOutputAndFreshIrq()
    {
        var a=Skull();var raw=new SkullRaw([SkullTestWire.Open(a),SkullTestWire.Input(SkullReply(65)),SkullTestWire.Read(),SkullTestWire.Write(),SkullTestWire.Read(SkullReply(65)),SkullTestWire.Close()]);var p=new SkullcandyProvider(new HidApiNative(raw),new KeyboardTransactionsClock());Assert.Equal(65,await p.ReadAsync(a.Path));Assert.Equal(new[]{"open","get","irq","write","irq","close"},raw.Calls);Assert.All(raw.Handles,h=>Assert.Equal(1,h));raw.Complete();
    }
    [Theory]
    [InlineData(-1)] [InlineData(61)]
    public async Task NativeSkullRawNegativeOrShortWriteNeverReadsAnAvailablePostqueryReport(int count)
    {
        var a=Skull();var raw=new SkullRaw([SkullTestWire.Open(a),SkullTestWire.Input(SkullReply(65)),SkullTestWire.Read(),SkullTestWire.Write(count),SkullTestWire.Close()]);Assert.Null(await new SkullcandyProvider(new HidApiNative(raw),new KeyboardTransactionsClock()).ReadAsync(a.Path));Assert.Equal(new[]{"open","get","irq","write","close"},raw.Calls);raw.Complete();
    }
    private sealed class RawHid(MockHidTransport script):IHidApi
    {
        private IHidDevice? device;public int Closed,Errors;
        public nint OpenPath(byte[] path){Assert.Equal(0,path[^1]);device=script.OpenPath(path[..^1]);return 1;}
        public void Close(nint handle){Closed++;device!.Dispose();}
        public int Write(nint handle,byte[] report)=>device!.Write(report);
        public int ReadTimeout(nint handle,byte[] buffer,int timeoutMilliseconds){var r=device!.Read(buffer.Length,timeoutMilliseconds);r.CopyTo(buffer,0);return r.Length;}
        public string Error(nint handle){Errors++;return "arbitrary native failure";}
        public int SendFeatureReport(nint handle,byte[] report)=>throw new InvalidOperationException("No feature send sourced.");
        public int GetFeatureReport(nint handle,byte[] buffer)=>throw new InvalidOperationException("No feature GET sourced.");
        public nint Enumerate(ushort vendorId,ushort productId)=>throw new InvalidOperationException("No query enumeration.");
        public void FreeEnumeration(nint head)=>throw new InvalidOperationException("No enumeration owned.");
        public int SetNonBlocking(nint handle,int value)=>throw new InvalidOperationException("No mode switch sourced.");
        public int? GetReportDescriptor(nint handle,byte[] buffer)=>throw new InvalidOperationException("No descriptor query sourced.");
    }
    private sealed class SkullRaw(IEnumerable<SkullTestStep> script):IHidApi,IHyperXInputReportApi
    {
        private readonly Queue<SkullTestStep> steps=new(script);public List<string> Calls=[];public List<nint> Handles=[];
        private SkullTestStep Take(SkullTestOp op,string call,nint handle){Assert.NotEmpty(steps);var s=steps.Dequeue();Assert.Equal(op,s.Operation);Calls.Add(call);Handles.Add(handle);return s;}
        public nint OpenPath(byte[] path){var s=Take(SkullTestOp.Open,"open",1);Assert.Equal(0,path[^1]);Assert.Equal(s.Request,path[..^1]);return 1;}
        public void Close(nint handle)=>Take(SkullTestOp.Close,"close",handle);
        public int Write(nint handle,byte[] report){var s=Take(SkullTestOp.Write,"write",handle);Assert.Equal(s.Request,report);return s.Result;}
        public int GetInputReport(nint handle,byte[] buffer){Assert.Equal(7,buffer[0]);Assert.Equal(62,buffer.Length);var s=Take(SkullTestOp.Input,"get",handle);s.Response.CopyTo(buffer,0);return s.Response.Length;}
        public int ReadTimeout(nint handle,byte[] buffer,int timeoutMilliseconds){Assert.Equal(62,buffer.Length);Assert.Equal(1,timeoutMilliseconds);var s=Take(SkullTestOp.Read,"irq",handle);s.Response.CopyTo(buffer,0);return s.Response.Length;}
        public void Complete()=>Assert.Empty(steps);
        public string Error(nint handle)=>throw new InvalidOperationException("No native error expected.");
        public int SendFeatureReport(nint handle,byte[] report)=>throw new InvalidOperationException("Feature substitute forbidden.");
        public int GetFeatureReport(nint handle,byte[] report)=>throw new InvalidOperationException("Feature substitute forbidden.");
        public nint Enumerate(ushort vendorId,ushort productId)=>throw new InvalidOperationException("No query enumeration.");
        public void FreeEnumeration(nint head)=>throw new InvalidOperationException("No enumeration owned.");
        public int SetNonBlocking(nint handle,int value)=>throw new InvalidOperationException("No mode switch sourced.");
        public int? GetReportDescriptor(nint handle,byte[] buffer)=>throw new InvalidOperationException("No descriptor query sourced.");
    }
}
