using System.Text;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Core.Transport;
using HaloBattery.Tests.Golden;
using Xunit.Abstractions;

namespace HaloBattery.Tests;

public sealed class LogitechHidppTests(ITestOutputHelper output)
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task All5414GoldenObservationsExecuteIndependently(bool reverse)
    {
        var records = GoldenCorpus.Load(Path.Combine(AppContext.BaseDirectory, "golden"), ProviderContractTests.FindRepository()).Observations.Where(record => record.Provider == "logitech").ToArray();
        Assert.Equal(5414, records.Length);
        if (reverse) Array.Reverse(records);
        var grouped = await LogitechHidppAdapters.ReplayGroupsAsync(records);
        Assert.Equal(3, grouped.Count);
        var coverage = await new GoldenReplayRunner(new GoldenAdapterRegistry(LogitechHidppAdapters.Create())).ReplayAsync(records.Except(grouped));
        Assert.Equal(0, coverage.Pending);
        Assert.Equal(5414, coverage.Replayed + grouped.Count);
        output.WriteLine($"LOGITECH_HIDPP: {coverage.Replayed} individual + {grouped.Count} grouped = 5414; pending=0; reverse={reverse}");
    }

    [Fact]
    public async Task ConstructionAndUnknownCollectionsNeverPerformIoAndEnumerationIsVendorScoped()
    {
        var bus = new Bus(); var provider = new LogitechProvider(bus, bus.Clock);
        Assert.Equal(0, bus.Enumerations); Assert.Empty(bus.Writes);
        bus.Infos.Add(Info(0xc539, 0xc, 1, "consumer"));
        bus.Infos.Add(Info(0x0b99, 0xff43, 0x202, "unknown-headset"));
        bus.Infos.Add(Info(0xc54d, 0xff43, 0x302, "unsafe-pro-fallback"));
        Assert.Empty(await provider.PollAsync()); Assert.Empty(bus.Opened);
        Assert.Empty(((IDeviceProvider)provider).LegacyKeyAliases);
        Assert.Equal(1, bus.Enumerations);
    }
    [Theory]
    [InlineData(0xc539, "USB Receiver")]
    [InlineData(0xc547, "LIGHTSPEED")]
    [InlineData(0xc52b, "USB Receiver")]
    [InlineData(0xbeef, "Wireless Receiver")]
    // BatteryTray logitech.rs @0d0cb99: any C5xx is a receiver, whatever its product string says.
    [InlineData(0xc500, "Nano")]
    [InlineData(0xc5ff, "Presenter")]
    public async Task ReceiverPollsAllSixSlotsAndEmptySlotsDoNotBecomeAsleep(int pid, string product)
    {
        var bus = Receiver(pid, product); bus.Models["long"][1] = G502();
        var provider = new LogitechProvider(bus, bus.Clock);
        var status = Assert.Single(await provider.PollAsync());
        Assert.Equal(("G502 LIGHTSPEED", 76, false, "mouse", "logitech:C15E09CD"), (status.Name, status.Level, status.Charging, status.Kind, status.Key));
        Assert.Equal(new[] { 1, 2, 3, 4, 5, 6 }, bus.Writes.Where(item => item.Data[2] == 0 && item.Data[3] >> 4 == 1).Select(item => (int)item.Data[1]));
        Assert.DoesNotContain(provider.Diagnostics, line => line.Contains("asleep")); Assert.Equal(bus.Opened.Count, bus.Closed);
    }
    // Just outside the C5xx range a device with a plain product string is a direct one: index 0xFF only.
    [Theory]
    [InlineData(0xc4ff)]
    [InlineData(0xc600)]
    public async Task IdsOutsideTheC5RangeWithoutAReceiverNameAreDirect(int pid)
    {
        var bus = new Bus(); bus.AddPair(pid, "cable", "Gaming Mouse"); bus.Models["cable-long"][255] = G502();
        Assert.Equal(76, Assert.Single(await new LogitechProvider(bus, bus.Clock).PollAsync()).Level);
        Assert.All(bus.Writes, item => Assert.Equal(255, item.Data[1]));
    }
    // BatteryTray logitech.rs @0d0cb99: Logitech webcams (0800-09FF) lock up when asked, so they are never opened.
    [Theory]
    [InlineData(0x0800, false)]
    [InlineData(0x09ff, false)]
    [InlineData(0x07ff, true)]
    [InlineData(0x0a00, true)]
    public async Task WebcamIdsAreNeverOpened(int pid, bool read)
    {
        var bus = new Bus(); bus.AddPair(pid, "cam", "Logitech device"); bus.Models["cam-long"][255] = G502();
        var statuses = await new LogitechProvider(bus, bus.Clock).PollAsync();
        Assert.Equal(read ? 1 : 0, statuses.Count); Assert.Equal(read, bus.Opened.Count > 0);
    }
    // BatteryTray logitech.rs @0d0cb99: a directly connected HID++ 1.0 device answers on index 0x00; when 0xFF
    // says "no device" (error 08) it is asked there. Before, such a device got no icon.
    [Fact]
    public async Task DirectDeviceWithNoDeviceAt255IsAskedOnIndexZero()
    {
        var bus = new Bus(); bus.AddPair(0xc077, "cable", "Gaming Mouse"); bus.Models["cable-long"][0] = new Model { Error = 1, Registers = { [0x0d] = [87, 0, 0x50] } };
        var status = Assert.Single(await new LogitechProvider(bus, bus.Clock).PollAsync());
        Assert.Equal(("logitech:c077:0", 87, true), (status.Key, status.Level, status.Charging));
        Assert.Equal(new[] { 255, 0 }, bus.Writes.Where(item => item.Data[2] == 0 && item.Data[3] >> 4 == 1).Select(item => (int)item.Data[1]));
    }
    // Only "no device" moves the ask: a silent or switched-off 0xFF, a headset and the PRO X3 cable stay on 0xFF.
    [Theory]
    [InlineData(0xc077, "silent")]
    [InlineData(0xc077, "off")]
    [InlineData(0x0a66, "none")]
    [InlineData(0xc0a9, "none")]
    public async Task IndexZeroIsAskedOnlyAfterNoDeviceOnADirectNonHeadset(int pid, string at255)
    {
        var bus = new Bus(); bus.AddPair(pid, "cable", "Gaming Mouse"); bus.Models["cable-long"][0] = G502();
        if (at255 != "none") bus.Models["cable-long"][255] = at255 == "silent" ? new Model { Silent = true } : new Model { Error = 9 };
        Assert.Empty(await new LogitechProvider(bus, bus.Clock).PollAsync());
        Assert.All(bus.Writes, item => Assert.Equal(255, item.Data[1]));
    }
    [Fact]
    public async Task DirectG502XPlusUses255AndKeepsStableIdOnCableWithChargingPreferredInEitherOrder()
    {
        foreach (bool cableFirst in new[] { false, true })
        {
            var bus = Receiver(0xc547); bus.Models["long"][1] = G502();
            var provider = new LogitechProvider(bus, bus.Clock);
            Assert.Equal(76, Assert.Single(await provider.PollAsync()).Level);
            bus.AddPair(0xc095, "cable", "G502 X PLUS"); bus.Models["cable-long"][255] = G502(0x1004, [84, 0, 1]);
            if (cableFirst) bus.Infos.Reverse();
            var status = Assert.Single(await provider.PollAsync());
            Assert.Equal(("logitech:C15E09CD", 84, true, true), (status.Key, status.Level, status.Charging, status.Online));
            Assert.All(bus.Writes.Where(item => item.Path == "cable-long"), item => Assert.Equal(255, item.Data[1]));
            bus.Models["long"][1].Silent = true;
            Assert.True(Assert.Single(await provider.PollAsync()).Charging);
        }
    }
    [Fact]
    public async Task TwoIdenticalReceiversSeparateInstanceAndUnitIdsAndGroupShortLongCollections()
    {
        var bus = new Bus(); bus.AddPair(0xc52b, "a", "USB Receiver", "7&aaaa"); bus.AddPair(0xc52b, "b", "USB Receiver", "7&bbbb");
        bus.Models["a-long"][1] = G502(); bus.Models["b-long"][1] = G502(unit: [1, 2, 3, 4]);
        Assert.Equal(2, LogitechProvider.Collections(bus.Infos).Count);
        Assert.Equal(new[] { "logitech:01020304", "logitech:C15E09CD" }, (await new LogitechProvider(bus, bus.Clock).PollAsync()).Select(status => status.Key).Order());
        bus.Models["a-long"][1] = Battery(); bus.Models["b-long"][1] = Battery();
        Assert.Equal(new[] { "logitech:7&aaaa&0:c52b:1", "logitech:7&bbbb&0:c52b:1" }, (await new LogitechProvider(bus, bus.Clock).PollAsync()).Select(status => status.Key).Order());
    }
    [Theory]
    [InlineData(1, "HID++ 1.0")]
    [InlineData(4, "switched off")]
    [InlineData(9, "switched off")]
    [InlineData(3, "error 03")]
    public async Task PingErrorsAreClassifiedAndOnlyProtocolOneFallsBack(int error, string diagnostic)
    {
        var bus = Receiver(); bus.Models["long"][1] = new Model { Error = error, Registers = { [0x0d] = [87, 0, 0x50] } };
        var provider = new LogitechProvider(bus, bus.Clock); var statuses = await provider.PollAsync();
        if (error == 1) Assert.Equal((87, true), (Assert.Single(statuses).Level, statuses[0].Charging)); else Assert.Empty(statuses);
        Assert.Contains(provider.Diagnostics, line => line.Contains(diagnostic));
        Assert.Equal(error == 1, bus.Writes.Any(item => item.Data[2] == 0x81));
    }
    [Fact]
    public async Task SleepUsesShortRetryAndKeepsLastGreyValueUntil300SecondsOrReceiverDisappears()
    {
        var bus = Receiver(); bus.Models["long"][1] = G502(); var provider = new LogitechProvider(bus, bus.Clock);
        await provider.PollAsync(); bus.Models["long"][1].Silent = true;
        double before = bus.Clock.Now; var sleeping = Assert.Single(await provider.PollAsync()); double first = bus.Clock.Now - before;
        Assert.False(sleeping.Online); Assert.Equal(76, sleeping.Level);
        before = bus.Clock.Now; await provider.PollAsync(); double second = bus.Clock.Now - before;
        Assert.InRange(first, 1.99, 2.01); Assert.InRange(second, .59, .61);
        bus.Clock.Now += 300; Assert.Empty(await provider.PollAsync());
        bus.Models["long"][1].Silent = false; Assert.True(Assert.Single(await provider.PollAsync()).Online);
        bus.Infos.Clear(); Assert.Empty(await provider.PollAsync());
    }
    [Fact]
    public async Task EmptySlotForgetsIdentityBeforeNewDeviceTakesItsPlace()
    {
        var bus = Receiver(); bus.Models["long"][1] = G502(); var provider = new LogitechProvider(bus, bus.Clock);
        Assert.Equal("G502 LIGHTSPEED", Assert.Single(await provider.PollAsync()).Name);
        bus.Models["long"].Clear(); Assert.False(Assert.Single(await provider.PollAsync()).Online);
        bus.Models["long"][1] = G502(unit: [1, 2, 3, 4]); bus.Models["long"][1].Name = "New mouse";
        var statuses = await provider.PollAsync();
        Assert.Contains(statuses, status => status.Name == "New mouse" && status.Key == "logitech:01020304");
        Assert.DoesNotContain(provider.Diagnostics, line => line.Contains("asleep"));
    }
    [Fact]
    public async Task FailedAndPartialIdentityAreNotCachedAndRecoveredUnitRetiresOldFallbackIcon()
    {
        var bus = Receiver(); var model = G502(); bus.Models["long"][1] = model;
        model.Raw[(3, 1)] = "G50"u8.ToArray(); model.Raw[(2, 0)] = [3, 0xc1, 0x5e]; model.MissingNameTail = true;
        var provider = new LogitechProvider(bus, bus.Clock);
        Assert.Equal(("Logitech device", "logitech:c539:1"), StatusIdentity(Assert.Single(await provider.PollAsync())));
        model.Raw.Clear(); model.MissingNameTail = false;
        Assert.Equal(("G502 LIGHTSPEED", "logitech:C15E09CD"), StatusIdentity(Assert.Single(await provider.PollAsync())));
        Assert.Equal(2, bus.NameLengthRequests);
    }
    [Theory]
    [InlineData(0x1001, 0x80)]
    [InlineData(0x1f20, 3)]
    public async Task ChargingVoltageUsesPreviousDischargeOrUnknownAndOnlyVoltageCompleteReports100(int feature, int flags)
    {
        var bus = new Bus(); bus.AddPair(0xc08d, "cable", "G502 LIGHTSPEED");
        var model = G502(feature, [0x10, 0x12, feature == 0x1001 ? (byte)0 : (byte)1]); bus.Models["cable-long"][255] = model;
        var provider = new LogitechProvider(bus, bus.Clock); Assert.Equal(94, Assert.Single(await provider.PollAsync()).Level);
        model.Features[feature] = (6, new() { [0] = [0x10, 0x6a, (byte)flags] });
        var charging = Assert.Single(await provider.PollAsync());
        Assert.Equal((94, true, "state.charging_was"), (charging.Level, charging.Charging, charging.UiMessage)); Assert.Equal(94, charging.UiParams["level"]);
        var unknown = Assert.Single(await new LogitechProvider(bus, bus.Clock).PollAsync()); Assert.Null(unknown.Level); Assert.Equal("state.charging_level_unknown", unknown.UiMessage);
        model.Features[feature] = (6, new() { [0] = [0x10, 0x6a, 0x81] });
        var full = Assert.Single(await provider.PollAsync()); Assert.Equal(100, full.Level); Assert.Equal(feature == 0x1001, full.Charging);
    }
    [Fact]
    public async Task MxErgoChargeCompleteWithLevelZeroShowsFull()
    {
        // #878: an MX Ergo on a Unifying receiver (046d:c52b, slot 2) answered battery status 00 00 03,
        // level 0 with "charge complete", and showed nothing.
        var bus = Receiver(0xc52b, "Cordless Receiver"); var model = Battery(0x1000, [0, 0, 3]); model.Name = "MX Ergo Multi-Device Trackball";
        model.Features[5] = (3, new() { [2] = [3] }); bus.Models["long"][2] = model;
        var status = Assert.Single(await new LogitechProvider(bus, bus.Clock).PollAsync());
        Assert.Equal(("MX Ergo Multi-Device Trackball", (int?)100, true, true), (status.Name, status.Level, status.Charging, status.Online));
    }
    [Fact]
    public async Task BatteryStatusChargingWithLevelZeroUsesTheLevelBeforeOrUnknown()
    {
        var bus = Receiver(0xc52b); var model = Battery(0x1000, [45, 0, 0]); bus.Models["long"][2] = model;
        var provider = new LogitechProvider(bus, bus.Clock); Assert.Equal(45, Assert.Single(await provider.PollAsync()).Level);
        foreach (byte state in new byte[] { 1, 2, 4 })
        {
            model.Features[0x1000] = (6, new() { [0] = [0, 0, state] });
            var charging = Assert.Single(await provider.PollAsync());
            Assert.Equal((45, true, "state.charging_was"), (charging.Level, charging.Charging, charging.UiMessage));
            var unknown = Assert.Single(await new LogitechProvider(bus, bus.Clock).PollAsync());
            Assert.Equal(((int?)null, true, "state.charging_level_unknown"), (unknown.Level, unknown.Charging, unknown.UiMessage));
        }
        model.Features[0x1000] = (6, new() { [0] = [60, 0, 1] });
        var withLevel = Assert.Single(await provider.PollAsync()); Assert.Equal((60, true), (withLevel.Level!.Value, withLevel.Charging));
    }
    [Fact]
    public async Task BatteryStatusChargingWithoutALevelYieldsToAChargeCompleteVoltageReport()
    {
        // PR #879 review: 0x1000 answers 00 00 01 (charging, no level) but 0x1001 has a charge-complete
        // voltage report. Before #878 the voltage gave 100 %; the charging-only status must not hide it.
        var bus = Receiver(0xc52b); var model = Battery(0x1001, [0x10, 0x6a, 0x81]); model.Features[0x1000] = (4, new() { [0] = [0, 0, 1] });
        bus.Models["long"][2] = model;
        var status = Assert.Single(await new LogitechProvider(bus, bus.Clock).PollAsync());
        Assert.Equal(((int?)100, true, ""), (status.Level, status.Charging, status.UiMessage));
    }
    [Fact]
    public async Task BatteryStatusChargingWithoutALevelYieldsToTheRegisterFallback()
    {
        var bus = Receiver(0xc52b); var model = Battery(0x1000, [0, 0, 1]); model.Registers[0x0d] = [75, 0, 0x50];
        bus.Models["long"][2] = model;
        var status = Assert.Single(await new LogitechProvider(bus, bus.Clock).PollAsync());
        Assert.Equal(((int?)75, true), (status.Level, status.Charging));
    }
    [Theory]
    [InlineData(0, 0, 0)]
    [InlineData(0, 0, 5)]
    [InlineData(0, 0, 6)]
    [InlineData(101, 0, 3)]
    public void BatteryStatusWithoutALevelOnBatteryOrOnAFaultGivesNothing(byte level, byte next, byte state)
    {
        var (value, charging, _) = LogitechProvider.ParseBattery(0x1000, [level, next, state]);
        Assert.Null(value); Assert.False(charging);
    }
    [Theory]
    [InlineData(0xc52b, 7, 5, 0x21, 50, true, "Logitech device", "")]
    [InlineData(0xc525, 0x0d, 75, 0x30, 75, false, "Logitech MX Revolution", "mouse")]
    [InlineData(0xc52b, 7, 7, 0x22, 90, true, "Logitech device", "")]
    public async Task RegisterFallbackPreservesApproximationChargingAndMxRevolutionModel(int pid, int register, int raw, int state, int level, bool charging, string name, string kind)
    {
        var bus = Receiver(pid); var model = new Model(); model.Registers[register] = register == 7 ? [(byte)raw, (byte)state] : [(byte)raw, 0, (byte)state]; bus.Models["long"][3] = model;
        var status = Assert.Single(await new LogitechProvider(bus, bus.Clock).PollAsync()); Assert.Equal((level, charging, name, kind), (status.Level, status.Charging, status.Name, status.Kind));
        if (register == 7) { Assert.Equal("state.approx_grade", status.UiMessage); Assert.Equal(level, status.UiParams["level"]); Assert.True(status.IsCoarseReading); }
        Assert.Equal(new[] { 0x0d, 7 }.Take(register == 7 ? 2 : 1), bus.Writes.Where(item => item.Data[2] == 0x81).Select(item => (int)item.Data[3]));
    }
    [Fact]
    public async Task UnifiedBeatsOtherFeaturesAndInvalidReadFallsThroughToStatusAndRegisters()
    {
        var bus = Receiver(); var model = Battery(); bus.Models["long"][1] = model;
        model.Features[0x1004] = (5, new() { [1] = [0, 4, 3] }); model.Features[0x1000] = (4, new() { [0] = [67, 0, 0] });
        var provider = new LogitechProvider(bus, bus.Clock); var status = Assert.Single(await provider.PollAsync());
        Assert.Equal((50, true, "about 50% (good)", "state.approx_grade"), (status.Level, status.Charging, status.Approx, status.UiMessage)); Assert.Equal("good", status.UiParams["grade"]);
        model.Features[0x1004] = (5, new() { [1] = [101, 0, 0] }); Assert.Equal(67, Assert.Single(await provider.PollAsync()).Level);
        model.Features.Clear(); model.Registers[0x0d] = [87, 0, 0x50]; model.Registers[7] = [7, 0, 0]; Assert.Equal(87, Assert.Single(await provider.PollAsync()).Level);
    }
    [Fact]
    public async Task TruncatedBatteryNeverEntersLastOrDischargeCacheAndExistingStatusStaysGrey()
    {
        var bus = Receiver(); var model = G502(); bus.Models["long"][1] = model; model.Raw[(6, 0)] = [0xf, 0x7b];
        var provider = new LogitechProvider(bus, bus.Clock); Assert.Empty(await provider.PollAsync());
        model.Raw.Clear(); Assert.Equal(76, Assert.Single(await provider.PollAsync()).Level);
        model.Raw[(6, 0)] = [0xf, 0x7b]; var grey = Assert.Single(await provider.PollAsync()); Assert.Equal(76, grey.Level); Assert.False(grey.Online);
        model.Raw.Clear(); model.Features[0x1001] = (6, new() { [0] = [0x10, 0x6a, 0x80] }); Assert.Equal(76, Assert.Single(await provider.PollAsync()).Level);
    }
    [Fact]
    public async Task TruncatedRegisterStatusAndChargingOnlyRepliesNeverBecomeReadings()
    {
        var bus = Receiver(0xc52b); var model = new Model { Error = 1 }; model.Registers[0x0d] = [87, 0, 0x50]; bus.Models["long"][3] = model;
        model.TruncatedRegister = true; var provider = new LogitechProvider(bus, bus.Clock); Assert.Empty(await provider.PollAsync());
        model.TruncatedRegister = false; Assert.Equal(87, Assert.Single(await provider.PollAsync()).Level);
        model.TruncatedRegister = true; Assert.False(Assert.Single(await provider.PollAsync()).Online);
        model.TruncatedRegister = false; model.Registers.Clear(); model.Registers[7] = [0, 0x21]; Assert.Empty(await new LogitechProvider(bus, bus.Clock).PollAsync());
    }
    [Fact]
    public async Task ForeignAndLateFeatureAndRegisterErrorsAreIgnoredAndOwn20ErrorReturnsImmediately()
    {
        var bus = Receiver(); var model = G502(); bus.Models["long"][1] = model; bus.LateReply = true;
        bus.Queue("short", [0x10, 1, 0x8f, 0, 0x13, 9, 0]); bus.Queue("long", [0x11, 1, 0xff, 0, 0x13, 9]);
        Assert.Equal(76, Assert.Single(await new LogitechProvider(bus, bus.Clock).PollAsync()).Level);
        model.Features.Clear(); model.Registers[0x0d] = [87, 0, 0x50]; model.RegisterNoise = true;
        Assert.Equal(87, Assert.Single(await new LogitechProvider(bus, bus.Clock).PollAsync()).Level);
        model.Registers.Clear(); model.RegisterErrorForm = 0xff;
        double before = bus.Clock.Now; Assert.Empty(await new LogitechProvider(bus, bus.Clock).PollAsync()); Assert.InRange(bus.Clock.Now - before, 0, .049);
    }
    [Theory]
    [InlineData(0x0a87, "Logitech G935")]
    [InlineData(0x0aba, "Logitech G PRO X")]
    [InlineData(0x0afb, "Logitech G PRO X 2")]
    public async Task KnownHeadsetUsesAdcAndInactiveOrDisconnectedDoesNotInventLevel(int pid, string name)
    {
        var bus = new Bus(); bus.AddLong(pid, "headset", 0xff43, 0x202); var model = Battery(0x1f20, [0xf, 0x7b, 3]); bus.Models["headset"][255] = model;
        var provider = new LogitechProvider(bus, bus.Clock); var status = Assert.Single(await provider.PollAsync()); Assert.Equal((name, "headset", true, (int?)null), (status.Name, status.Kind, status.Charging, status.Level));
        model.Features[0x1f20] = (6, new() { [0] = [0xf, 0x7b, 0] }); Assert.Empty(await new LogitechProvider(bus, bus.Clock).PollAsync());
        model.Features[0x1f20] = (6, new() { [0] = null }); var inactive = new LogitechProvider(bus, bus.Clock); Assert.Empty(await inactive.PollAsync()); Assert.Contains(inactive.Diagnostics, line => line.Contains("inactive"));
    }
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task G535LongOnlyReadsCalibratedChargeRegisterBeforePingAndTriesAlternativeCollection(bool useAlternative)
    {
        var bus = new Bus(); bus.AddLong(0x0ac4, "consumer", 0xc, 1);
        var model = new Model { HeadsetOnly = true, HeadsetReply = useAlternative ? null : [0xf, 0x4c, 3] }; bus.Models["consumer"][255] = model;
        if (useAlternative) { bus.AddLong(0x0ac4, "alt", 0xff43, 0x202); bus.Models["alt"][255] = new Model { HeadsetOnly = true, HeadsetReply = [0xf, 0x4c, 3] }; }
        var status = Assert.Single(await new LogitechProvider(bus, bus.Clock).PollAsync()); Assert.Equal((64, true, "Logitech G535", "headset"), (status.Level, status.Charging, status.Name, status.Kind));
        Assert.Equal(useAlternative ? 2 : 1, bus.Writes.Count); Assert.All(bus.Writes, item => Assert.Equal(new byte[] { 0x11, 255, 5, 0x0d }, item.Data[..4])); Assert.Equal(bus.Opened.Count, bus.Closed);
    }
    [Fact]
    public async Task G535AlternateCollectionThatDoesNotOpenFailsTheReceiver()
    {
        // providers/logitech.py _Channel.read_headset_register (#653): the failed open is recorded and
        // the write to the collection that did not open fails, after the consumer collection's write.
        var bus = new Bus(); bus.AddLong(0x0ac4, "consumer", 0xc, 1); bus.AddLong(0x0ac4, "alt", 0xff43, 0x202);
        bus.Models["consumer"][255] = new Model { HeadsetOnly = true, HeadsetReply = [0xf, 0x4c, 3] };
        bus.Failures["alt"] = "open";
        var provider = new LogitechProvider(bus, bus.Clock);
        Assert.Empty(await provider.PollAsync());
        Assert.Equal(new[] { "consumer" }, bus.Writes.Select(item => item.Path));
        Assert.Contains(provider.Diagnostics, line => line.Contains("open_path collection=alternate Win32Exception errno=87"));
        Assert.Contains(provider.Diagnostics, line => line.Contains("write collection=alternate ArgumentException errno=None"));
        Assert.Equal(bus.Opened.Count, bus.Closed);
    }
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Ff00WinsAndProX3FallbackIsRestrictedIndependentOfEnumerationOrder(bool reverse)
    {
        var infos = new[] { Info(0xc54f, 0xff43, 0x302, "pro"), Info(0xc54f, 0xff00, 2, "native"), Info(0xc54f, 0xff43, 0x301, "short"), Info(0xc54d, 0xff43, 0x302, "excluded"), Info(0xc0a9, 0xff43, 0x302, "cabled"), Info(0x0ac4, 0xc, 1, "consumer"), Info(0x0ac4, 0xff00, 2, "headset-native") };
        if (reverse) Array.Reverse(infos);
        var groups = LogitechProvider.Collections(infos);
        Assert.Equal("native", Encoding.ASCII.GetString(groups[(0xc54f, "")][2])); Assert.Equal("short", Encoding.ASCII.GetString(groups[(0xc54f, "")][1]));
        Assert.False(groups.ContainsKey((0xc54d, ""))); Assert.Equal("cabled", Encoding.ASCII.GetString(groups[(0xc0a9, "")][2])); Assert.Equal("headset-native", Encoding.ASCII.GetString(groups[(0x0ac4, "")][2]));
    }
    [Fact]
    public async Task DisappearanceAndOpenErrorsCloseAllAcquiredHandlesWithoutFakeResult()
    {
        var bus = Receiver(); bus.Models["long"][1] = G502(); bus.FailRead = true;
        Assert.Empty(await new LogitechProvider(bus, bus.Clock).PollAsync()); Assert.Equal(2, bus.Closed);
        // #653: a short collection that does not open now fails this receiver's reading.
        bus.FailRead = false; bus.FailShortOpen = true; var provider = new LogitechProvider(bus, bus.Clock);
        Assert.Empty(await provider.PollAsync());
        Assert.Equal(3, bus.Closed);
        Assert.Contains(provider.Diagnostics, line => line.Contains("open_path collection=short IOException errno=None"));
        Assert.DoesNotContain(provider.Diagnostics, line => line.Contains("gone"));
        bus.FailLongOpen = true; Assert.Empty(await new LogitechProvider(bus, bus.Clock).PollAsync()); Assert.Equal(3, bus.Closed);
    }
    [Fact]
    public async Task CancellationDisposesChannelAndDoesNotConvertCancellationToOfflineResults()
    {
        var bus = Receiver(); bus.Models["long"][1] = new Model { Silent = true };
        using var cancel = new CancellationTokenSource(); bus.Clock.OnDelay = cancel.Cancel;
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new LogitechProvider(bus, bus.Clock).PollAsync(cancel.Token)); Assert.Equal(2, bus.Closed);
    }

    // tests/test_logitech_isolation.py LogitechIsolationTests (#653): a G733 headset and a PRO X3
    // receiver; an I/O failure on one physical receiver leaves the other's reading fresh.
    private static Bus Isolation(out Model headset, out Model mouse)
    {
        var bus = new Bus();
        bus.AddCollections(0x0ab5, "g-short", 0xff00, 1, "g-long", 0xff43, 0x202);
        bus.AddCollections(0xc54f, "x-short", 0xff43, 0x301, "x-long", 0xff43, 0x302, "USB Receiver");
        headset = Battery(0x1f20, [0x0f, 0x7b, 1]); bus.Models["g-long"][255] = headset;
        mouse = Battery(0x1000, [41, 0, 0]); bus.Models["x-long"][1] = mouse;
        return bus;
    }
    private const string HeadsetKey = "logitech:0ab5:255", MouseKey = "logitech:c54f:1";
    private static void AssertIsolated(IReadOnlyList<DeviceStatus> statuses, string failed, string live, int level)
    {
        var values = statuses.ToDictionary(status => status.Key);
        Assert.Equal(2, values.Count);
        Assert.True(values[failed].PollingStale); Assert.False(values[failed].Online); Assert.False(values[failed].ChargingKnown); Assert.False(values[failed].Charging);
        Assert.Equal(level, values[live].Level); Assert.True(values[live].Online); Assert.False(values[live].PollingStale);
    }
    [Fact]
    public async Task G733Errno87DoesNotDiscardProX3AndRecovers()
    {
        var bus = Isolation(out _, out var mouse); var provider = new LogitechProvider(bus, bus.Clock);
        Assert.All(await provider.PollAsync(), status => Assert.True(status.Online));
        bus.Failures["g-long"] = "write"; mouse.Features[0x1000] = (6, new() { [0] = [42, 0, 0] });
        AssertIsolated(await provider.PollAsync(), HeadsetKey, MouseKey, 42);
        string diagnostics = string.Join("\n", provider.Diagnostics);
        Assert.Contains("pid=0ab5", diagnostics); Assert.Contains("write collection=long", diagnostics); Assert.Contains("errno=87", diagnostics);
        Assert.Contains("device readings discarded; cached values are stale", diagnostics);
        Assert.DoesNotContain("private-path-and-serial", diagnostics); Assert.DoesNotContain("g-long", diagnostics);
        Assert.Equal(bus.Opened.Count, bus.Closed);
        bus.Failures.Clear();
        var recovered = await provider.PollAsync();
        Assert.Equal(2, recovered.Count); Assert.All(recovered, status => Assert.True(status.Online && !status.PollingStale));
    }
    [Fact]
    public async Task ReverseIsolationPreservesHeadset()
    {
        var bus = Isolation(out _, out _); var provider = new LogitechProvider(bus, bus.Clock);
        var headset = (await provider.PollAsync()).Single(status => status.Key == HeadsetKey);
        bus.Failures["x-long"] = "write";
        AssertIsolated(await provider.PollAsync(), MouseKey, HeadsetKey, headset.Level!.Value);
    }
    [Theory]
    [InlineData("g-long", "open", true)]
    [InlineData("g-short", "open", true)]
    [InlineData("g-long", "read", true)]
    [InlineData("g-long", "close", true)]
    [InlineData("x-short", "read", false)]
    public async Task OpenShortReadAndCloseFailuresAreContained(string path, string operation, bool headsetFails)
    {
        var bus = Isolation(out _, out _); var provider = new LogitechProvider(bus, bus.Clock);
        var first = (await provider.PollAsync()).ToDictionary(status => status.Key);
        bus.Failures[path] = operation;
        var statuses = await provider.PollAsync();
        if (headsetFails) AssertIsolated(statuses, HeadsetKey, MouseKey, 41);
        else AssertIsolated(statuses, MouseKey, HeadsetKey, first[HeadsetKey].Level!.Value);
        Assert.Contains(provider.Diagnostics, line => line.Contains($"{(operation == "open" ? "open_path" : operation)} collection={(path.EndsWith("short", StringComparison.Ordinal) ? "short" : "long")} Win32Exception errno=87"));
    }
    [Fact]
    public async Task OfflineReplyIsNotATransportFailure()
    {
        var bus = Isolation(out var headset, out _); var provider = new LogitechProvider(bus, bus.Clock);
        await provider.PollAsync();
        headset.Error = 9;
        var values = (await provider.PollAsync()).ToDictionary(status => status.Key);
        Assert.False(values[HeadsetKey].Online); Assert.False(values[HeadsetKey].PollingStale);
        Assert.True(values[MouseKey].Online);
    }
    [Fact]
    public async Task FailureBeforeFirstReadDoesNotInventHeadset()
    {
        var bus = Isolation(out _, out _); bus.Failures["g-long"] = "write";
        var status = Assert.Single(await new LogitechProvider(bus, bus.Clock).PollAsync());
        Assert.Equal(MouseKey, status.Key); Assert.True(status.Online);
    }
    [Fact]
    public async Task EnumerationFailureIsGlobal()
    {
        var bus = Isolation(out _, out _); var provider = new LogitechProvider(bus, bus.Clock);
        await provider.PollAsync();
        bus.EnumerationError = new IOException("enumeration failed");
        await Assert.ThrowsAsync<IOException>(() => provider.PollAsync());
        Assert.Contains("[Logitech] enumeration failed", provider.Diagnostics);
    }
    [Fact]
    public async Task TimeoutIsGlobal()
    {
        var bus = Isolation(out _, out _); var provider = new LogitechProvider(bus, bus.Clock);
        await provider.PollAsync();
        bus.Failures["g-long"] = "timeout";
        await Assert.ThrowsAsync<TimeoutException>(() => provider.PollAsync());
        Assert.Equal(bus.Opened.Count, bus.Closed);
    }
    [Fact]
    public async Task FailedCacheExpiresWithoutRefreshingTimestamp()
    {
        var bus = Isolation(out _, out _); var provider = new LogitechProvider(bus, bus.Clock);
        await provider.PollAsync();
        bus.Failures["g-long"] = "write";
        bus.Clock.Now += 200;
        Assert.Contains(await provider.PollAsync(), status => status.Key == HeadsetKey && status.PollingStale);
        bus.Clock.Now += LogitechProvider.AsleepKeep - 200 + 1;
        Assert.DoesNotContain(await provider.PollAsync(), status => status.Key == HeadsetKey);
    }
    [Fact]
    public async Task TwoReceiversWithSamePidAreIndependent()
    {
        var bus = Isolation(out _, out _);
        bus.AddCollections(0x0ab5, "hid#model#other&0000", 0xff00, 1, "hid#model#other&0001", 0xff43, 0x202);
        bus.Models["hid#model#other&0001"][255] = Battery(0x1000, [55, 0, 0]);
        var provider = new LogitechProvider(bus, bus.Clock);
        Assert.Equal(3, (await provider.PollAsync()).Count);
        bus.Failures["g-long"] = "write";
        var statuses = await provider.PollAsync();
        var other = Assert.Single(statuses, status => status.Level == 55);
        Assert.True(other.Online); Assert.False(other.PollingStale);
        Assert.Equal(2, statuses.Count(status => status.Online && !status.PollingStale));
        Assert.Single(statuses, status => status.PollingStale);
    }
    [Fact]
    public async Task CloseFailureRollsBackSlotKeyAndDischargeCache()
    {
        var bus = Isolation(out var headset, out _); var provider = new LogitechProvider(bus, bus.Clock);
        var before = (await provider.PollAsync()).Single(status => status.Key == HeadsetKey);
        // A unit id moves the headset to another key, which drops the old key's kept
        // reading; a failed close must not commit that.
        headset.Features[3] = (2, new() { [0] = [1, 1, 2, 3, 4] });
        bus.Failures["g-long"] = "close";
        var failed = Assert.Single(await provider.PollAsync(), status => status.Kind == "headset");
        Assert.Equal(HeadsetKey, failed.Key); Assert.True(failed.PollingStale); Assert.Equal(before.Level, failed.Level);

        bus = Isolation(out headset, out _); provider = new LogitechProvider(bus, bus.Clock);
        before = (await provider.PollAsync()).Single(status => status.Key == HeadsetKey);
        headset.Features[0x1f20] = (6, new() { [0] = [0x10, 0, 1] }); // a higher discharge level, not committed
        bus.Failures["g-long"] = "close";
        Assert.True((await provider.PollAsync()).Single(status => status.Key == HeadsetKey).PollingStale);
        bus.Failures.Clear(); headset.Features[0x1f20] = (6, new() { [0] = [0x10, 0x6a, 3] });
        var charging = (await provider.PollAsync()).Single(status => status.Key == HeadsetKey);
        Assert.Equal((before.Level, true, "state.charging_was"), (charging.Level, charging.Charging, charging.UiMessage));
    }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task ATimeoutOrCancellationEscapingAReceiverRollsBackItsCaches(bool cancel)
    {
        var bus = Isolation(out _, out var mouse); var provider = new LogitechProvider(bus, bus.Clock);
        var before = (await provider.PollAsync()).Single(status => status.Key == MouseKey);
        // Slot 1 reports a unit id, which moves the mouse to another key and drops MouseKey's
        // kept reading; then slot 2's request escapes the receiver. Nothing of that may stick.
        mouse.Features[3] = (2, new() { [0] = [1, 1, 2, 3, 4] });
        using var source = new CancellationTokenSource();
        bus.BeforeWrite = (path, data) =>
        {
            if (path != "x-long" || data[1] != 2) return;
            if (!cancel) throw new TimeoutException("deadline");
            source.Cancel(); throw new OperationCanceledException(source.Token);
        };
        if (cancel) await Assert.ThrowsAnyAsync<OperationCanceledException>(() => provider.PollAsync(source.Token));
        else await Assert.ThrowsAsync<TimeoutException>(() => provider.PollAsync());
        bus.BeforeWrite = null; mouse.Features.Remove(3); mouse.Silent = true;
        var kept = Assert.Single(await provider.PollAsync(), status => status.Kind != "headset");
        Assert.Equal((MouseKey, before.Level, false), (kept.Key, kept.Level, kept.Online));
    }

    [Fact]
    public async Task IncompletePingNeverMarksSlotAwakeAndValidPingRestoresLongTimeout()
    {
        var bus = new Bus(); var provider = new LogitechProvider(bus, bus.Clock);
        using var channel = new PingChannel();
        foreach (byte[]? payload in new byte[]?[] { null, [], [4], [4, 2] })
        {
            channel.Reply = payload;
            Assert.False(await provider.PingAsync(channel, 0xc539, "", 1));
            Assert.Contains(provider.Diagnostics, line => line.Contains("asleep"));
        }
        Assert.Equal(.6, channel.LastTimeout);
        channel.Reply = [4, 2, 0]; Assert.True(await provider.PingAsync(channel, 0xc539, "", 1)); Assert.Equal(.6, channel.LastTimeout);
        Assert.True(await provider.PingAsync(channel, 0xc539, "", 1)); Assert.Equal(2, channel.LastTimeout);
    }
    private sealed class PingChannel() : LogitechHidppChannel(new LogitechHidppAdapters.EmptyDevice())
    {
        public byte[]? Reply;
        public double LastTimeout;
        public override Task<byte[]?> RequestAsync(int index, int feature, int function, byte[]? parameters = null, double timeout = LogitechProvider.Timeout, CancellationToken cancellationToken = default)
        {
            Assert.Equal((1, 0, 1), (index, feature, function)); LastTimeout = timeout; return Task.FromResult(Reply);
        }
    }

    private static (string Name, string Key) StatusIdentity(DeviceStatus status) => (status.Name, status.Key);
    private static HidDeviceInfo Info(int pid, int page, int usage, string path, string product = "") => new(Encoding.ASCII.GetBytes(path), 0x046d, (ushort)pid, "", 0, null, product, (ushort)page, (ushort)usage, 2);
    private static Bus Receiver(int pid = 0xc539, string product = "USB Receiver")
    {
        var bus = new Bus(); bus.AddPair(pid, "", product); return bus;
    }
    private static Model Battery(int feature = 0x1001, byte[]? parameters = null) => new() { Features = { [feature] = (6, new() { [feature == 0x1004 ? 1 : 0] = parameters ?? [0xf, 0x7b, 0] }) } };
    private static Model G502(int feature = 0x1001, byte[]? parameters = null, byte[]? unit = null)
    {
        var model = Battery(feature, parameters); model.Name = "G502 LIGHTSPEED";
        model.Features[5] = (3, new() { [2] = [3] }); model.Features[3] = (2, new() { [0] = [3, ..unit ?? [0xc1, 0x5e, 9, 0xcd]] }); return model;
    }
    private sealed class Model
    {
        public Dictionary<int, (int Index, Dictionary<int, byte[]?> Functions)> Features = [];
        public Dictionary<int, byte[]> Registers = [];
        public Dictionary<(int Feature, int Function), byte[]> Raw = [];
        public string? Name;
        public int? Error;
        public bool Silent, HeadsetOnly, MissingNameTail, TruncatedRegister, RegisterNoise;
        public byte[]? HeadsetReply;
        public byte RegisterErrorForm = 0x8f;
    }
    private sealed class FakeClock : IClock
    {
        public double Now = 1000;
        public Action? OnDelay;
        public double UnixSeconds => Now;
        public ValueTask DelayAsync(TimeSpan delay, CancellationToken cancellationToken = default) { cancellationToken.ThrowIfCancellationRequested(); Now += delay.TotalSeconds; OnDelay?.Invoke(); return ValueTask.CompletedTask; }
    }
    // Independent wire responder adapted from Python FakeBus: requests are decoded
    // from literal protocol selectors, never from production constants/Expected.
    private sealed class Bus : IHidTransport
    {
        public readonly FakeClock Clock = new();
        public readonly List<HidDeviceInfo> Infos = [];
        public readonly Dictionary<string, Dictionary<int, Model>> Models = [];
        private readonly Dictionary<string, string> owners = [];
        private readonly Dictionary<string, string> shorts = [];
        private readonly Dictionary<string, Queue<byte[]>> queues = [];
        private readonly Dictionary<string, string> aliases = [];
        public readonly List<(string Path, byte[] Data)> Writes = [];
        public readonly List<string> Opened = [];
        public int Closed, Enumerations, NameLengthRequests;
        public bool FailRead, FailShortOpen, FailLongOpen, LateReply;
        private int? previousSoftware;
        public void AddPair(int pid, string prefix, string product, string? instance = null)
        {
            string sh = prefix.Length == 0 ? "short" : prefix + "-short", lp = prefix.Length == 0 ? "long" : prefix + "-long";
            string Path(string key, int col) => instance is null ? key : $"\\?\\HID#VID_046D&PID_{pid:X4}&MI_02&Col0{col + 1}#{instance}&0&000{col}#{{4d1e55b2-f16f-11cf-88cb-001111000030}}";
            string sp = Path(sh, 0), ll = Path(lp, 1); aliases[sp] = sh; aliases[ll] = lp;
            Infos.Add(Info(pid, 0xff00, 1, sp, product)); Infos.Add(Info(pid, 0xff00, 2, ll, product));
            Models[lp] = []; owners[sh] = lp; shorts[lp] = sh;
        }
        public void AddLong(int pid, string path, int page, int usage) { Infos.Add(Info(pid, page, usage, path)); Models[path] = []; }
        // tests/test_logitech_isolation.py: a short and a long collection with their own usages.
        public void AddCollections(int pid, string shortPath, int shortPage, int shortUsage, string longPath, int longPage, int longUsage, string product = "")
        {
            Infos.Add(Info(pid, shortPage, shortUsage, shortPath, product)); Infos.Add(Info(pid, longPage, longUsage, longPath, product));
            Models[longPath] = []; owners[shortPath] = longPath; shorts[longPath] = shortPath;
        }
        // path -> "open" / "write" / "read" / "close" / "timeout": that operation fails like a native error 87.
        public readonly Dictionary<string, string> Failures = [];
        public Action<string, byte[]>? BeforeWrite;
        public Exception? EnumerationError;
        private void Fail(string path, string operation)
        {
            if (!Failures.TryGetValue(path, out var failure)) return;
            if (failure == "timeout" && operation == "write") throw new TimeoutException("deadline");
            if (failure == operation) throw new System.ComponentModel.Win32Exception(87, "private-path-and-serial");
        }
        public IReadOnlyList<HidDeviceInfo> Enumerate(ushort vendorId = 0, ushort productId = 0) { Assert.Equal(0x046d, vendorId); Assert.Equal(0, productId); Enumerations++; if (EnumerationError is not null) throw EnumerationError; return Infos.ToArray(); }
        public IHidDevice OpenPath(byte[] path)
        {
            string text = Encoding.ASCII.GetString(path); string key = aliases.GetValueOrDefault(text, text);
            if (FailLongOpen || FailShortOpen && owners.ContainsKey(key)) throw new IOException("gone");
            Fail(key, "open");
            Opened.Add(key); return new Handle(this, key);
        }
        public void Queue(string path, byte[] frame) { if (!queues.TryGetValue(path, out var queue)) queues[path] = queue = new(); queue.Enqueue(frame); }
        private void Reply(string path, int index, int feature, int function, byte[] payload) => Queue(path, [(byte)0x11, (byte)index, (byte)feature, (byte)function, ..payload, ..new byte[Math.Max(0, 16 - payload.Length)]]);
        private void Error(string path, int index, int feature, int function, int error)
        {
            if (shorts.TryGetValue(path, out var sh)) Queue(sh, [0x10, (byte)index, 0x8f, (byte)feature, (byte)function, (byte)error, 0]);
            else Queue(path, [0x11, (byte)index, 0xff, (byte)feature, (byte)function, (byte)error, ..new byte[14]]);
        }
        private int Write(string path, byte[] data)
        {
            Writes.Add((path, data)); string owner = owners.GetValueOrDefault(path, path);
            int index = data[1], feature = data[2], fn = data[3];
            var model = Models.GetValueOrDefault(owner)?.GetValueOrDefault(index);
            if (feature == 5 && model is { HeadsetOnly: true }) { if (!model.Silent && model.HeadsetReply is { } reply) Queue(owner, [0x10, (byte)index, 5, (byte)fn, ..reply]); return data.Length; }
            if (feature == 0x81)
            {
                Assert.True(owners.ContainsKey(path)); Assert.Equal(7, data.Length);
                if (model is { Silent: true }) return data.Length;
                if (model is { RegisterNoise: true }) Queue(path, [0x10, (byte)index, 0x8f, 0x81, 5, 1, 0]);
                if (model is not null && model.Registers.TryGetValue(fn, out var payload))
                {
                    if (model.TruncatedRegister) { Queue(path, [0x10, (byte)index, 0x81, (byte)fn, payload[0]]); Queue(path, [0x10, (byte)index, 0x8f, 0x81, (byte)fn, 2, 0]); }
                    else Queue(path, [0x10, (byte)index, 0x81, (byte)fn, ..payload, ..new byte[Math.Max(0, 3 - payload.Length)]]);
                }
                else Queue(path, [0x10, (byte)index, model?.RegisterErrorForm ?? 0x8f, 0x81, (byte)fn, 2, 0]);
                return data.Length;
            }
            Assert.False(owners.ContainsKey(path)); Assert.Equal(20, data.Length);
            var previous = previousSoftware; previousSoftware = fn & 15;
            if (LateReply && feature == 0 && fn >> 4 == 0 && previous is not null) Reply(path, index, 0, previous.Value, [9]);
            if (model is null) { Error(path, index, feature, fn, 8); return data.Length; }
            if (model.Silent) return data.Length;
            if (model.Error is { } error) { Error(path, index, feature, fn, error); return data.Length; }
            int function = fn >> 4;
            if (feature == 0) { Reply(path, index, 0, fn, function == 1 ? [4, 2, 0] : [(byte)model.Features.GetValueOrDefault(data[4] * 256 + data[5]).Index]); return data.Length; }
            if (feature == 3 && function == 1 && model.MissingNameTail && data[4] != 0) { Error(path, index, feature, fn, 2); return data.Length; }
            if (model.Raw.TryGetValue((feature, function), out var raw)) { Queue(path, [0x11, (byte)index, (byte)feature, (byte)fn, ..raw]); if (raw.Length < 3) Error(path, index, feature, fn, 2); return data.Length; }
            foreach (var (id, value) in model.Features)
            {
                if (value.Index != feature) continue;
                if (id == 5 && function is 0 or 1 && model.Name is not null)
                {
                    if (function == 0) { NameLengthRequests++; Reply(path, index, feature, fn, [(byte)Encoding.UTF8.GetByteCount(model.Name)]); }
                    else if (model.MissingNameTail && data[4] != 0) Error(path, index, feature, fn, 2);
                    else Reply(path, index, feature, fn, Encoding.UTF8.GetBytes(model.Name).Skip(data[4]).Take(16).ToArray());
                    return data.Length;
                }
                if (value.Functions.TryGetValue(function, out var response)) { if (response is null) Error(path, index, feature, fn, 5); else Reply(path, index, feature, fn, response); return data.Length; }
            }
            Error(path, index, feature, fn, 2); return data.Length;
        }
        private sealed class Handle(Bus bus, string path) : IHidDevice
        {
            private bool disposed;
            public int Write(ReadOnlySpan<byte> report) { bus.Fail(path, "write"); bus.BeforeWrite?.Invoke(path, report.ToArray()); return bus.Write(path, report.ToArray()); }
            public byte[] Read(int length, int timeoutMilliseconds) { Assert.Equal(64, length); Assert.Equal(0, timeoutMilliseconds); if (bus.FailRead) throw new IOException("disappeared"); bus.Fail(path, "read"); return bus.queues.TryGetValue(path, out var queue) && queue.TryDequeue(out var result) ? result : []; }
            public void SetNonBlocking(bool nonBlocking) => Assert.True(nonBlocking);
            public void Dispose() { Assert.False(disposed); disposed = true; bus.Closed++; bus.Fail(path, "close"); }
            public int SendFeatureReport(ReadOnlySpan<byte> report) => throw new InvalidOperationException("Never send features");
            public byte[] GetFeatureReport(byte reportId, int length) => throw new InvalidOperationException("Never get features");
            public byte[]? GetReportDescriptor(int maximumLength = 4096) => throw new InvalidOperationException();
            public HidReportLengths? GetReportLengths() => throw new InvalidOperationException();
        }
    }
}
