using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Scheduling;

namespace HaloBattery.Tests;

// tests/test_experimental_polling.py (#604): the targeted receiver refresh of halo/polling.py,
// as PollingCoordinator schedules it. A provider's own refresh_interval asks for one extra
// poll of only that provider; quiet mode, a disabled provider, a removed receiver, an
// in-flight poll and invalid metadata never schedule one.
public sealed class ExperimentalPollingRefreshTests
{
    private sealed class Time : TimeProvider
    {
        public long Milliseconds = 100_000;
        public override long TimestampFrequency => 1000;
        public override long GetTimestamp() => Milliseconds;
        public void Advance(double seconds) => Milliseconds += (long)Math.Round(seconds * 1000);
    }
    private sealed class FakeProvider(string name) : IDeviceProvider, IRefreshIntervalProvider
    {
        public int Calls;
        public double? RefreshInterval { get; set; }
        public TaskCompletionSource<IReadOnlyList<DeviceStatus>>? Gate;
        public string Name => name;
        public IReadOnlyList<string> Diagnostics => [];
        public Task<IReadOnlyList<DeviceStatus>> PollAsync(CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref Calls);
            return Gate?.Task ?? Task.FromResult<IReadOnlyList<DeviceStatus>>([new(name + ":1", name, 50)]);
        }
    }
    // The ordinary interval is long, as in the app, so only the refresh can poll again.
    private static PollingCoordinator Runtime(Time time, params FakeProvider[] providers) =>
        new(providers.Select(p => new PollRegistration(p, TimeSpan.FromSeconds(600))), time);

    [Fact]
    public async Task TargetedRefreshPollsOnlyOptedInProvider()
    {
        var time = new Time(); var fast = new FakeProvider("atk_n9") { RefreshInterval = 5 }; var normal = new FakeProvider("other");
        using var runtime = Runtime(time, fast, normal);
        await runtime.PollOnceAsync();
        time.Advance(4.9); await runtime.PollOnceAsync();
        Assert.Equal(1, fast.Calls);
        time.Advance(0.1); await runtime.PollOnceAsync();
        Assert.Equal(2, fast.Calls);
        Assert.Equal(1, normal.Calls);
    }

    [Fact]
    public async Task RefreshRespectsQuietDisabledAndReceiverRemoval()
    {
        var time = new Time(); var provider = new FakeProvider("atk_n9") { RefreshInterval = 5 };
        using var runtime = Runtime(time, provider);
        await runtime.PollOnceAsync();
        runtime.SetRefreshEnabled(false);
        Assert.Equal(1, runtime.SetProviderEnabled("atk_n9", true));   // a settings refresh keeps the quiet policy
        Assert.False(runtime.RefreshEnabled);
        time.Advance(10); await runtime.PollOnceAsync();
        Assert.Equal(1, provider.Calls);
        runtime.SetRefreshEnabled(true); await runtime.PollOnceAsync();
        Assert.Equal(2, provider.Calls);
        runtime.SetProviderEnabled("atk_n9", false);
        time.Advance(10); await runtime.PollOnceAsync();
        Assert.Equal(2, provider.Calls);
        provider.RefreshInterval = null;          // the receiver was unplugged
        runtime.SetProviderEnabled("atk_n9", true); await runtime.PollOnceAsync();
        Assert.Equal(3, provider.Calls);
        time.Advance(10); await runtime.PollOnceAsync();
        Assert.Equal(3, provider.Calls);
    }

    [Fact]
    public async Task RefreshNeverDuplicatesAnInflightPoll()
    {
        var time = new Time(); var provider = new FakeProvider("atk_n9") { RefreshInterval = 5 };
        using var runtime = Runtime(time, provider);
        await runtime.PollOnceAsync();
        provider.Gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
        time.Advance(5);
        var pending = runtime.PollOnceAsync();
        for (int i = 0; i < 200 && Volatile.Read(ref provider.Calls) < 2; i++) await Task.Delay(10);
        Assert.Equal(2, provider.Calls);
        for (int i = 0; i < 20; i++) await runtime.PollOnceAsync();
        Assert.Equal(2, provider.Calls);
        provider.Gate.SetResult([]);
        await pending.WaitAsync(TimeSpan.FromSeconds(10));
    }

    [Theory]
    [InlineData(0.0)] [InlineData(1.0)] [InlineData(2.4)] [InlineData(60.5)] [InlineData(-5.0)] [InlineData(double.NaN)] [InlineData(double.PositiveInfinity)] [InlineData(double.NegativeInfinity)]
    public async Task InvalidRefreshMetadataCannotScheduleATightLoop(double interval)
    {
        Assert.Null(PollingCoordinator.ValidRefreshInterval(interval));
        var time = new Time(); var provider = new FakeProvider("atk_n9") { RefreshInterval = interval };
        using var runtime = Runtime(time, provider);
        await runtime.PollOnceAsync();
        time.Advance(100); await runtime.PollOnceAsync();
        Assert.Equal(1, provider.Calls);
    }

    [Theory]
    [InlineData(2.5)] [InlineData(5.0)] [InlineData(15.0)] [InlineData(60.0)]
    public void ValidBoundsAreKept(double interval) => Assert.Equal(interval, PollingCoordinator.ValidRefreshInterval(interval));

    [Fact]
    public async Task AFailedPollKeepsItsBackoffInsteadOfRefreshing()
    {
        var time = new Time(); var provider = new FakeProvider("atk_n9") { RefreshInterval = 5 };
        using var runtime = Runtime(time, provider);
        await runtime.PollOnceAsync();
        provider.Gate = new(); provider.Gate.SetException(new IOException("unplugged"));
        time.Advance(5); await runtime.PollOnceAsync();
        Assert.Equal(2, provider.Calls);
        provider.Gate = null;
        time.Advance(4.9); await runtime.PollOnceAsync();    // the first failure backs off five seconds
        Assert.Equal(2, provider.Calls);
        time.Advance(0.1); await runtime.PollOnceAsync();
        Assert.Equal(3, provider.Calls);
    }
}
