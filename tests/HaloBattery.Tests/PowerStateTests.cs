using System.Text.Json.Nodes;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Localization;
using HaloBattery.Tray.Notifications;
using HaloBattery.Tray.Shell;

namespace HaloBattery.Tests;

/// <summary>
/// Port of tests/test_power_state.py (#569): the full and asleep power states, without a tray or
/// hardware. Full is a state of its own: a charging reading at 100 % (or a provider's own charged
/// flag) stops the breathing animation and says "fully charged", while a reading the receiver
/// kept for a device that stopped answering is asleep and never charging.
/// </summary>
public sealed class PowerStateTests
{
    private static readonly Localizer Text = PythonLocaleAdditions.Localizer();

    private static DeviceStatus Status(int level = 100, bool charging = true, bool full = false, bool chargingKnown = true) =>
        new("pulsar:3554fb50", "VGN Dragonfly F1 SE", level, charging, true, "pulsar", Full: full, ChargingKnown: chargingKnown);

    private static DeviceStatus Kept(int level = 100, bool charging = true, bool full = false) =>
        new("pulsar:3554fb50", "VGN Dragonfly F1 SE", level, charging, false, "pulsar", WakeOnInput: true, Full: full, Asleep: true);

    // ---- FullStateTests
    [Fact]
    public void ChargingReadingAt100BecomesFull()
    {
        var got = Status(100, true).WithPowerState();
        Assert.True(got.Full);
        Assert.True(got.Charging); // full is on power: the charging flag stays
        Assert.Equal("100%, fully charged", Text.DeviceState(got));
    }

    [Fact]
    public void ProviderWithAChargedFlagCanSayFullBelow100()
    {
        var got = Status(95, true, full: true).WithPowerState();
        Assert.True(got.Full);
        Assert.Equal("95%, fully charged", Text.DeviceState(got));
    }

    [Fact]
    public void DeviceOffTheChargerIsNeverFull() => Assert.False(Status(100, false).WithPowerState().Full);

    [Fact]
    public void UnknownChargerIsNotTurnedIntoFull() =>
        // ChargingKnown false means the level is a placeholder, not a charge state.
        Assert.False(Status(100, false, chargingKnown: false).WithPowerState().Full);

    [Fact]
    public void AlreadyFullReadingIsLeftAlone()
    {
        var original = Status(100, true, full: true);
        Assert.Same(original, original.WithPowerState());
    }

    [Fact]
    public void FullIconDoesNotBreathe()
    {
        var preferences = new TrayPreferences(new JsonObject { ["animation"] = true });
        var full = preferences.RenderOptions(Status(100, true, full: true), 16, false, .25);
        Assert.Equal(0, full.AnimationPhase); // a full device must show a steady ring
        Assert.True(full.Charging); // and stays green
        Assert.True(full.FullyCharged);
        var charging = preferences.RenderOptions(Status(99, true), 16, false, .25);
        Assert.Equal(.25, charging.AnimationPhase); // still charging below 100 %: keep the animation
        Assert.False(charging.FullyCharged);
    }

    // ---- AsleepStateTests
    [Fact]
    public void RetainedReadingSaysAsleepAndIsNotCharging() =>
        Assert.Equal("64% (last known value, device asleep)", Text.DeviceState(Kept(64, false)));

    [Fact]
    public void AsleepFlagIsSeparateFromOffline() =>
        Assert.False(new DeviceStatus("pulsar:3554fb50", "VGN Dragonfly F1 SE", 64, false, false, "pulsar").Asleep);

    // ---- FullStateLanguageTests
    [Fact]
    public void EveryLanguageSaysFullyChargedInItsOwnWords()
    {
        string english = Text.DeviceState(Status().WithPowerState(), language: "en");
        Assert.Equal(11, Text.Languages.Count);
        foreach (var (code, language) in Text.Languages)
        {
            Assert.True(language.Messages.ContainsKey("state.fully_charged"), code);
            string text = Text.DeviceState(Status().WithPowerState(), language: code);
            Assert.Contains("100", text);
            if (code != "en") Assert.NotEqual(english, text);
        }
    }

    // ---- AsleepPowerStateTests: a kept reading is the device's last level, not a charger report (#109).
    [Fact]
    public void AsleepReadingIsNeitherChargingNorFull()
    {
        var st = Kept(full: true).WithPowerState();
        Assert.Equal((false, false), (st.Charging, st.Full));
        Assert.Equal("100% (last known value, device asleep)", Text.DeviceState(st));
    }

    [Fact]
    public void AsleepReadingWithoutAChargingFlagIsLeftAlone()
    {
        var st = Kept(64, charging: false);
        Assert.Same(st, st.WithPowerState());
    }

    [Fact]
    public void OfflineReadingIsNotCalledFull()
    {
        // switched off on its cable: still on the charger, but not a live 100 %
        var st = new DeviceStatus("logitech:4082", "PRO X", 100, true, false, "logitech").WithPowerState();
        Assert.True(st.Charging);
        Assert.False(st.Full);
    }

    [Fact]
    public void ApplyingItTwiceChangesNothing()
    {
        foreach (var st in new[] { Status(), Status(95, full: true), Status(80), Kept(), Kept(64, false) })
        {
            var once = st.WithPowerState();
            Assert.Same(once, once.WithPowerState());
        }
    }

    // ---- tests/test_edge_state.py SpecificTests additions (#569)
    [Theory]
    [InlineData(100, true, true, true, "left", "100%, fully charged")]
    [InlineData(95, true, true, true, "", "95%, fully charged")]
    [InlineData(100, true, true, false, "", "100%, fully charged (last known value, device asleep)")]
    public void EdgeStateFullyChargedText(int level, bool charging, bool full, bool online, string left, string expected) =>
        Assert.Equal(expected, Text.DeviceState(new DeviceStatus("k", "Device", level, charging, online, Full: full), left));

    // ---- tests/test_more_features.py StatusFileTests.test_full_and_asleep_match_the_tooltip
    [Fact]
    public void StatusFileFullAndAsleepMatchTheTooltip()
    {
        var viper = new DeviceStatus("razer:viper", "Viper", 100, true, true, "razer", Kind: "mouse");
        var kept = new DeviceStatus("razer:viper:2", "Spare", 64, true, false, "razer", Kind: "mouse", WakeOnInput: true, Asleep: true);
        var payload = StatusFileWriter.Build("2.0.0", [viper, kept], new JsonObject(), s => s.Name, s => "mouse", s => 20,
            s => null, s => Text.Describe(s), new DateTimeOffset(2026, 11, 28, 12, 0, 0, TimeSpan.Zero));
        var devices = payload["devices"]!.AsArray().Select(d => d!.AsObject()).ToDictionary(d => d["name"]!.GetValue<string>());
        var full = devices["Viper"]; var spare = devices["Spare"];
        Assert.Equal((true, true, false), (full["charging"]!.GetValue<bool>(), full["full"]!.GetValue<bool>(), full["asleep"]!.GetValue<bool>()));
        Assert.Equal("Viper: 100%, fully charged", full["text"]!.GetValue<string>());
        Assert.Equal((false, false, true, false), (spare["charging"]!.GetValue<bool>(), spare["full"]!.GetValue<bool>(), spare["asleep"]!.GetValue<bool>(), spare["online"]!.GetValue<bool>()));
        Assert.Equal("Spare: 64% (last known value, device asleep)", spare["text"]!.GetValue<string>());
    }

    // ---- halo_battery.pyw check_full (#569): a provider's own charged flag is full below 100 %.
    [Fact]
    public void FullAlertFollowsTheFullFlag()
    {
        var delivered = new List<BatteryNotification>();
        var manager = new BatteryNotificationManager(new NoFullscreen(), delivered.Add, Text);
        var options = new NotificationOptions(Low: 0);
        manager.Process(Status(90, true), options);
        manager.Process(Status(95, true, full: true), options);
        Assert.Equal("full", Assert.Single(delivered).Kind);
        manager.Process(Status(96, true, full: true), options); // stays full: no second alert
        Assert.Single(delivered);
    }

    private sealed class NoFullscreen : IUserNotificationState { public bool FullscreenAppRunning() => false; }
}
