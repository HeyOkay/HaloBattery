using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Transport;
using HaloBattery.Core.Providers;

namespace HaloBattery.Tests;

public sealed class BluetoothPnpTests
{
    private const string Mac = "AABBCCDDEEFF";
    private sealed class Source : IBluetoothSnapshotSource
    {
        public BluetoothSnapshot Snapshot = Make();
        public Exception? Error;
        public Task<BluetoothSnapshot> ReadAsync(CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            if (Error is not null)
                throw Error;
            return Task.FromResult(Snapshot);
        }
    }

    private sealed class Clock : IClock
    {
        public double UnixSeconds { get; set; } = 100;
    }

    private static BluetoothSnapshot Make(object? battery = null, bool connected = true, uint cls = 0x0404) => new([new("BTHENUM\\DEV_" + Mac + "\\7&123", "Root name", "OK", battery ?? 75, true)], [new(Mac, connected, "WinRT name", cls)]);

    [Fact]
    public async Task SnapshotFailureIsReportedAndRecoveryClearsHealthErrors()
    {
        var source = new Source { Error = new IOException() };
        var provider = new BluetoothPnpProvider(source);
        IProviderHealth health = provider;

        Assert.Empty(await provider.PollAsync());
        Assert.Single(health.ReadErrors);

        source.Error = null;
        Assert.Single(await provider.PollAsync());
        Assert.Empty(health.ReadErrors);
    }

    [Fact]
    public async Task SnapshotFailureRetainsReadingWithoutReportingHealthyPoll()
    {
        var source = new Source();
        var provider = new BluetoothPnpProvider(source);
        await provider.PollAsync();
        source.Error = new IOException();

        var retained = Assert.Single(await provider.PollAsync());
        Assert.Equal(75, retained.Level);
        Assert.True(retained.PollingStale);
        Assert.Single(provider.ReadErrors);

        source.Error = null;
        source.Snapshot = new([], []);
        await provider.PollAsync();
        Assert.Empty(provider.ReadErrors);
    }

    [Fact]
    public async Task UncertainConnectionFallbackReportsErrorWithoutDiscardingBattery()
    {
        var source = new Source
        {
            Snapshot = Make() with
            {
                Connections = [new(Mac, null, Error: true)]
            }
        };
        var provider = new BluetoothPnpProvider(source);

        var reading = Assert.Single(await provider.PollAsync());
        Assert.Equal(75, reading.Level);
        Assert.Single(provider.ReadErrors);

        source.Snapshot = Make();
        Assert.Single(await provider.PollAsync());
        Assert.Empty(provider.ReadErrors);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(100)]
    [InlineData(55)]
    public async Task LiteralPercentageBoundariesAreNotClamped(int level)
    {
        var source = new Source
        {
            Snapshot = Make(level)
        };
        var status = Assert.Single(await new BluetoothPnpProvider(source).PollAsync());
        Assert.Equal(level, status.Level);
        Assert.Equal("bt:" + Mac, status.Key);
        Assert.Equal("Root name", status.Name);
        Assert.True(status.Online);
        Assert.False(status.Charging);
        Assert.Equal("headset", status.Kind);
    }

    [Fact]
    public void InvalidOsPropertiesNeverBecomePercentages()
    {
        foreach (object value in new object[]
        {
            -1,
            101,
            255,
            true,
            50.9,
            double.NaN,
            double.PositiveInfinity,
            "+50",
            "1_0",
            "101"
        }

        )
            Assert.Null(BluetoothPnpProvider.BatteryLevel(value));
        Assert.Equal(75, BluetoothPnpProvider.BatteryLevel(" 75 "));
    }

    [Fact]
    public async Task MissingLevelRetainsOnlyStalePreviousReading()
    {
        var source = new Source();
        var provider = new BluetoothPnpProvider(source);
        await provider.PollAsync();
        source.Snapshot = Make("invalid");
        var status = Assert.Single(await provider.PollAsync());
        Assert.Equal(75, status.Level);
        Assert.False(status.Online);
        Assert.False(status.ChargingKnown);
        Assert.True(status.PollingStale);
        source.Snapshot = Make(100);
        Assert.True(Assert.Single(await provider.PollAsync()).Online);
    }

    [Fact]
    public async Task WinRtDisconnectedOverridesPnpConnected()
    {
        var source = new Source
        {
            Snapshot = Make(75, false)
        };
        Assert.Empty(await new BluetoothPnpProvider(source).PollAsync());
    }

    [Fact]
    public async Task MissingSnapshotTwiceRemovesButFailuresDoNotAdvanceMisses()
    {
        var source = new Source();
        var provider = new BluetoothPnpProvider(source);
        await provider.PollAsync();
        source.Snapshot = new([], []);
        Assert.True(Assert.Single(await provider.PollAsync()).PollingStale);
        source.Error = new IOException();
        Assert.Single(await provider.PollAsync());
        Assert.Single(await provider.PollAsync());
        source.Error = null;
        Assert.Empty(await provider.PollAsync());
    }

    [Fact]
    public async Task PhoneGraceUsesOriginalDisconnectTime()
    {
        var clock = new Clock();
        var source = new Source
        {
            Snapshot = Make(75, true, 0x0203)
        };
        var provider = new BluetoothPnpProvider(source, clock);
        Assert.Equal("phone", Assert.Single(await provider.PollAsync()).Kind);
        source.Snapshot = Make(75, false, 0x0203);
        clock.UnixSeconds = 101;
        Assert.True(Assert.Single(await provider.PollAsync()).Online);
        clock.UnixSeconds = 130;
        Assert.True(Assert.Single(await provider.PollAsync()).Online);
        clock.UnixSeconds = 131;
        Assert.True(Assert.Single(await provider.PollAsync()).PollingStale);
        Assert.Empty(await provider.PollAsync());
    }

    [Fact]
    public async Task RootAndServiceNodesGroupWithoutExtraIcons()
    {
        var source = new Source
        {
            Snapshot = new([new("BTHENUM\\DEV_" + Mac + "\\7", "Root", "OK", null, null), new("BTHENUM\\{0000110B-X}_DEV_" + Mac + "\\7", "Service", "OK", 75, true)], [new(Mac, true)])
        };
        var status = Assert.Single(await new BluetoothPnpProvider(source).PollAsync());
        Assert.Equal("Root", status.Name);
        Assert.Equal("headset", status.Kind);
    }

    [Theory]
    [InlineData("BTHENUM\\DEV_AABBCCDDEEFF\\7", "AABBCCDDEEFF")]
    [InlineData("BTHENUM\\{GUID}\\7&0000&AABBCCDDEEFF_C00000", "AABBCCDDEEFF")]
    [InlineData("BTHENUM\\DEV_AABBCCDDEEFF0", null)]
    public void NodeMacExtractionMatchesPython(string path, string? expected) => Assert.Equal(expected, BluetoothPnpProvider.MacOf(path));

    [Fact]
    public async Task CancellationIsNotAStaleSuccess()
    {
        var provider = new BluetoothPnpProvider(new Source());
        using var cancel = new CancellationTokenSource();
        cancel.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => provider.PollAsync(cancel.Token));
    }

    [Theory]
    [InlineData(0x0040, true, "phone")]
    [InlineData(0x03C2, true, "mouse")]
    [InlineData(0x0508, false, "gamepad")]
    [InlineData(0, false, "")]
    public void OsDeviceClassIsNotGuessedFromName(uint value, bool le, string kind) => Assert.Equal(kind, BluetoothPnpProvider.Kind(value, le));
}
