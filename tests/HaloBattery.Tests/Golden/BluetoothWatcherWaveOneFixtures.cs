using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers;
using HaloBattery.Core.Transport;

namespace HaloBattery.Tests.Golden;

internal static class BluetoothWatcherWaveOneFixtures
{
    private sealed class Clock(double until) : IClock
    {
        public double UnixSeconds { get; set; } = 1000;
        public ValueTask DelayAsync(TimeSpan delay, CancellationToken token = default)
        {
            token.ThrowIfCancellationRequested();
            UnixSeconds += delay.TotalSeconds;
            if (UnixSeconds >= until) throw new OperationCanceledException(token);
            return ValueTask.CompletedTask;
        }
    }
    private sealed class Source(Clock clock, bool returning, bool invalid) : IBluetoothWatchSource
    {
        public bool WinRtAvailable => true;
        public int Closed;
        public List<double> Reads { get; } = [];
        public List<double> Checks { get; } = [];
        private bool Connected => clock.UnixSeconds - 1000 < 2 || returning && clock.UnixSeconds - 1000 is >= 100 and < 110;
        private BluetoothConnection Connection => new("AABBCCDDEEFF", Connected, Class: 0x020C);
        public Task<BluetoothSnapshot> ReadAsync(CancellationToken token)
        {
            token.ThrowIfCancellationRequested(); Reads.Add(clock.UnixSeconds - 1000);
            return Task.FromResult(new BluetoothSnapshot([new("BTHENUM\\DEV_AABBCCDDEEFF\\7&123", "Windows Headset", "OK", 75, Connected)], [Connection]) { IsValid = !(invalid && clock.UnixSeconds == 1018) });
        }
        public Task<IReadOnlyList<BluetoothConnection>> ReadConnectionsAsync(IReadOnlyList<(string Address, bool LowEnergy)> roots, CancellationToken token)
        {
            token.ThrowIfCancellationRequested(); Checks.Add(clock.UnixSeconds - 1000);
            return Task.FromResult<IReadOnlyList<BluetoothConnection>>([Connection]);
        }
        public ValueTask DisposeAsync() { Closed++; return ValueTask.CompletedTask; }
    }
    internal static async Task<IReadOnlyDictionary<string, IReadOnlyList<object?>>> ReplayAsync(string fullTest)
    {
        string name = fullTest.Split('.')[^1];
        bool returning = name == "test_native_reconnect_admits_one_new_grace", invalid = name == "test_invalid_native_snapshot_does_not_cause_repeated_expiry";
        if (!(returning || invalid || name == "test_native_stays_disconnected_after_expiry_and_removal")) throw new InvalidOperationException("Missing native watcher fixture " + fullTest);
        var clock = new Clock(returning ? 1146 : 1142);
        var source = new Source(clock, returning, invalid);
        var provider = new BluetoothPnpProvider(clock: clock);
        var updates = new Dictionary<double, IReadOnlyList<DeviceStatus>>();
        using var limit = new CancellationTokenSource();
        // Delay throws at the fixture end; mark that boundary as cancellation, just as
        // FakeStop.wait returns true at `until` in the original Python scenario.
        var actualClock = new EndClock(clock, limit, returning ? 1146 : 1142);
        var watcher = new NativeBluetoothWatcher(provider, statuses => updates[clock.UnixSeconds - 1000] = statuses, source, actualClock);
        await watcher.RunAsync(limit.Token);
        Assert.False(watcher.Failed); Assert.False(watcher.IsRunning); Assert.Equal(1, source.Closed);
        Assert.Equal(source.Reads.Count, watcher.Snapshots);
        Assert.True(updates[32][0].PollingStale); Assert.Empty(updates[78]);
        if (returning)
        {
            Assert.True(updates[100][0].Online); Assert.True(updates[110][0].Online); Assert.False(updates[140][0].Online);
        }
        else if (invalid)
        {
            Assert.True(updates[18][0].PollingStale); Assert.Equal(new double[] { 0, 2, 6, 10, 18, 32, 78, 138 }, updates.Keys.Order());
        }
        else Assert.Empty(updates[138]);
        var close = new object[] { new { operation = "close", arguments = new { unsupported = Array.Empty<string>(), values = new { } }, result = (object?)null } };
        return new Dictionary<string, IReadOnlyList<object?>>
        {
            ["NativeBluetoothWatcher._run"] = [new { input = new { }, expected = new { @return = (object?)null }, transport = close }],
            ["NativeBluetoothWatcher.failed"] = [new { input = new { }, expected = new { @return = watcher.Failed }, transport = Array.Empty<object>() }]
        };
    }
    private sealed class EndClock(Clock clock, CancellationTokenSource limit, double until) : IClock
    {
        public double UnixSeconds => clock.UnixSeconds;
        public ValueTask DelayAsync(TimeSpan delay, CancellationToken token = default)
        {
            clock.UnixSeconds += delay.TotalSeconds;
            if (clock.UnixSeconds >= until) limit.Cancel();
            token.ThrowIfCancellationRequested();
            return ValueTask.CompletedTask;
        }
    }
}
