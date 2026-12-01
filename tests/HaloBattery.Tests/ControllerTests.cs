using HaloBattery.Core.Transport;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers;

namespace HaloBattery.Tests;

public sealed class ControllerTests
{
    private sealed class Source : IControllerSnapshotSource
    {
        public ControllerSnapshot Snapshot = new([], []);
        public Exception? Error;
        public Task<ControllerSnapshot> ReadAsync(CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            if (Error is not null)
                throw Error;
            return Task.FromResult(Snapshot);
        }
    }

    private static WgiReading Report(int remaining = 647, int full = 1000, ushort vid = 0x045E, ushort pid = 0x02FF, string? status = "Discharging") => new(vid, pid, "Controller", true, status, remaining, full);

    [Fact]
    public async Task NativeErrorsAreReportedWithoutDiscardingCoarseReadingAndClearOnRecovery()
    {
        var errors = new List<string> { "WGI unavailable" };
        var source = new Source
        {
            Snapshot = new([new(0, true, 3, 2)], [], errors)
        };
        var provider = new ControllerProvider(source);
        IProviderHealth health = provider;

        var reading = Assert.Single(await provider.PollAsync());
        Assert.Equal(55, reading.Level);
        Assert.Equal(new[] { "WGI unavailable" }, health.ReadErrors);

        errors.Add("Changed after the poll");
        Assert.Single(health.ReadErrors);

        source.Snapshot = new([new(0, true, 3, 2)], []);
        Assert.Single(await provider.PollAsync());
        Assert.Empty(health.ReadErrors);
    }

    [Fact]
    public async Task ThrownSnapshotFailureSetsHealthAndNextSuccessClearsIt()
    {
        var source = new Source { Error = new IOException() };
        var provider = new ControllerProvider(source);

        await Assert.ThrowsAsync<IOException>(() => provider.PollAsync());
        Assert.Single(provider.ReadErrors);

        source.Error = null;
        Assert.Empty(await provider.PollAsync());
        Assert.Empty(provider.ReadErrors);
    }

    [Theory]
    [InlineData(0, 1000, 0)]
    [InlineData(1000, 1000, 100)]
    [InlineData(647, 1000, 65)]
    [InlineData(1, 8, 12)]
    [InlineData(int.MaxValue, int.MaxValue, 100)]
    public void CapacityValidationPreservesPythonTiesToEven(int remaining, int full, int expected) => Assert.Equal(expected, ControllerProvider.CapacityLevel(remaining, full));

    [Fact]
    public void InvalidCapacityTypesAndRangesAreRejected()
    {
        foreach (var pair in new (object? , object? )[]
        {
            (1001, 1000),
            (-1, 1000),
            (1, 0),
            (true, 1000),
            (1, 1000.0),
            (double.NaN, 1000),
            (1, "1000"),
            (long.MaxValue, 1000),
            (null, 1000)
        }

        )
            Assert.Null(ControllerProvider.CapacityLevel(pair.Item1, pair.Item2));
    }

    [Fact]
    public void OnlyExactKnownNova2PlaceholderIsDiscarded()
    {
        Assert.Null(ControllerProvider.WgiLevel(Report(1000, 1000, 0x3537, 0x1098)));
        Assert.Equal(100, ControllerProvider.WgiLevel(Report(1000, 1000, 0x045E, 0x02FF)));
        Assert.Equal(100, ControllerProvider.WgiLevel(Report(1000, 1000, 0x3537, 0x1098, "Charging")));
        Assert.Null(ControllerProvider.WgiLevel(Report(status: "NotPresent")));
    }

    [Fact]
    public async Task SingleOwnReportProvidesPercentageAndUnknownCharging()
    {
        var source = new Source
        {
            Snapshot = new([new(0, true, 0, 0)], [Report(status: null)])
        };
        var status = Assert.Single(await new ControllerProvider(source).PollAsync());
        Assert.Equal(65, status.Level);
        Assert.False(status.ChargingKnown);
    }

    [Theory]
    [InlineData(0, 5)]
    [InlineData(1, 20)]
    [InlineData(2, 55)]
    [InlineData(3, 100)]
    public async Task CoarseGradesHaveExactPythonMapping(byte raw, int expected)
    {
        var source = new Source
        {
            Snapshot = new([new(0, true, 3, raw)], [])
        };
        var status = Assert.Single(await new ControllerProvider(source).PollAsync());
        Assert.Equal(expected, status.Level);
        Assert.StartsWith("about ", status.Approx);
        Assert.True(status.ChargingKnown);
    }

    [Fact]
    public async Task ReportReorderingNeverAssignsBatteryToAnotherSlot()
    {
        var source = new Source
        {
            Snapshot = new([new(0, true, 3, 1), new(1, true, 3, 2)], [Report(100), Report(900)])
        };
        var provider = new ControllerProvider(source);
        var forward = await provider.PollAsync();
        source.Snapshot = source.Snapshot with
        {
            Reports = source.Snapshot.Reports.Reverse().ToArray()
        };
        var reverse = await provider.PollAsync();
        Assert.Equal(new int? [] { 20, 55 }, forward.Select(s => s.Level));
        Assert.Equal(forward.Select(s => (s.Key, s.Name, s.Level)), reverse.Select(s => (s.Key, s.Name, s.Level)));
    }

    [Fact]
    public async Task AmbiguousWiredPadsNeverInventCharging()
    {
        var source = new Source
        {
            Snapshot = new([new(0, true, 1, 0), new(1, true, 1, 3)], [Report(status: "Charging"), Report()])
        };
        var statuses = await new ControllerProvider(source).PollAsync();
        Assert.All(statuses, s =>
        {
            Assert.Null(s.Level);
            Assert.False(s.ChargingKnown);
            Assert.False(s.Charging);
        });
    }

    [Fact]
    public async Task SingleWiredWithoutOsReportKeepsPreviousWirelessGrade()
    {
        var source = new Source
        {
            Snapshot = new([new(0, true, 3, 1)], [])
        };
        var provider = new ControllerProvider(source);
        await provider.PollAsync();
        source.Snapshot = new([new(0, true, 1, 0)], []);
        var status = Assert.Single(await provider.PollAsync());
        Assert.Equal(20, status.Level);
        Assert.True(status.Charging);
        Assert.Equal("on cable, charging", status.Approx);
    }

    [Fact]
    public async Task DisconnectDropsOldSlotBatteryBeforeReuse()
    {
        var source = new Source
        {
            Snapshot = new([new(0, true, 3, 1)], [])
        };
        var provider = new ControllerProvider(source);
        await provider.PollAsync();
        source.Snapshot = new([], []);
        Assert.Empty(await provider.PollAsync());
        source.Snapshot = new([new(0, true, 1, 0)], []);
        Assert.Equal(100, Assert.Single(await provider.PollAsync()).Level);
    }

    [Fact]
    public async Task ThirdPartyWiredDischargingDoesNotBecomeFalseFull()
    {
        var source = new Source
        {
            Snapshot = new([new(0, true, 1, 3)], [Report(1000, 1000, 0x2DC8, 0x3106)])
        };
        var status = Assert.Single(await new ControllerProvider(source).PollAsync());
        Assert.Null(status.Level);
        Assert.False(status.Charging);
    }

    [Fact]
    public async Task BluetoothXboxWgiPercentageIsNotTrusted()
    {
        var source = new Source
        {
            Snapshot = new([new(0, true, 3, 2)], [Report(100, 1000, 0x045E, 0x02FD)])
        };
        var status = Assert.Single(await new ControllerProvider(source).PollAsync());
        Assert.Equal(55, status.Level);
        Assert.Equal("bluetooth", status.Via);
    }

    [Fact]
    public async Task VendorHidDependentPadIsNotGivenWindowsPlaceholder()
    {
        var source = new Source
        {
            Snapshot = new([new(0, true, 0, 0)], [Report(1000, 1000, 0x37D7, 0x2401)])
        };
        Assert.Null(Assert.Single(await new ControllerProvider(source).PollAsync()).Level);
    }

    [Theory]
    [InlineData("Discharging")]
    [InlineData("Charging")]
    public async Task DeferredGameSirVendorProtocolDoesNotPublishPlaceholder(string chargeStatus)
    {
        var source = new Source
        {
            Snapshot = new([new(0, true, 1, 3)], [Report(1000, 1000, 0x3537, 0x10C6, chargeStatus)])
        };
        var status = Assert.Single(await new ControllerProvider(source).PollAsync());
        Assert.Null(status.Level);
        Assert.False(status.Charging);
    }

    [Fact]
    public async Task CancellationIsObserved()
    {
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new ControllerProvider(new Source()).PollAsync(cancelled.Token));
    }
}
