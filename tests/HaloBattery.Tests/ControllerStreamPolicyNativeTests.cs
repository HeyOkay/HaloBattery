using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Core.Transport;
using NSubstitute;
using Xunit;
using static HaloBattery.Tests.ControllerStreamWire;

namespace HaloBattery.Tests;

public sealed class ControllerStreamPolicyNativeTests
{
    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task ShieldNativeNegativeOrInjectedIoBothAbortAndReleaseWithoutFurtherInput(bool native)
    {
        if(native){var raw=Substitute.For<IHidApi>();raw.OpenPath(Arg.Any<byte[]>()).Returns((nint)7);raw.Write((nint)7,Arg.Any<byte[]>()).Returns(-1);raw.Error((nint)7).Returns("native refusal");Assert.Null(await new ShieldProvider(new HidApiNative(raw),monotonicSeconds:()=>0).ReadAsync(Shield().Path));raw.Received(1).Close((nint)7);raw.DidNotReceive().ReadTimeout(Arg.Any<nint>(),Arg.Any<byte[]>(),Arg.Any<int>());Assert.Single(raw.ReceivedCalls(),c=>c.GetMethodInfo().Name=="Write");}
        else{var d=Shield();var t=new KeyboardTransactionsTransport([KeyboardTransactionsWire.Open(d),KeyboardTransactionsWire.Write(ShieldRequest(7)) with{Failure=new IOException("raw injected output failure")},KeyboardTransactionsWire.Close()]);Assert.Null(await new ShieldProvider(t,monotonicSeconds:()=>0).ReadAsync(d.Path));t.Complete();}
    }
    [Fact]
    public async Task SteamActualNativeNonblockingFailureClosesWithoutAnyReadOrWrite()
    {
        var raw=Substitute.For<IHidApi>();raw.OpenPath(Arg.Any<byte[]>()).Returns((nint)11);raw.SetNonBlocking((nint)11,1).Returns(-1);raw.Error((nint)11).Returns("nonblocking unavailable");var p=new SteamProvider(new HidApiNative(raw),monotonicSeconds:()=>0);var observed=await p.ListenAsync([Steam().Path]);Assert.Null(Assert.Single(observed).Value.Battery);raw.Received(1).Close((nint)11);raw.DidNotReceive().ReadTimeout(Arg.Any<nint>(),Arg.Any<byte[]>(),Arg.Any<int>());raw.DidNotReceive().Write(Arg.Any<nint>(),Arg.Any<byte[]>());
    }
    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task AbsentTargetVidInCfgmgr32SkipsAllHidApiWithoutMetadataOrOpen(bool steam)
    {
        var raw=Substitute.For<IHidTransport>();var presence=Substitute.For<IHidPresenceSource>();presence.InterfacePaths().Returns(new HashSet<string>{@"\\?\hid#vid_dead&pid_beef#fixture"});var t=new HidEnumerationCache(raw,presence);IDeviceProvider p=steam?new SteamProvider(t):new ShieldProvider(t);Assert.Empty(await p.PollAsync());Assert.Empty(raw.ReceivedCalls());Assert.Equal(0,t.NativeEnumerations);Assert.Equal(1,t.AbsentSkips);
    }
    [Fact]
    public async Task NativePassiveSteamBatteryUsesRead64TimeoutZeroAndNeverTouchesFeaturesOrOutput()
    {
        var raw=Substitute.For<IHidApi>();raw.OpenPath(Arg.Any<byte[]>()).Returns((nint)12);raw.SetNonBlocking((nint)12,1).Returns(0);raw.ReadTimeout((nint)12,Arg.Any<byte[]>(),0).Returns(c=>{var b=c.ArgAt<byte[]>(1);Assert.Equal(64,b.Length);SteamBattery(4,100).CopyTo(b,0);return 15;});var p=new SteamProvider(new HidApiNative(raw),monotonicSeconds:()=>0);var observed=await p.ListenAsync([Steam().Path]);Assert.Equal((100,true),Assert.Single(observed).Value.Battery);raw.Received(1).Close((nint)12);raw.Received(1).ReadTimeout((nint)12,Arg.Any<byte[]>(),0);raw.DidNotReceive().Write(Arg.Any<nint>(),Arg.Any<byte[]>());raw.DidNotReceive().SendFeatureReport(Arg.Any<nint>(),Arg.Any<byte[]>());raw.DidNotReceive().GetFeatureReport(Arg.Any<nint>(),Arg.Any<byte[]>());
    }
}
