using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Core.Transport;
using NSubstitute;
using Xunit;

namespace HaloBattery.Tests;

public sealed class DjiNativeTests
{
    private static (IDjiUsbDeviceDiscovery Discovery,IDjiWinUsbApi Api,NativeDjiUsbSessionFactory Factory) Rig()
    {
        var discovery=Substitute.For<IDjiUsbDeviceDiscovery>();discovery.Find().Returns(new DjiUsbDevice[]{new("fixture-usb-mi06",0x2ca3,0x4011,6)});var api=Substitute.For<IDjiWinUsbApi>();api.OpenFile("fixture-usb-mi06").Returns((nint)11);api.Initialize((nint)11).Returns((nint)22);api.GetInterface((nint)22).Returns(new DjiUsbInterface(6,0xff,0xf0));api.Pipes((nint)22).Returns(new DjiUsbPipe[]{new(0x86,2,512),new(6,2,512)});return(discovery,api,new NativeDjiUsbSessionFactory(discovery,api));
    }
    [Theory]
    [InlineData(0x1234,0x4011,6)] [InlineData(0x2ca3,0x1020,6)] [InlineData(0x2ca3,0x4011,5)]
    public void DiscoveryForeignIdentityOrWrongMiNeverOpensAnyFile(int vid,int pid,int iface)
    {
        var r=Rig();r.Discovery.Find().Returns(new DjiUsbDevice[]{new("foreign",(ushort)vid,(ushort)pid,iface)});Assert.Throws<IOException>(()=>r.Factory.Open());r.Api.DidNotReceive().OpenFile(Arg.Any<string>());r.Api.DidNotReceive().Initialize(Arg.Any<nint>());
    }
    [Theory]
    [InlineData(5,255,240)] [InlineData(6,3,240)] [InlineData(6,255,0)]
    public void OpenedInterfaceDescriptorMustStillProveSixVendorClassF0AndAlwaysReleasesBothHandles(int number,int cls,int subclass)
    {
        var r=Rig();r.Api.GetInterface((nint)22).Returns(new DjiUsbInterface((byte)number,(byte)cls,(byte)subclass));Assert.Throws<IOException>(()=>r.Factory.Open());r.Api.Received(1).Free((nint)22);r.Api.Received(1).CloseFile((nint)11);r.Api.DidNotReceive().Read(Arg.Any<nint>(),Arg.Any<byte>(),Arg.Any<int>(),Arg.Any<int>());
    }
    [Theory]
    [InlineData(0x84,2)] [InlineData(0x86,3)] [InlineData(6,2)]
    public void BulkInputEndpoint86IsRequiredAndNoOutOrOtherEndpointSubstitutes(int endpoint,int type)
    {
        var r=Rig();r.Api.Pipes((nint)22).Returns(new DjiUsbPipe[]{new((byte)endpoint,(byte)type,512)});Assert.Throws<IOException>(()=>r.Factory.Open());r.Api.Received(1).Free((nint)22);r.Api.Received(1).CloseFile((nint)11);
    }
    [Fact]
    public void PartialInitializeFailureClosesOnlyTheOwnedFileAndDoesNotInventFreeHandle()
    {
        var r=Rig();r.Api.Initialize((nint)11).Returns(_=>throw new IOException("WinUSB unavailable"));Assert.Throws<IOException>(()=>r.Factory.Open());r.Api.Received(1).CloseFile((nint)11);r.Api.DidNotReceive().Free(Arg.Any<nint>());
    }
    [Fact]
    public void NativeSessionReadsOnlySourceBulkInputOnSameHandleAndDisposeIsIdempotent()
    {
        var r=Rig();r.Api.Read((nint)22,0x86,4096,1000).Returns(new byte[]{1,2,3});var session=r.Factory.Open();Assert.Equal(new byte[]{1,2,3},session.Read(0x86,4096,1000));session.Dispose();session.Dispose();r.Api.Received(1).Read((nint)22,0x86,4096,1000);r.Api.Received(1).Free((nint)22);r.Api.Received(1).CloseFile((nint)11);
    }
    [Fact]
    public void ReadFailureDoesNotLeakUsbOrFileAndDisposedSessionCannotUseReleasedHandle()
    {
        var r=Rig();r.Api.Read((nint)22,0x86,4096,1000).Returns(_=>throw new IOException("unplug"));var session=r.Factory.Open();Assert.Throws<IOException>(()=>session.Read(0x86,4096,1000));session.Dispose();Assert.Throws<ObjectDisposedException>(()=>session.Read(0x86,4096,1000));r.Api.Received(1).Free((nint)22);r.Api.Received(1).CloseFile((nint)11);
    }
    [Fact]
    public void InjectedHidAndOpaqueCacheCannotSilentlyActivateRealWinUsbDiscovery()
    {
        var raw=Substitute.For<IHidTransport>();var direct=NativeDjiUsbSessionFactory.FromTransport(raw);var opaque=NativeDjiUsbSessionFactory.FromTransport(new HidEnumerationCache(raw,Substitute.For<IHidPresenceSource>()));foreach(var factory in new[]{direct,opaque}){Assert.False(factory.Available);Assert.Throws<IOException>(()=>factory.Open());}Assert.Empty(raw.ReceivedCalls());
    }
    [Fact]
    public void SuppliedFactoryTransportIsKeptInsteadOfSubstitutingNativeBackend()
    {
        var raw=Substitute.For<IHidTransport,IDjiUsbSessionFactory>();var supplied=(IDjiUsbSessionFactory)raw;Assert.Same(supplied,NativeDjiUsbSessionFactory.FromTransport(raw));Assert.Empty(raw.ReceivedCalls());
    }
    [Theory]
    [InlineData(@"USB\VID_2CA3&PID_4011&MI_06\fixture",true)]
    [InlineData(@"usb\vid_2ca3&pid_4011&mi_06\fixture",true)]
    [InlineData(@"USB\VID_2CA3&PID_40110&MI_06\fixture",false)]
    [InlineData(@"USB\VID_2CA3&PID_4011&MI_060\fixture",false)]
    [InlineData(@"USB\VID_1234&PID_4011&MI_06\fixture",false)]
    public void NativeDiscoveryRequiresExactUsbInstanceTokens(string instance,bool valid)
    {Assert.Equal(valid,DjiWindowsUsbDiscovery.IsTargetInstance(instance));}
    [Theory]
    [InlineData(6,4096,1000)] [InlineData(0x86,64,1000)] [InlineData(0x86,4096,0)]
    public void SessionCannotTurnReadOnlyCapabilityIntoOutEndpointOrDifferentReadRecipe(int endpoint,int length,int timeout)
    {
        var r=Rig();using var session=r.Factory.Open();Assert.Throws<ArgumentException>(()=>session.Read((byte)endpoint,length,timeout));r.Api.DidNotReceive().Read(Arg.Any<nint>(),Arg.Any<byte>(),Arg.Any<int>(),Arg.Any<int>());
    }
    [Fact]
    public void FailedFirstTargetNeverFallsBackToAnotherUsbInterfaceOrReceiver()
    {
        var r=Rig();r.Discovery.Find().Returns(new DjiUsbDevice[]{new("fixture-usb-mi06",0x2ca3,0x4011,6),new("another-target",0x2ca3,0x4011,6)});r.Api.Initialize((nint)11).Returns(_=>throw new IOException("driver unavailable"));Assert.Throws<IOException>(()=>r.Factory.Open());r.Api.DidNotReceive().OpenFile("another-target");r.Api.Received(1).CloseFile((nint)11);
    }}
