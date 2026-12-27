using HaloBattery.Core.Abstractions;
using HaloBattery.Tray.Notifications;
using NSubstitute;

namespace HaloBattery.Tests;

public sealed class NotificationsTests
{
    private static DeviceStatus Device(int? level, bool charging = false) => new("test", "Mouse", level, charging);
    private readonly IUserNotificationState state = Substitute.For<IUserNotificationState>();
    private readonly List<BatteryNotification> delivered = [];
    private BatteryNotificationManager Create() => new(state, delivered.Add);

    [Theory]
    [InlineData(0)] [InlineData(5)] [InlineData(20)]
    public void LowAlertsOnceAndRearmsWithHysteresis(int level)
    {
        var manager = Create(); var options = new NotificationOptions(Critical: false);
        manager.Process(Device(level), options); manager.Process(Device(level), options);
        manager.Process(Device(25), options); manager.Process(Device(level), options);
        Assert.Single(delivered);
        manager.Process(Device(26), options); manager.Process(Device(level), options);
        Assert.Equal(2, delivered.Count);
    }
    [Theory]
    [InlineData(null, true, true)] [InlineData(-1, true, true)] [InlineData(101, true, true)]
    [InlineData(5, false, true)] [InlineData(5, true, false)]
    public void InvalidOrUnknownReadingsCannotAlert(int? level, bool online, bool known)
    {
        Create().Process(Device(level) with { Online = online, ChargingKnown = known }, new());
        Assert.Empty(delivered);
    }
    [Fact]
    public void FullRequiresContinuousPriorChargeAndDoesNotRepeatOnJitter()
    {
        var manager = Create(); var options = new NotificationOptions();
        foreach (int level in new[] { 100, 50, 99, 100, 99, 100 }) manager.Process(Device(level, true), options);
        Assert.Single(delivered); Assert.Equal("full", delivered[0].Kind);
        manager.Process(Device(94, true), options); manager.Process(Device(100), options);
        Assert.Equal(2, delivered.Count);
    }
    [Theory]
    [InlineData("offline")] [InlineData("stale")] [InlineData("missing")] [InlineData("sleep")]
    public void FullChargeCannotCrossContinuityGap(string gap)
    {
        var manager = Create(); var options = new NotificationOptions();
        manager.Process(Device(50, true), options);
        if (gap == "missing") manager.BreakChargeContinuity("test");
        else if (gap == "sleep") manager.ResetContinuity();
        else manager.Process(Device(90) with { Online = gap != "offline", PollingStale = gap == "stale" }, options);
        manager.Process(Device(100), options); Assert.Empty(delivered);
    }
    [Fact]
    public void UnknownOnlineSampleRetainsConfirmedCharge()
    {
        var manager = Create(); var options = new NotificationOptions();
        manager.Process(Device(50, true), options); manager.Process(Device(null), options);
        manager.Process(Device(100) with { ChargingKnown = false }, options);
        manager.Process(Device(100), options); Assert.Single(delivered);
    }
    [Fact]
    public void FullscreenHoldsLatestPerDeviceAndKindThenLocalizesOnDelivery()
    {
        state.FullscreenAppRunning().Returns(true);
        var manager = Create(); var options = new NotificationOptions();
        manager.Process(Device(50, true), options); manager.Process(Device(100, true), options);
        manager.Process(Device(15), options); manager.Process(Device(30), options); manager.Process(Device(12), options);
        Assert.Empty(delivered); Assert.Equal(2, manager.HeldCount);
        state.FullscreenAppRunning().Returns(false);
        manager.FlushHeld(options with { Language = "ru" });
        Assert.Equal(2, delivered.Count); Assert.Equal(0, manager.HeldCount);
        Assert.Contains(delivered, n => n.Kind == "low" && n.Text.Contains("12"));
        Assert.DoesNotContain(delivered, n => n.Title == "Low battery");
    }
    [Fact]
    public void HeldLowIsDroppedAfterChargerAttached()
    {
        state.FullscreenAppRunning().Returns(true);
        var manager = Create(); var options = new NotificationOptions(ChargingStarted: false);
        manager.Process(Device(15), options); manager.Process(Device(16, true), options);
        Assert.Equal(0, manager.HeldCount);
        state.FullscreenAppRunning().Returns(false); manager.FlushHeld(options);
        Assert.Empty(delivered);
    }
    [Fact]
    public void CachedPeerDoesNotBreakChargeButStaleObservationCancelsHeldLow()
    {
        var manager = Create(); var options = new NotificationOptions();
        manager.Process(Device(50, true), options);
        manager.Observe(Device(50, true)); // An unrelated provider completed; this status is cached.
        manager.Process(Device(100), options);
        Assert.Equal("full", Assert.Single(delivered).Kind);
        delivered.Clear(); state.FullscreenAppRunning().Returns(true);
        manager.Process(Device(10), options);
        manager.Observe(Device(10) with { Online = false, PollingStale = true, ChargingKnown = false });
        state.FullscreenAppRunning().Returns(false); manager.FlushHeld(options);
        Assert.Empty(delivered);
    }
    [Fact]
    public void PerDeviceThresholdNameAndChargingResetAreRespected()
    {
        var manager = Create();
        var options = new NotificationOptions(LowFor: _ => 10, DisplayName: _ => "Work mouse");
        manager.Process(Device(15), options); Assert.Empty(delivered);
        manager.Process(Device(10), options); Assert.Contains("Work mouse", Assert.Single(delivered).Text);
        manager.Process(Device(10, true), options); manager.Process(Device(10), options);
        Assert.Equal(new[] { "low", "charging", "low" }, delivered.Select(n => n.Kind));
    }
    [Fact]
    public void ForgetRemovesHeldNotificationsAndDoesNotContaminateOtherDevice()
    {
        state.FullscreenAppRunning().Returns(true);
        var manager = Create(); var options = new NotificationOptions();
        manager.Process(Device(15), options);
        manager.Process(Device(10) with { Key = "second" }, options);
        manager.Forget("test");
        state.FullscreenAppRunning().Returns(false); manager.FlushHeld(options);
        Assert.Equal("second", Assert.Single(delivered).DeviceKey);
    }
    [Fact]
    public void FullAlertSettingOffRetainsStateWithoutDelayedCompletionAlert()
    {
        var manager = Create(); var options = new NotificationOptions(FullAlert: false);
        manager.Process(Device(90, true), options); manager.Process(Device(100), options);
        manager.Process(Device(100), options with { FullAlert = true });
        Assert.Empty(delivered);
    }
    [Fact]
    public void QuietAndNotificationOptionsAreRespected()
    {
        state.FullscreenAppRunning().Returns(true);
        Create().Process(Device(15), new(QuietFullscreen: false)); Assert.Single(delivered);
        delivered.Clear(); Create().Process(Device(15), new(Notify: false)); Assert.Empty(delivered);
        Create().Process(Device(15), new(Low: 0)); Assert.Empty(delivered);
    }
    [Theory]
    [InlineData(1, false)] [InlineData(2, true)] [InlineData(3, true)] [InlineData(4, true)]
    [InlineData(5, false)] [InlineData(6, false)] [InlineData(7, false)]
    public void NotificationStateMatchesPythonFullscreenPolicy(int value, bool expected) =>
        Assert.Equal(expected, NativeNotificationState.IsFullscreenState(value));
}
