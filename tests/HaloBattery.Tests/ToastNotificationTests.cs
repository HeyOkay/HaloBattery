using System.Text.Json.Nodes;
using HaloBattery.Core.Abstractions;
using HaloBattery.Tray.Notifications;
using HaloBattery.Tray.Shell;

namespace HaloBattery.Tests;

public sealed class ToastNotificationTests : IUserNotificationState
{
    private bool game;
    private long now;
    private readonly List<BatteryNotification> delivered = [];
    private BatteryNotificationManager Create() => new(this, delivered.Add, milliseconds: () => now);
    private static DeviceStatus Mouse(int? level, bool charging = false) => new("key", "Test", level, charging, Kind: "mouse");
    public bool FullscreenAppRunning() => game;

    [Fact]
    public void SleepingMouseDoesNotAnnounceReconnectByDefault()
    {
        var manager = Create();
        now = 16_000;
        manager.Process(Mouse(45), new());
        manager.Forget("key");
        now += 5_000;
        manager.Process(Mouse(45), new());
        now += 5_000;
        manager.FlushHeld(new());
        Assert.Empty(delivered);
        Assert.False(manager.NeedsMaintenance);
    }

    [Fact]
    public void OnlyWarningsShareOneStableShellIdentityPerDevice()
    {
        var manager = Create();
        manager.Process(Mouse(20), new());
        manager.Process(Mouse(5), new());
        manager.Process(Mouse(5, true), new());
        manager.Process(Mouse(100, true), new());
        Assert.Equal(new[] { true, true, false, false }, delivered.Select(n => n.IsWarning));
        var low = BatteryWarningId.ForDevice(delivered[0].DeviceKey);
        Assert.Equal(low, BatteryWarningId.ForDevice(delivered[1].DeviceKey));
        var other = BatteryWarningId.ForDevice("другое устройство " + new string('x', 500));
        Assert.NotEqual(low.Tag, other.Tag);
        Assert.NotEqual(low.Group, other.Group);
        Assert.InRange(other.Tag.Length, 1, 16);
        Assert.InRange(other.Group.Length, 1, 16);
    }

    [Fact]
    public async Task HistoryRemovalWaitsForWritesAndKeepsTheDeviceScopedIdentity()
    {
        var delivered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var removed = new List<BatteryWarningId>();
        var first = HaloBattery.Host.NativeApplication.RemoveWarningAfterAsync(delivered.Task, "headset", removed.Add);
        var second = HaloBattery.Host.NativeApplication.RemoveWarningAfterAsync(first, "mouse", removed.Add);
        Assert.False(first.IsCompleted);
        Assert.False(second.IsCompleted);
        delivered.SetResult();
        await second.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal([BatteryWarningId.ForDevice("headset"), BatteryWarningId.ForDevice("mouse")], removed);
        Assert.Equal("HaloBattery", NativeNotificationState.AppUserModelId);
    }

    [Fact]
    public async Task UnavailableHistoryDoesNotPoisonLaterNotificationWork()
    {
        int calls = 0;
        var failed = HaloBattery.Host.NativeApplication.RemoveWarningAfterAsync(Task.CompletedTask, "headset", _ =>
        {
            calls++;
            throw new UnauthorizedAccessException();
        });
        var next = HaloBattery.Host.NativeApplication.RemoveWarningAfterAsync(failed, "mouse", _ => calls++);
        await next.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(2, calls);
    }

    [Fact]
    public void ConfirmedPowerClearsOnlyItsOwnWarningEvenWhenDisabledOrPercentageIsMissing()
    {
        var cleared = new List<string>();
        var manager = new BatteryNotificationManager(this, delivered.Add, clearWarning: cleared.Add);
        manager.Process(Mouse(18), new());
        manager.Process(Mouse(5), new());
        manager.Process(Mouse(4) with { Key = "other" }, new());
        var muted = new NotificationOptions(Notify: false, ChargingStarted: false);
        manager.Process(Mouse(6, true) with { ChargingKnown = false }, muted);
        manager.Process(Mouse(6, true) with { PollingStale = true }, muted);
        manager.Process(Mouse(6, true) with { Online = false }, muted);
        Assert.Empty(cleared);
        manager.Process(Mouse(null, true), muted);
        Assert.Equal("key", Assert.Single(cleared));
        manager.Process(Mouse(6, true), muted);
        manager.Process(Mouse(100, true), muted);
        Assert.Single(cleared);
        manager.Process(Mouse(4) with { Key = "other" }, new());
        manager.Process(Mouse(4), new());
        manager.Process(Mouse(5, true), muted);
        Assert.Equal(new[] { "key", "key" }, cleared);
        Assert.Equal(new[] { "low", "critical", "critical", "critical" }, delivered.Select(n => n.Kind));
        Assert.Equal("key", delivered[^1].DeviceKey);
    }

    [Fact]
    public void FirstChargingSampleAfterRestartClearsOldHistoryWithoutAlerting()
    {
        var cleared = new List<string>();
        var manager = new BatteryNotificationManager(this, delivered.Add, clearWarning: cleared.Add);
        manager.Process(Mouse(42, true), new());
        manager.Process(Mouse(43, true), new());
        Assert.Equal("key", Assert.Single(cleared));
        Assert.Empty(delivered);
    }

    [Theory]
    [InlineData(2, false, 1, true, false)] // QUNS_BUSY, automatic priority mode
    [InlineData(3, false, 2, true, false)] // Direct3D, alarms only
    [InlineData(5, true, 1, true, false)]  // borderless
    [InlineData(5, false, 1, true, true)]  // desktop DND
    [InlineData(5, false, 2, true, true)]
    [InlineData(4, true, 0, true, true)]   // presentation overrides geometry
    [InlineData(4, true, 1, true, true)]
    [InlineData(1, true, 2, true, true)]   // unavailable desktop
    [InlineData(6, true, 0, true, true)]   // quiet time
    [InlineData(3, true, 1, false, true)]  // no overlay exception
    [InlineData(5, false, null, true, false)]
    [InlineData(5, false, 0, true, false)]
    public void FocusAssistHonorsExplicitGameOverlayOnly(int state, bool coversMonitor, int? mode, bool overlay, bool suppress) =>
        Assert.Equal(suppress, NativeNotificationState.ShouldSuppress(state, coversMonitor, mode, overlay));

    [Fact]
    public void ContactBounceDoesNotEmitOrScheduleInfiniteTicks()
    {
        var manager = Create();
        var options = new NotificationOptions(Connected: true);
        now = 15_000;
        manager.Process(Mouse(50), options);
        now += 1_000;
        manager.FlushHeld(options);
        Assert.Empty(delivered);
        manager.Forget("key");
        manager.Process(Mouse(48), options);
        now += 1_000;
        manager.FlushHeld(options);
        Assert.Empty(delivered);
        manager.Observe(Mouse(47));
        now += 500;
        manager.FlushHeld(options);
        Assert.Equal(47, Assert.Single(delivered).Toast!.BatteryPercent);
        manager.Process(Mouse(47) with { Online = false }, options);
        now += 25;
        manager.Process(Mouse(46), options);
        now += 5_000;
        manager.FlushHeld(options);
        Assert.Single(delivered);
        Assert.False(manager.NeedsMaintenance);
    }

    // PR #928 review: the tray passes a row that is not a new sample only to Observe. A held reading drawn live
    // (Online, PollingPaused: the Audeze Maxwell's grace after a missed answer) between two real readings 17 s apart
    // is no reconnect, and the charging session it interrupts still ends in a Full alert.
    [Fact]
    public void AHeldReadingDrawnLiveIsNoReconnectAndKeepsTheChargingSession()
    {
        var manager = Create();
        var options = new NotificationOptions(Connected: true);
        now = 20_000;
        manager.Process(Mouse(97, true), options);
        now += 2_000;
        manager.FlushHeld(options);
        manager.Observe(Mouse(97) with { PollingPaused = true, ChargingKnown = false });
        now += 17_000;
        manager.Process(Mouse(100, true), options);
        now += 2_000;
        manager.FlushHeld(options);
        Assert.Equal(new[] { "Connected", "Full" }, delivered.Select(n => n.Toast!.EventKind));
    }

    [Fact]
    public void AnOfflinePausedRowStillBreaksTheConnectionAndTheChargingSession()
    {
        // The idle keyboards' paused rows are offline (Online false, PollingPaused): unchanged, a disconnect.
        var manager = Create();
        var options = new NotificationOptions(Connected: true);
        now = 20_000;
        manager.Process(Mouse(97, true), options);
        now += 2_000;
        manager.FlushHeld(options);
        manager.Observe(Mouse(97) with { Online = false, PollingPaused = true, ChargingKnown = false });
        now += 17_000;
        manager.Process(Mouse(100, true), options);
        now += 2_000;
        manager.FlushHeld(options);
        Assert.Equal(new[] { "Connected", "Connected" }, delivered.Select(n => n.Toast!.EventKind));
    }

    // PR #928 review (deferred alerts), the true-disconnect side: a device that is offline when fullscreen ends gets no
    // alert from a reading taken before it left (as before), but the dropped warning was never shown, so the next real
    // reading at the same level warns once instead of being blocked by the latch the deferral set.
    [Theory]
    [InlineData(14, "Low")]
    [InlineData(4, "Critical")]
    public void AWarningDeferredInFullscreenAndDroppedWhileOfflineIsShownAtTheNextRealReading(int level, string kind)
    {
        game = true;
        var manager = Create();
        var options = new NotificationOptions();
        now = 20_000;
        manager.Process(Mouse(level), options);
        Assert.Equal(1, manager.HeldCount);
        manager.Observe(Mouse(level) with { Online = false, Asleep = true, ChargingKnown = false });
        game = false;
        now += 2_000;
        manager.FlushHeld(options);
        Assert.Empty(delivered);
        Assert.Equal(0, manager.HeldCount);
        Assert.False(manager.NeedsMaintenance);
        now += 17_000;
        manager.Process(Mouse(level), options);
        manager.FlushHeld(options);
        var toast = Assert.Single(delivered).Toast!;
        Assert.Equal(kind, toast.EventKind);
        Assert.Equal(level, toast.BatteryPercent);
    }

    [Fact]
    public void AFullDeferredInFullscreenAndDroppedWhileOfflineEndsWithTheChargingSession()
    {
        // Unchanged rule for a true disconnect: it ends the charging session, so a Full confirmed before the device left
        // is dropped when fullscreen ends while it is offline, and a 100 % reading after the reconnect is no completion.
        game = true;
        var manager = Create();
        var options = new NotificationOptions();
        now = 20_000;
        manager.Process(Mouse(97, true), options);
        manager.Process(Mouse(100, true) with { Full = true }, options);
        Assert.Equal(1, manager.HeldCount);
        manager.Observe(Mouse(100) with { Online = false, Asleep = true, ChargingKnown = false });
        game = false;
        manager.FlushHeld(options);
        Assert.Equal(0, manager.HeldCount);
        now += 17_000;
        manager.Process(Mouse(100, true) with { Full = true }, options);
        manager.FlushHeld(options);
        Assert.Empty(delivered);
        Assert.False(manager.NeedsMaintenance);
    }

    [Fact]
    public void APendingConnectedWaitsThroughAHeldLiveRowForTheNextRealReading()
    {
        // The connection debounce ends while the latest row is a held reading drawn live: it is neither a disconnect nor
        // a confirmation, so the Connected alert waits and is shown once at the next real reading.
        var manager = Create();
        var options = new NotificationOptions(Connected: true);
        now = 20_000;
        manager.Process(Mouse(50), options);
        now += 500;
        manager.Observe(Mouse(50) with { PollingPaused = true });
        now += 1_500;
        manager.FlushHeld(options);
        Assert.Empty(delivered);
        Assert.True(manager.NeedsMaintenance);
        now += 15_000;
        manager.Process(Mouse(49), options);
        manager.FlushHeld(options);
        var toast = Assert.Single(delivered).Toast!;
        Assert.Equal("Connected", toast.EventKind);
        Assert.Equal(49, toast.BatteryPercent);
        manager.FlushHeld(options);
        Assert.Single(delivered);
        Assert.False(manager.NeedsMaintenance);
    }

    [Fact]
    public void AVisibleCapsuleStaysOpenThroughAHeldLiveRowAndClosesWhenTheDeviceGoesOffline()
    {
        // The capsule refresh closes a capsule when VisibleState returns null. A held reading drawn live is no disconnect,
        // so a missed answer must not close a visible Low capsule; an offline row still does.
        var manager = Create();
        var options = new NotificationOptions();
        manager.Process(Mouse(14), options);
        Assert.Equal("Low", Assert.Single(delivered).Toast!.EventKind);
        manager.Observe(Mouse(14) with { PollingPaused = true });
        var held = manager.VisibleState("key", options)!;
        Assert.Equal("Low", held.EventKind);
        Assert.Equal(14, held.BatteryPercent);
        manager.Observe(Mouse(14) with { Online = false, Asleep = true, ChargingKnown = false });
        Assert.Null(manager.VisibleState("key", options));
        Assert.Single(delivered);
    }

    [Fact]
    public void MissingReceiverDoesNotDuplicateWarningsDuringDebounce()
    {
        var manager = Create();
        var options = new NotificationOptions(Critical: true);
        manager.Process(Mouse(14), options);
        manager.Forget("key");
        now += 100;
        manager.Process(Mouse(14), options);
        manager.Process(Mouse(5), options);
        manager.Forget("key");
        now += 100;
        manager.Process(Mouse(5), options);
        Assert.Equal(new[] { "Low", "Critical" }, delivered.Select(n => n.Toast!.EventKind));
        manager.Forget("key");
        now += 2_000;
        manager.Process(Mouse(5), options);
        Assert.Equal(3, delivered.Count);
    }

    [Fact]
    public void StartupAndResumeInhibitOnlyConnectionEvents()
    {
        var manager = Create();
        var options = new NotificationOptions(Connected: true);
        now = 14_999;
        manager.Process(Mouse(75), options);
        now += 2_000;
        manager.Process(Mouse(74), options);
        manager.FlushHeld(options);
        Assert.Empty(delivered);
        manager.ResetContinuity();
        now += 14_999;
        manager.Process(Mouse(73), options);
        manager.Process(Mouse(14), options);
        now += 2_000;
        manager.FlushHeld(options);
        Assert.Equal("Low", Assert.Single(delivered).Toast!.EventKind);
    }

    [Fact]
    public void MutingDeviceBeforeDeliveryCancelsOnlyItsConnection()
    {
        var manager = Create();
        var options = new NotificationOptions(Connected: true);
        now = 21_000;
        manager.Process(Mouse(45), options);
        manager.Process(Mouse(null) with { Key = "other", ChargingKnown = false }, options);
        now += 2_000;
        manager.FlushHeld(options with { MuteConnected = key => key == "key" });
        var toast = Assert.Single(delivered).Toast!;
        Assert.Equal("other", toast.DeviceKey);
        Assert.Equal("Connected", toast.EventKind);
        Assert.Null(toast.BatteryPercent);
        Assert.Null(toast.EtaText);
        var edit = DevicePreferenceEditor.Apply(new(), [Mouse(50)], "key", "mute_connected", true);
        Assert.True(edit.Settings["mute_connected"]!["key"]!.GetValue<bool>());
        var clear = DevicePreferenceEditor.Apply(edit.Settings, [Mouse(50)], "key", "mute_connected", false);
        Assert.Empty(clear.Settings["mute_connected"]!.AsObject());
    }

    [Fact]
    public void CriticalAlertsHaveIndependentHysteresisAndNoOverlappingLow()
    {
        var manager = Create();
        var options = new NotificationOptions();
        foreach (int level in new[] { 5, 0, 10, 5, 11, 5, 26, 20, 6, 5 })
            manager.Process(Mouse(level), options);
        Assert.Equal(new[] { "Critical", "Critical", "Low", "Critical" }, delivered.Select(n => n.Toast!.EventKind));
    }

    [Fact]
    public void ChargingEventRequiresRisingEdgeAndNeverEstimatesTimeToFull()
    {
        var manager = Create();
        var options = new NotificationOptions(Estimate: _ => "~ 2h left");
        manager.Process(Mouse(76, true), options);
        manager.Process(Mouse(80), options);
        manager.Process(Mouse(81, true), options);
        manager.Process(Mouse(91, true), options);
        manager.Process(Mouse(99, true) with { Full = true }, options);
        Assert.Equal(new[] { "ChargingStarted", "Full" }, delivered.Select(n => n.Toast!.EventKind));
        Assert.All(delivered, n => Assert.Null(n.Toast!.EtaText));
        Assert.True(delivered[1].Toast!.IsFull);
        Assert.Equal(99, delivered[1].Toast!.BatteryPercent);
    }

    [Fact]
    public void LiveRefreshDoesNotEmitOrRequireStandaloneChargingTrigger()
    {
        var manager = Create();
        var options = new NotificationOptions(ChargingStarted: false, DisplayName: _ => "Custom", Glyph: _ => "headset", Estimate: _ => "~ 5h left");
        manager.Process(Mouse(14), options);
        var toast = Assert.Single(delivered).Toast!;
        Assert.Equal("Custom", toast.DisplayName);
        Assert.Equal("headset", toast.GlyphId);
        Assert.Equal("~ 5h left", toast.EtaText);
        manager.Process(Mouse(14, true), options);
        var updated = manager.VisibleState("key", options)!;
        Assert.Equal("ChargingStarted", updated.EventKind);
        Assert.True(updated.IsCharging);
        Assert.Null(updated.EtaText);
        manager.Process(Mouse(13, true) with { PollingStale = true }, options);
        Assert.Null(manager.VisibleState("key", options));
        Assert.Single(delivered);
    }

    [Fact]
    public void DeferredCriticalSupersedesLowAndCancelsAfterRecovery()
    {
        game = true;
        var manager = Create();
        var options = new NotificationOptions(ChargingStarted: false);
        manager.Process(Mouse(14), options);
        manager.Process(Mouse(5), options);
        manager.Process(Mouse(4), options);
        Assert.Equal(1, manager.HeldCount);
        game = false;
        manager.FlushHeld(options);
        var toast = Assert.Single(delivered).Toast!;
        Assert.Equal(4, toast.BatteryPercent);
        Assert.Equal("Critical", toast.EventKind);
        game = true;
        manager.Process(Mouse(55), options);
        manager.Process(Mouse(3), options);
        manager.Process(Mouse(4, true), options);
        game = false;
        manager.FlushHeld(options);
        Assert.Single(delivered);
        Assert.False(manager.NeedsMaintenance);
    }

    [Fact]
    public void TransportSurvivesJsonRoundtripAndAcceptsLegacyMessages()
    {
        var dto = new BatteryToastEvent("k", "ChargingStarted", "Имя", "keyboard", null, true, true, false,
            null, 1234567L, "Зарядка");
        var envelope = new JsonObject { ["toast"] = dto.ToJson() };
        Assert.Equal(dto, BatteryToastEvent.FromJson(JsonNode.Parse(envelope.ToJsonString())!.AsObject()));
        Assert.Null(BatteryToastEvent.FromJson(new JsonObject()));
    }

    [Fact]
    public void BorderlessWindowMustCoverMonitorIncludingTaskbarOnSecondaryScreen()
    {
        var monitor = new NativeNotificationState.Rect { Left = -1920, Top = 0, Right = 0, Bottom = 1080 };
        var window = monitor;
        Assert.True(NativeNotificationState.Covers(window, monitor));
        window.Bottom -= 48;
        Assert.False(NativeNotificationState.Covers(window, monitor));
    }

    [Fact]
    public void ShellNotificationModeIsOptionalOnOlderVersions()
    {
        Assert.True(NativeNotificationState.ToastMode() is null or 0 or 1 or 2);
    }
}
