using HaloBattery.Core.History;
using HaloBattery.Core.Rendering;
using HaloBattery.Tray.Shell;

namespace HaloBattery.Tests;

public sealed class WidgetOptionsTests
{
    [Fact]
    public void NormalLaunchStillUsesTheExistingProfileResolverAndTrayMode()
    {
        var options = TrayOptions.Parse([]);
        Assert.False(options.TaskbarWidget);
        Assert.False(options.Demo);
        Assert.Null(options.WidgetDemoCount);
        Assert.Null(options.ProfileDirectory);
        Assert.Throws<ArgumentException>(() => TrayOptions.Parse(["--widget-demo"]));
        Assert.Throws<ArgumentException>(() => TrayOptions.Parse(["--widget-size=medium"]));
    }

    [Fact]
    public void WidgetIsolatesLiveAndSyntheticProfilesAndHonorsExplicitPaths()
    {
        var live = TrayOptions.Parse(["--taskbar-widget"]);
        Assert.True(live.TaskbarWidget);
        Assert.False(live.Demo);
        Assert.Equal(20, live.WidgetSizeDip);
        Assert.Equal(Path.Combine(AppContext.BaseDirectory, "OneRingProfile"), live.ProfileDirectory);
        var demo = TrayOptions.Parse(["--widget-demo", "--taskbar-widget"]);
        Assert.True(demo.Demo);
        Assert.Equal(4, demo.WidgetDemoCount);
        Assert.Equal(Path.Combine(AppContext.BaseDirectory, "OneRingDemoProfile"), demo.ProfileDirectory);
        string explicitProfile = Path.Combine(AppContext.BaseDirectory, "Test profile");
        var custom = TrayOptions.Parse(["--taskbar-widget", "--profile-dir", explicitProfile]);
        Assert.Equal(explicitProfile, custom.ProfileDirectory);
    }

    [Theory]
    [InlineData("standard", 16)]
    [InlineData("medium", 20)]
    [InlineData("large", 24)]
    public void NamedSizesUseDeviceIndependentUnits(string name, int expected)
    {
        var options = TrayOptions.Parse(["--widget-size=" + name, "--taskbar-widget"]);
        Assert.Equal(expected, options.WidgetSizeDip);
    }

    [Theory]
    [InlineData("--widget-size")]
    [InlineData("--widget-size=28")]
    [InlineData("--widget-size=32")]
    [InlineData("--widget-size=")]
    [InlineData("--widget-demo=")]
    [InlineData("--widget-demo=13")]
    [InlineData("--widget-demo=-1")]
    [InlineData("--widget-demo=1.5")]
    [InlineData("--widget-demo=2147483648")]
    [InlineData("--taskbar-widget")]
    public void MalformedOptionsAreRejected(string option) =>
        Assert.Throws<ArgumentException>(() => TrayOptions.Parse(["--taskbar-widget", option]));

    [Fact]
    public void ParityPreviewUsesStandardAndFourStaticDevices()
    {
        var options = TrayOptions.Parse(["--taskbar-widget", "--widget-demo=parity"]);
        Assert.True(options.Demo && options.WidgetParity);
        Assert.Equal(16, options.WidgetSizeDip);
        var demo = new DemoProvider(options.WidgetDemoCount, options.WidgetParity);
        Assert.Equal(4, demo.Devices.Count);
        Assert.All(demo.Devices, device => Assert.False(device.Charging));
    }

    [Fact]
    public void DifferentValuesCannotBypassDuplicateDetection()
    {
        Assert.Throws<ArgumentException>(() => TrayOptions.Parse(["--taskbar-widget", "--widget-demo", "--widget-demo=2"]));
        Assert.Throws<ArgumentException>(() => TrayOptions.Parse(["--taskbar-widget", "--widget-size=large", "--widget-size=medium"]));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(4)]
    [InlineData(12)]
    public async Task DemoPollAndDayHistoryShareTheSameDeviceSample(int count)
    {
        var options = TrayOptions.Parse(["--taskbar-widget", $"--widget-demo={count}"]);
        Assert.True(options.Demo);
        var provider = new DemoProvider(options.WidgetDemoCount);
        var devices = await provider.PollAsync();
        var history = new DayHistory();
        const double now = 1_800_000_000;
        provider.SeedDayHistory(history, now);
        Assert.Equal(count, history.DeviceCount);
        Assert.All(devices, device => Assert.Contains(history.TimelineSnapshot(device.Key, now).Bins,
            bin => bin.Observed && bin.Level.HasValue));
        Assert.Equal(count, devices.Count);
        Assert.Equal(count, devices.Select(device => device.Key).Distinct().Count());
        Assert.All(devices, device => Assert.InRange(device.Level!.Value, 0, 100));
        if (count >= 4)
        {
            Assert.Contains(devices, device => device.Charging);
            Assert.Contains(devices, device => device.Level <= 20 && !device.Charging);
        }
    }

    [Fact]
    public void ApplicationEntryRetainsOneStaticLogoAcrossExplorerRecovery()
    {
        // Real owner HWND and leases, fake Shell transport. No registration with Explorer.
        using var logo = SafeHIcon.CreateIndirect(new(16, new byte[16 * 16 * 4]));
        int loads = 0, destroys = 0;
        var calls = new List<TrayShellCall>();
        using (var host = new NativeTrayHost(testNativeShellFactory: (callback, error) =>
            new NativeTrayShell(TrayWindow.CallbackMessage, callback, error,
                call => { calls.Add(call); return true; },
                () => { loads++; return logo.DangerousGetHandle(); },
                _ => destroys++)))
        {
            Assert.True(host.UpdateApplicationIcon("halobattery:idle"));
            Assert.True(host.UpdateApplicationIcon("halobattery:idle"));
            host.ExplorerRestarted();
            Assert.True(SpinWait.SpinUntil(() => host.RegisteredCount == 1, TimeSpan.FromSeconds(4)));
            Assert.Equal("HaloBattery", Assert.Single(host.Entries).Tooltip);
            Assert.Equal(1, host.FrameStats.RetainedHIcons);
            Assert.Equal(0, host.FrameStats.AnimatedIcons);
        }
        Assert.Equal(1, loads);
        Assert.Equal(1, destroys);
        Assert.Equal(2, calls.Count(call => call.Command == 0));
        Assert.All(calls.Where(call => call.Command is 0 or 1), call =>
        {
            Assert.Equal("HaloBattery", call.Tooltip);
            Assert.NotEqual(0, call.Icon);
        });
    }
}
