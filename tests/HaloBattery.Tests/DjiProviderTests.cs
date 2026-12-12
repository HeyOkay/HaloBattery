using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Core.Transport;
using NSubstitute;
using Xunit;
using static HaloBattery.Tests.ControllerStreamWire;

namespace HaloBattery.Tests;

public sealed class DjiProviderTests
{
    private static IDjiUsbSessionFactory AvailableFactory(){var f=Substitute.For<IDjiUsbSessionFactory>();f.Available.Returns(true);return f;}
    [Theory]
    [InlineData(0,null)] [InlineData(1,100)] [InlineData(2,90)] [InlineData(3,75)] [InlineData(4,60)] [InlineData(5,35)] [InlineData(6,15)] [InlineData(7,5)]
    public async Task CachedGaugeMappingIsCoarseAndChargingBelongsToEachTransmitter(int gauge,int? percent)
    {
        var clock=new KeyboardTransactionsClock();var cache=new DjiReceiverCache(clock);cache.Absorb(DjiIdentity());cache.Absorb(DjiTests.WithGauge(gauge,true));var transport=Substitute.For<IHidTransport>();var factory=AvailableFactory();await using var p=new DjiProvider(transport,clock,factory,start:false,cache:cache);var got=await p.PollAsync();Assert.Equal(2,got.Count);var tx=Assert.Single(got,s=>s.Key=="dji:B3MTP6J014889X");Assert.Equal(percent,tx.Level);Assert.True(tx.Charging);Assert.Equal("DJI Mic Mini 2 TX1",tx.Name);Assert.Equal(percent is null?"":$"about {percent}% (gauge {gauge} of 7)",tx.Approx);Assert.Equal("microphone",tx.Kind);Assert.False(Assert.Single(got,s=>s.Key=="dji:B3MTP6J014R7XH").Charging);factory.DidNotReceive().Open();Assert.Empty(transport.ReceivedCalls());
    }
    [Theory]
    [InlineData(8000,false)] [InlineData(8001,true)]
    public async Task FreshnessBoundaryIsStrictlyGreaterThanEightSeconds(long age,bool stale)
    {
        var clock=new KeyboardTransactionsClock();var cache=new DjiReceiverCache(clock);cache.Absorb(DjiStatus());clock.Milliseconds=age;await using var p=new DjiProvider(Substitute.For<IHidTransport>(),clock,AvailableFactory(),start:false,cache:cache);var r=await p.PollAsync();Assert.Equal(stale?0:2,r.Count);
    }
    [Fact]
    public async Task ThreeOffPushesRemoveOnlySecondIconAndRetainItsIdentityForReturn()
    {
        var cache=new DjiReceiverCache(new KeyboardTransactionsClock());cache.Absorb(DjiIdentity());cache.Absorb(DjiStatus());await using var p=new DjiProvider(Substitute.For<IHidTransport>(),new KeyboardTransactionsClock(),AvailableFactory(),start:false,cache:cache);cache.Absorb(DjiTx2Off());Assert.Equal(2,(await p.PollAsync()).Count);cache.Absorb(DjiTx2Off());Assert.Equal(2,(await p.PollAsync()).Count);cache.Absorb(DjiTx2Off());Assert.Equal("dji:B3MTP6J014889X",Assert.Single(await p.PollAsync()).Key);cache.Absorb(DjiStatus());Assert.Equal(2,(await p.PollAsync()).Count);
    }
    [Fact]
    public async Task NoIdentityUsesTxFallbackWithoutTreatingAudioOrIdentityPushAsBattery()
    {
        var cache=new DjiReceiverCache(new KeyboardTransactionsClock());cache.Absorb(DjiStatus());await using var p=new DjiProvider(Substitute.For<IHidTransport>(),new KeyboardTransactionsClock(),AvailableFactory(),start:false,cache:cache);var r=await p.PollAsync();Assert.Equal(new[]{"dji:tx1","dji:tx2"},r.Select(s=>s.Key));Assert.Equal("DJI Mic TX1",r[0].Name);
    }
    [Theory]
    [InlineData("pid_4011",true)] [InlineData("pid_1020",false)]
    public void PresenceChecksExactPidInCfgmgrPathsWithoutEnumeratingOrOpening(string pid,bool present)
    {
        var hid=Substitute.For<IHidTransport>();var presence=Substitute.For<IHidPresenceSource>();presence.InterfacePaths().Returns(new HashSet<string>{@"\\?\hid#vid_2ca3&"+pid+@"&mi_03#fixture"});using var p=new DjiProvider(hid,sessions:AvailableFactory(),presence:presence);Assert.Equal(present,p.ReceiverPresent());Assert.Empty(hid.ReceivedCalls());
    }
    [Fact]
    public async Task AbsentOrForeignReceiverStartsNoWorkerAndNoNativeDiscovery()
    {
        var hid=Substitute.For<IHidTransport>();var presence=Substitute.For<IHidPresenceSource>();presence.InterfacePaths().Returns(new HashSet<string>{@"\\?\hid#vid_046d&pid_4011#fixture"});var f=AvailableFactory();await using var p=new DjiProvider(new HidEnumerationCache(hid,presence),sessions:f,presence:presence);Assert.Empty(await p.PollAsync());f.DidNotReceive().Open();Assert.Empty(hid.ReceivedCalls());
    }
    [Fact]
    public void UnavailableWindowsPresenceFallsBackToOnlyDjiVidAndAcceptsOnlyReceiverPid()
    {
        var hid=Substitute.For<IHidTransport>();var presence=Substitute.For<IHidPresenceSource>();presence.InterfacePaths().Returns((IReadOnlySet<string>?)null);hid.Enumerate(0x2ca3,0).Returns(new HidDeviceInfo[]{new("x"u8.ToArray(),0x2ca3,0x1020,null,0,null,null,0,0,0)});using var p=new DjiProvider(hid,sessions:AvailableFactory(),presence:presence);Assert.False(p.ReceiverPresent());hid.Received(1).Enumerate(0x2ca3,0);hid.DidNotReceive().OpenPath(Arg.Any<byte[]>());
    }
    [Fact]
    public async Task PreCancelledPollCannotPublishInjectedCacheOrStartWorker()
    {
        var hid=Substitute.For<IHidTransport>();var cache=new DjiReceiverCache(new KeyboardTransactionsClock());cache.Absorb(DjiStatus());var f=AvailableFactory();await using var p=new DjiProvider(hid,sessions:f,start:false,cache:cache);using var c=new CancellationTokenSource();c.Cancel();await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>p.PollAsync(c.Token));f.DidNotReceive().Open();Assert.Empty(hid.ReceivedCalls());Assert.Equal(1,cache.SnapshotState().Counts["status"]);
    }
}
