using HaloBattery.Core.Providers;
using HaloBattery.Core.Transport;
using HaloBattery.Tests.Golden;

namespace HaloBattery.Tests;

// Synthetic ratios distinguish precise WGI capacities from XInput grade3=100.
// Source policy: providers/wgi.py, test_wgi_nova2_placeholder.py and
// test_xinput_identity.py. These fixtures never call native WGI or real HID.
public sealed class WgiControllerDiagnosticsRegressionTests
{
    private sealed class Source(ControllerSnapshot snapshot, Action? afterRead = null) : IControllerSnapshotSource
    {
        public Task<ControllerSnapshot> ReadAsync(CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            afterRead?.Invoke();
            return Task.FromResult(snapshot);
        }
    }

    private static WgiReading Report(int remaining = 73, int full = 100, ushort pid = 0x105e,
        string name = "Xbox One Game Controller", string? status = "Discharging", object? rate = null) =>
        new(0x3537, pid, name, true, status, remaining, full, rate);

    private static HidReplayStep Enumerate(ushort vid, params HidDeviceInfo[] infos) =>
        new(HidReplayOperation.Enumerate) { VendorId = vid, Devices = infos };

    private static MockHidTransport NamingOnly(ushort pid = 0x105e) => new([
        Enumerate(0x3537, new HidDeviceInfo("pad"u8.ToArray(), 0x3537, pid, null, 0, null,
            "GameSir G7 PRO", 0xfff0, 0x40, 0)),
        Enumerate(0x045e), Enumerate(0)
    ]);

    [Fact]
    public void RawDiagnosticRetainsOriginalNameIdentityStatusCapacityAndRate()
    {
        var report = Report(name: "  Xbox One Controller  ", status: "Charging", rate: -50);
        Assert.Equal("GameSir controller", report.DisplayName);
        Assert.Equal("'  Xbox One Controller  ' 3537:105e status=Charging remain=73 full=100 rate=-50",
            WindowsGamingInputBattery.Describe(report));
        Assert.Equal(new[] { "[WGI] '  Xbox One Controller  ' 3537:105e status=Charging remain=73 full=100 rate=-50 -> 73% charging" },
            WindowsGamingInputBattery.ReportDiagnostics([report]));
    }

    [Fact]
    public void NoRawReportsHaveAnExplicitNormalDiagnostic()
    {
        Assert.Equal(new[] { "[WGI] no controllers listed" },
            WindowsGamingInputBattery.ReportDiagnostics([]));
    }

    [Theory]
    [InlineData(73, 100, 73)]
    [InlineData(1000, 1000, 100)]
    public async Task GameSir105ePreciseWgiWinsOverGradeThreeWithoutVendorHidQuery(int remaining, int full, int level)
    {
        var hid = NamingOnly();
        var source = new Source(new([new(0, true, 3, 3)], [Report(remaining, full)]));
        var provider = new ControllerProvider(source, hid);
        var reading = Assert.Single(await provider.PollAsync());
        Assert.Equal(("xinput:0", "xinput", "Xbox One Game Controller", level, false, true),
            (reading.Key, reading.Source, reading.Name, reading.Level, reading.Charging, reading.ChargingKnown));
        Assert.Equal("", reading.Approx);
        Assert.Equal("", reading.UiMessage);
        Assert.False(reading.IsCoarseReading);
        Assert.Empty(provider.ReadErrors);
        Assert.Contains($"[WGI] 'Xbox One Game Controller' 3537:105e status=Discharging remain={remaining} full={full} rate=None -> {level}%",
            provider.Diagnostics);
        // FFF0:0040 is deliberately present. Only naming/path enumerations are
        // scripted: any unsupported GameSir command/open/read fails this replay.
        hid.AssertComplete();
    }

    [Fact]
    public async Task ConnectedCoarseFallbackExplainsEmptyWgiWithoutCreatingReadError()
    {
        var hid = NamingOnly();
        var provider = new ControllerProvider(new Source(new([new(0, true, 3, 3)], [])), hid);
        var reading = Assert.Single(await provider.PollAsync());
        Assert.Equal("xinput:0", reading.Key);
        Assert.Equal(100, reading.Level);
        Assert.True(reading.IsCoarseReading);
        Assert.Contains("[WGI] no controllers listed", provider.Diagnostics);
        Assert.Empty(provider.ReadErrors);
        hid.AssertComplete();
    }

    [Theory]
    [InlineData("Xbox One Game Controller", "Xbox One Game Controller")]
    [InlineData("Xbox One Controller", "GameSir controller")]
    [InlineData("HID-compliant game controller", "GameSir controller")]
    [InlineData("GameSir G7 PRO", "GameSir G7 PRO")]
    public async Task DisplayNameNormalizationRemainsExactlyTheSourcePolicyWhileDiagnosticKeepsRawName(string raw, string display)
    {
        var hid = NamingOnly();
        var provider = new ControllerProvider(new Source(new([new(0, true, 3, 3)], [Report(name: raw)])), hid);
        var reading = Assert.Single(await provider.PollAsync());
        Assert.Equal(display, reading.Name);
        Assert.Equal(73, reading.Level);
        Assert.Contains($"[WGI] '{raw}' 3537:105e status=Discharging remain=73 full=100 rate=None -> 73%", provider.Diagnostics);
        hid.AssertComplete();
    }

    [Theory]
    [InlineData(3, 3, 100, "state.approx_grade")]
    [InlineData(1, 3, null, "state.unreported")]
    public async Task Nova1098ExactPlaceholderStaysRejectedDespiteRawDiagnostic(byte type, byte grade, int? level, string message)
    {
        var hid = NamingOnly(0x1098);
        var provider = new ControllerProvider(new Source(new([new(0, true, type, grade)],
            [Report(1000, 1000, 0x1098)])), hid);
        var reading = Assert.Single(await provider.PollAsync());
        Assert.Equal("xinput:0", reading.Key);
        Assert.Equal(level, reading.Level);
        Assert.False(reading.Charging);
        Assert.Equal(message, reading.UiMessage);
        Assert.Equal(type == 3, reading.IsCoarseReading);
        Assert.Contains("[WGI] 'Xbox One Game Controller' 3537:1098 status=Discharging remain=1000 full=1000 rate=None -> no level", provider.Diagnostics);
        Assert.Empty(provider.ReadErrors);
        hid.AssertComplete();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AmbiguousReportsNeverTurnWgiOrderIntoSlotIdentity(bool multipleSlots)
    {
        XInputReading[] slots = multipleSlots ? [new(0, true, 3, 1), new(1, true, 3, 2)] : [new(0, true, 3, 3)];
        var hid = NamingOnly();
        var provider = new ControllerProvider(new Source(new(slots, [Report(), Report(84)])), hid);
        var readings = await provider.PollAsync();
        Assert.Equal(multipleSlots ? new int?[] { 20, 55 } : new int?[] { 100 }, readings.Select(r => r.Level));
        Assert.Equal(multipleSlots ? new[] { "xinput:0", "xinput:1" } : new[] { "xinput:0" }, readings.Select(r => r.Key));
        Assert.All(readings, r => Assert.True(r.IsCoarseReading));
        Assert.Equal(2, provider.Diagnostics.Count(s => s.StartsWith("[WGI] ", StringComparison.Ordinal)));
        Assert.Contains("[XInput] WGI list order is not slot identity; using per-slot battery grades.", provider.Diagnostics);
        Assert.Empty(provider.ReadErrors);
        hid.AssertComplete();
    }

    [Fact]
    public void DiagnosticsKeepEveryRawReportInOrderIncludingInvalidCapacityAndUnknownStatus()
    {
        var valid = Report(status: null);
        var invalid = new WgiReading(0x1234, 0xabcd, "Other pad", false, "Discharging", 101, 100);
        Assert.Equal(new[] {
            "[WGI] 'Xbox One Game Controller' 3537:105e status=None remain=73 full=100 rate=None -> 73%",
            "[WGI] 'Other pad' 1234:abcd status=Discharging remain=101 full=100 rate=None -> no level"
        }, WindowsGamingInputBattery.ReportDiagnostics([valid, invalid]));
    }

    [Fact]
    public async Task CancellationAfterSnapshotReturnsRejectsReadingBeforeHidOrDiagnosticPublication()
    {
        using var cancelled = new CancellationTokenSource();
        var source = new Source(new([new(0, true, 3, 3)], [Report()]), cancelled.Cancel);
        var hid = new MockHidTransport([]);
        var provider = new ControllerProvider(source, hid);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => provider.PollAsync(cancelled.Token));
        Assert.Empty(provider.Diagnostics);
        Assert.Empty(provider.ReadErrors);
        hid.AssertComplete();
    }
}
