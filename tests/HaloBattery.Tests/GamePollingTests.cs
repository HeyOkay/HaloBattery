using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Scheduling;

namespace HaloBattery.Tests;

public sealed class GamePollingTests
{
    private static readonly DeviceStatus Mouse = new("receiver:mouse", "Mouse", 25);
    private static readonly DeviceStatus Keyboard = new("receiver:keyboard", "Keyboard", 10);

    [Theory]
    [InlineData(0, 120, 30)]
    [InlineData(5, 120, 30)]
    [InlineData(10, 120, 30)]
    [InlineData(11, 120, 60)]
    [InlineData(20, 120, 60)]
    [InlineData(25, 120, 60)]
    [InlineData(26, 120, 300)]
    [InlineData(100, 600, 600)]
    [InlineData(10, 15, 15)]
    [InlineData(25, 15, 15)]
    [InlineData(26, 15, 300)]
    public void FivePointLeadIsInclusiveAndPreservesFasterWarningIntervals(int level, double normal, double expected)
    {
        Assert.Equal(expected, new GamePollingPolicy().IntervalSeconds(Mouse with { Level = level }, normal));
    }

    [Fact]
    public void LowAndCriticalCanBeDisabledIndependently()
    {
        var bothOff = new GamePollingPolicy(low: 0, critical: 0);
        Assert.Equal(300d, bothOff.IntervalSeconds(Mouse with { Level = 0 }, 120));
        var criticalOnly = new GamePollingPolicy(low: 0, critical: 5);
        Assert.Equal(30d, criticalOnly.IntervalSeconds(Keyboard, 120));
        Assert.Equal(300d, criticalOnly.IntervalSeconds(Keyboard with { Level = 11 }, 120));
        var lowOnly = new GamePollingPolicy(low: 20, critical: 0);
        Assert.Equal(60d, lowOnly.IntervalSeconds(Keyboard with { Level = 0 }, 120));
    }

    [Fact]
    public void CustomThresholdsAndVisibilityFollowDeviceKeys()
    {
        var policy = new GamePollingPolicy(low: 10, critical: 3,
            overrides: new Dictionary<string, int> { [Mouse.Key] = 30 },
            hidden: new HashSet<string> { Keyboard.Key });
        Assert.Equal(60d, policy.IntervalSeconds(Mouse with { Level = 35 }, 120));
        Assert.Equal(300d, policy.IntervalSeconds(Mouse with { Level = 36 }, 120));
        Assert.Equal(300d, policy.IntervalSeconds(Mouse with { Key = "another:mouse" }, 120));
        Assert.Equal(30d, policy.IntervalSeconds(Mouse with { Level = 8 }, 120));
        Assert.Equal(60d, policy.IntervalSeconds(Mouse with { Level = 9 }, 120));
        Assert.Equal(300d, policy.IntervalSeconds(Keyboard with { Level = 1 }, 120));
    }

    [Fact]
    public void OnlyCurrentKnownDischargingReadingsAcceleratePolling()
    {
        var policy = new GamePollingPolicy();
        foreach (var status in new[]
        {
            Keyboard with { Online = false }, Keyboard with { Asleep = true },
            Keyboard with { Charging = true }, Keyboard with { Full = true },
            Keyboard with { PollingPaused = true }, Keyboard with { PollingStale = true },
            Keyboard with { ChargingKnown = false }, Keyboard with { Level = null }
        })
            Assert.Equal(300d, policy.IntervalSeconds(status, 120));
    }

    [Fact]
    public async Task ReceiverUsesShortestIntervalAndReturnsToFiveMinutesOnTheFirstHealthyReading()
    {
        var time = new Clock();
        var receiver = new Provider("receiver", Mouse, Keyboard);
        var other = new Provider("other", new DeviceStatus("other:headset", "Headset", 80));
        using var polling = new PollingCoordinator(
            [new(receiver, TimeSpan.FromSeconds(120)), new(other, TimeSpan.FromSeconds(120))], time);
        polling.SetGamePolling(new GamePollingPolicy());
        await polling.PollOnceAsync();
        receiver.Readings = [Mouse, Keyboard with { Level = 11 }];
        time.Advance(29); await polling.PollOnceAsync();
        Assert.Equal(1, receiver.Calls);
        time.Advance(1); await polling.PollOnceAsync();
        Assert.Equal(2, receiver.Calls);

        receiver.Readings = [Mouse with { Level = 26 }, Keyboard with { Level = 26 }];
        time.Advance(59); await polling.PollOnceAsync();
        Assert.Equal(2, receiver.Calls);
        time.Advance(1); await polling.PollOnceAsync();
        Assert.Equal(3, receiver.Calls);
        time.Advance(209); await polling.PollOnceAsync();
        Assert.Equal(1, other.Calls);
        Assert.Equal(3, receiver.Calls);
        time.Advance(1); await polling.PollOnceAsync(); // other at t=300
        Assert.Equal(2, other.Calls);
        time.Advance(89); await polling.PollOnceAsync();
        Assert.Equal(3, receiver.Calls);
        time.Advance(1); await polling.PollOnceAsync(); // receiver at t=90+300
        Assert.Equal(4, receiver.Calls);
        Assert.Equal(2, other.Calls);
    }

    [Fact]
    public async Task EnteringGameChangingThresholdsAndLeavingRecomputeExistingDeadlines()
    {
        var time = new Clock();
        var receiver = new Provider("receiver", Mouse with { Level = 26 });
        using var polling = new PollingCoordinator([new(receiver, TimeSpan.FromSeconds(15))], time);
        await polling.PollOnceAsync();
        time.Advance(5);
        polling.SetGamePolling(new GamePollingPolicy());
        time.Advance(10); await polling.PollOnceAsync();
        Assert.Equal(1, receiver.Calls);

        // This device now qualifies for the faster 15 s interval, already due.
        polling.SetGamePolling(new GamePollingPolicy(low: 21));
        await polling.PollOnceAsync();
        Assert.Equal(2, receiver.Calls);
        polling.SetGamePolling(new GamePollingPolicy(low: 20));
        time.Advance(15); await polling.PollOnceAsync();
        Assert.Equal(2, receiver.Calls);
        polling.SetGamePolling(null);
        await polling.PollOnceAsync();
        Assert.Equal(3, receiver.Calls);
        time.Advance(14); await polling.PollOnceAsync();
        Assert.Equal(3, receiver.Calls);
        time.Advance(1); await polling.PollOnceAsync();
        Assert.Equal(4, receiver.Calls);
    }

    private sealed class Clock : TimeProvider
    {
        private long seconds = 100;
        public override long TimestampFrequency => 1;
        public override long GetTimestamp() => seconds;
        public void Advance(int elapsed) => seconds += elapsed;
    }

    private sealed class Provider(string name, params DeviceStatus[] readings) : IDeviceProvider
    {
        public string Name => name;
        public int Calls { get; private set; }
        public IReadOnlyList<DeviceStatus> Readings { get; set; } = readings;
        public IReadOnlyList<string> Diagnostics => [];
        public Task<IReadOnlyList<DeviceStatus>> PollAsync(CancellationToken cancellationToken = default)
        {
            Calls++;
            return Task.FromResult(Readings);
        }
    }
}
