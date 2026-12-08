using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Core.Transport;
using NSubstitute;
using Xunit;

namespace HaloBattery.Tests;

public sealed class SonySerialNativePolicyTests
{
    [Theory]
    [InlineData(0x054c,0x0fa8)] [InlineData(0x1234,0x0e53)] [InlineData(0x054c,0xffff)]
    public void DirectNativeAdapterRejectsHeldOrForeignIdentityBeforeCallingOpenDelegate(int vid,int pid)
    {
        var discovery=Substitute.For<ISonyInzonePortDiscovery>();discovery.Ports().Returns(new SonyInzonePort[]{new("COM7",(ushort)vid,(ushort)pid)});int opens=0;var adapter=new SonyInzoneSerialTransport(discovery,(_,_,_,_)=>{opens++;throw new InvalidOperationException("must never open");});Assert.Throws<IOException>(()=>adapter.Open("COM7",115200,200,1000));Assert.Equal(0,opens);
    }
    [Fact]
    public void AdapterFreshlyRechecksIdentityAndForwardsExactSourceOpenConfigForEnabledH9Only()
    {
        var discovery=Substitute.For<ISonyInzonePortDiscovery>();var ports=new SonyInzonePort[]{new("COM7",0x054c,0x0e53)};discovery.Ports().Returns(_=>ports);var port=Substitute.For<ISonyInzoneSerialConnection>();int opens=0;var adapter=new SonyInzoneSerialTransport(discovery,(name,baud,read,write)=>{Assert.Equal("com7",name);Assert.Equal((115200,200,1000),(baud,read,write));opens++;return port;});Assert.Single(adapter.Ports());Assert.Same(port,adapter.Open("com7",115200,200,1000));ports=[new("COM7",0x054c,0x0fa8)];Assert.Throws<IOException>(()=>adapter.Open("COM7",115200,200,1000));Assert.Equal(1,opens);port.Dispose();port.Received(1).Dispose();
    }
    [Theory]
    [InlineData("USB\\VID_054C&PID_0E53\\SERIAL","",0x054c,0x0e53)]
    [InlineData("","USB\\VID_054c&PID_0e53\\SERIAL",0x054c,0x0e53)]
    [InlineData("USB\\VID_1234&PID_5678","USB\\VID_054c&PID_0e53",0x1234,0x5678)]
    [InlineData("USB\\VID_054C1&PID_0E53","",null,null)]
    [InlineData("COM054C0E53","",null,null)]
    public void WindowsMetadataIdentityRequiresCompleteFourHexFieldsAndNeverInfersFromComName(string hardware,string instance,int? vid,int? pid)
    {var got=SonyInzoneWindowsPortDiscovery.ParseIdentity(hardware,instance);Assert.Equal(vid,got.Vid is ushort v?(int?)v:null);Assert.Equal(pid,got.Pid is ushort p?(int?)p:null);}
    [Fact]
    public void UnknownInjectedHidAndOpaqueCacheCannotSilentlyActivateRealComDiscoveryOrOpen()
    {
        var hid=Substitute.For<IHidTransport>();var direct=SonyInzoneSerialTransport.FromTransport(hid);var opaque=SonyInzoneSerialTransport.FromTransport(new HidEnumerationCache(hid,Substitute.For<IHidPresenceSource>()));foreach(var backend in new[]{direct,opaque}){Assert.False(backend.Available);Assert.Empty(backend.Ports());Assert.Throws<IOException>(()=>backend.Open("COM7",115200,200,1000));}Assert.Empty(hid.ReceivedCalls());
    }
    [Fact]
    public async Task DiagnosticPatchedHeldPathCannotBypassActualNativeSerialAdapterGuard()
    {
        var discovery=Substitute.For<ISonyInzonePortDiscovery>();discovery.Ports().Returns(new SonyInzonePort[]{new("COM7",0x054c,0x0fa8)});int opens=0;var native=new SonyInzoneSerialTransport(discovery,(_,_,_,_)=>{opens++;throw new InvalidOperationException();});var t=new KeyboardTransactionsTransport([]);var p=new SonyInzoneProvider(t,serial:native);await Assert.ThrowsAsync<InvalidOperationException>(()=>p.PollDiagnosticAsync());Assert.Equal(0,opens);Assert.Empty(discovery.ReceivedCalls());t.Complete();
    }
}
