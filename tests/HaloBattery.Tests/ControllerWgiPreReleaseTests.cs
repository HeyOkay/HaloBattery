using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers;
using HaloBattery.Core.Transport;

namespace HaloBattery.Tests;

/// <summary>Ports of tests/test_wgi_g7pro_6701.py (#665) and test_xinput.ThirdPartyXboxTest (#596).
/// The captured G7 Pro report is the #665 owner's: 'HID-compliant game controller' 3537:6701
/// status=Discharging remain=100 full=1000 rate=None while GameSir Nexus showed 89 %.</summary>
public sealed class ControllerWgiPreReleaseTests
{
    private const byte Disconnected = 0, Alkaline = 2;

    private sealed class Source(ControllerSnapshot snapshot) : IControllerSnapshotSource
    {
        public Task<ControllerSnapshot> ReadAsync(CancellationToken token) { token.ThrowIfCancellationRequested(); return Task.FromResult(snapshot); }
    }

    private static WgiReading Captured(ushort vid = 0x3537, ushort pid = 0x6701, object? remain = null, object? full = null, string? status = "Discharging", object? rate = null, string name = "HID-compliant game controller") =>
        new(vid, pid, name, true, status, remain ?? 100, full ?? 1000, rate);

    private static async Task<IReadOnlyList<DeviceStatus>> Poll(byte type, byte grade, params WgiReading[] reports)
    {
        var provider = new ControllerProvider(new Source(new([new(0, true, type, grade)], reports)));
        return await provider.PollAsync();
    }

    [Fact]
    public void CapturedG7ProPcModeReportHasNoLevel()
    {
        var report = Captured();
        Assert.Null(report.Level);
        Assert.False(report.Charging);
        Assert.Equal("GameSir controller", report.DisplayName);
    }

    [Theory]
    [InlineData(890, 1000, null, "Discharging", 89)]
    [InlineData(0, 1000, null, "Discharging", 0)]
    [InlineData(1000, 1000, null, "Discharging", 100)]
    [InlineData(100, 100, null, "Discharging", 100)]
    [InlineData(100, 1000, -250, "Discharging", 10)]
    [InlineData(100, 1000, null, "Charging", 10)]
    public void OtherValuesOnThe6701IdentityAreKept(int remain, int full, int? rate, string status, int expected) =>
        Assert.Equal(expected, Captured(remain: remain, full: full, rate: rate, status: status).Level);

    [Theory]
    [InlineData(0x3537, 0x109C)]
    [InlineData(0x3537, 0x1098)]
    [InlineData(0x045E, 0x028E)]
    [InlineData(0x1234, 0x6701)]
    public void TheSameReportOnOtherIdsIsKept(int vid, int pid) =>
        Assert.Equal(10, Captured((ushort)vid, (ushort)pid).Level);

    [Theory]
    [InlineData(700, 70)]
    [InlineData(400, 40)]
    [InlineData(1000, 100)]
    public void XboxModeReportMovesAndIsShown(int remain, int expected) =>
        Assert.Equal(expected, Captured(pid: 0x109C, remain: remain, name: "Xbox One Game Controller").Level);

    [Fact]
    public async Task G7ProConstantTenPercentIsNotShownButThePadStaysVisible()
    {
        var reading = Assert.Single(await Poll(Disconnected, 0, Captured()));
        Assert.Equal("xinput:0", reading.Key);
        Assert.True(reading.Online);
        Assert.Equal("gamepad", reading.Kind);
        Assert.Null(reading.Level);
        Assert.False(reading.Charging);
    }

    [Fact]
    public async Task G7ProRealLevelIsStillShown()
    {
        var reading = Assert.Single(await Poll(Disconnected, 0, Captured(remain: 890)));
        Assert.Equal((89, false), (reading.Level, reading.Charging));
    }

    private static WgiReading Pad(int remain = 700, string status = "Discharging") => new(0x2C16, 0xA2B3, "Xbox One Game Controller", true, status, remain, 1000);

    [Fact]
    public async Task Issue596DisconnectedXInputUsesTheWgiLevel()
    {
        var provider = new ControllerProvider(new Source(new([new(0, true, Disconnected, 0)], [Pad()])));
        var reading = Assert.Single(await provider.PollAsync());
        Assert.Equal(("xinput:0", "Xbox One Game Controller", (int?)70, false), (reading.Key, reading.Name, reading.Level, reading.Charging));
        Assert.DoesNotContain("battery level not reported yet", reading.Approx);
        Assert.Contains("[XInput] slot 0: Windows.Gaming.Input report 2c16:a2b3 accepted for the single controller", provider.Diagnostics);
    }

    [Fact]
    public async Task Issue596MediumIsReplacedByTheRealPercentage()
    {
        var reading = Assert.Single(await Poll(Alkaline, 2, Pad()));
        Assert.Equal(("Xbox One Game Controller", (int?)70), (reading.Name, reading.Level));
    }

    [Fact]
    public async Task Issue596ChargingStatusPassesThrough()
    {
        var reading = Assert.Single(await Poll(Disconnected, 0, Pad(status: "Charging")));
        Assert.Equal(((int?)70, true), (reading.Level, reading.Charging));
    }

    [Fact]
    public async Task ASingleUnknownPlaceholderIsStillNotALevel()
    {
        var reading = Assert.Single(await Poll(Disconnected, 0, Pad(1000)));
        Assert.Equal(((int?)null, false), (reading.Level, reading.Charging));
        Assert.Contains("battery level not reported yet", reading.Approx);
    }

    [Fact]
    public async Task UnknownVendorReportIsNotPairedWithTwoSlots()
    {
        var provider = new ControllerProvider(new Source(new([new(0, true, Disconnected, 0), new(1, true, Disconnected, 0)], [Pad()])));
        Assert.All(await provider.PollAsync(), reading => Assert.Null(reading.Level));
    }

    [Fact]
    public async Task UnknownVendorReportIsNotPairedWhenTwoReportsAreListed()
    {
        var reading = Assert.Single(await Poll(Disconnected, 0, Pad(), Pad(300)));
        Assert.Null(reading.Level);
    }
}
