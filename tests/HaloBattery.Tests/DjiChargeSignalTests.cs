using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Core.Transport;
using NSubstitute;
using Xunit;
using static HaloBattery.Tests.ControllerStreamWire;

namespace HaloBattery.Tests;

public sealed class DjiChargeSignalTests
{
    [Fact]
    public void OnlyLiveChargeTransitionsSignalOncePerCommittedFrame()
    {
        var clock = new KeyboardTransactionsClock();
        var cache = new DjiReceiverCache(clock);
        var changes = new List<(bool First, bool Second)>();
        cache.ChargingChanged += () =>
        {
            var state = cache.SnapshotState().State;
            changes.Add((state["tx1"].Charging, state["tx2"].Charging));
        };

        cache.Absorb(DjiStatus());
        cache.Absorb(DjiIdentity());
        cache.Absorb(DjiTests.WithGauge(4));
        var corrupt = DjiTests.WithGauge(4, true);
        corrupt[60] ^= 1;
        cache.Absorb(corrupt);
        Assert.Empty(changes);

        var both = DjiTests.WithGauge(4, true);
        both[91] |= 2; // The same charger bit in the second 32-byte slot.
        DjiTests.Seal(both);
        cache.Absorb(both);
        for (int i = 0; i < 50; i++) cache.Absorb(both);
        cache.Absorb(DjiTests.WithGauge(4, true));
        Assert.Equal(new[] { (true, true), (true, false) }, changes);

        cache.SetSessionState(false);
        cache.SetSessionState(true);
        cache.Absorb(DjiStatus());
        cache.Absorb(DjiTx2Off());
        var second = DjiStatus();
        second[91] |= 2;
        DjiTests.Seal(second);
        cache.Absorb(second);
        clock.Milliseconds = 9000;
        cache.Absorb(DjiStatus());
        Assert.Equal(2, changes.Count);
        cache.Absorb(second);
        Assert.Equal((false, true), changes[2]);
    }

    [Fact]
    public async Task WatchPublishesBothChargingEdgesFromCacheWithoutOpeningADevice()
    {
        var clock = new KeyboardTransactionsClock();
        var cache = new DjiReceiverCache(clock);
        cache.Absorb(DjiStatus());
        var hid = Substitute.For<IHidTransport>();
        var factory = AvailableFactory();
        await using var provider = new DjiProvider(hid, clock, factory, start: false, cache: cache,
            watchInterval: Timeout.InfiniteTimeSpan);
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var updates = System.Threading.Channels.Channel.CreateUnbounded<BackgroundDeviceUpdate>();
        var watch = provider.WatchAsync(update => updates.Writer.TryWrite(update), stop.Token);
        try
        {
            var initial = await updates.Reader.ReadAsync(stop.Token);
            Assert.False(Assert.Single(initial.Statuses, s => s.Key == "dji:tx1").Charging);
            foreach (bool charging in new[] { true, false })
            {
                cache.Absorb(DjiTests.WithGauge(1, charging));
                var update = await updates.Reader.ReadAsync(stop.Token);
                Assert.Contains("dji:tx1", update.FreshKeys);
                Assert.Equal(charging, Assert.Single(update.Statuses, s => s.Key == "dji:tx1").Charging);
                Assert.False(Assert.Single(update.Statuses, s => s.Key == "dji:tx2").Charging);
            }
        }
        finally
        {
            stop.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => watch);
        }
        factory.DidNotReceive().Open();
        Assert.Empty(hid.ReceivedCalls());
    }

    private static IDjiUsbSessionFactory AvailableFactory(){var f=Substitute.For<IDjiUsbSessionFactory>();f.Available.Returns(true);return f;}
}
