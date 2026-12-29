using System.Text.Json.Nodes;
using System.Threading.Channels;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers;
using HaloBattery.Core.Providers.Vendors;
using WL = HaloBattery.Tests.Golden.WLmouseAdapters;
using HaloBattery.Core.Scheduling;
using HaloBattery.Core.Transport;
using HaloBattery.Tray.Notifications;
using HaloBattery.Tray.Shell;
using NSubstitute;

namespace HaloBattery.Tests;

public sealed class InterfacePollingTests
{
    private static readonly (ushort Vid, ushort Pid, bool IsHid) Cable = (0x1234, 0x5678, true);
    private static readonly DeviceStatus Mouse = new("receiver:serial-A", "Mouse", 9, Via: "2.4 GHz");

    [Fact]
    public async Task UnrelatedUsbDiskAndSameVendorHubStartNoProbesOrTimers()
    {
        var clock = new Clock();
        var vendor = new Reader("target", Cable.Vid, 0);
        var exact = new Reader("other", Cable.Vid, Cable.Pid);
        var hid = Substitute.For<IHidTransport>();
        var reader = Substitute.For<IStandardHidBatteryReader>();
        reader.Available.Returns(true);
        using var polling = new PollingCoordinator([new(vendor), new(exact), new(new HidBatteryProvider(hid, reader))], clock);
        await polling.PollOnceAsync();
        hid.ClearReceivedCalls();
        long revision = polling.Snapshot.Revision;
        await polling.RefreshInterfacesAsync([(0x0781, 0x5581, false), (Cable.Vid, 0x0001, false)])
            .WaitAsync(TimeSpan.FromSeconds(2));
        Assert.False(clock.Pending);
        Assert.Equal(revision, polling.Snapshot.Revision);
        Assert.Equal((1, 1), (vendor.Calls, exact.Calls));
        Assert.Empty(hid.ReceivedCalls());
    }

    [Fact]
    public async Task ExactUsbTargetStillGetsCatchUpWithoutWakingVendorWildcard()
    {
        var clock = new Clock();
        var vendor = new Reader("other", Cable.Vid, 0);
        var exact = new Reader("target", Cable.Vid, Cable.Pid);
        using var polling = new PollingCoordinator([new(vendor), new(exact)], clock);
        await polling.PollOnceAsync();
        exact.Next = calls => Mouse with { Charging = calls == 3 };
        var job = polling.RefreshInterfacesAsync([(Cable.Vid, Cable.Pid, false)]);
        await clock.Next(1000);
        await job.WaitAsync(TimeSpan.FromSeconds(2));
        Assert.False(clock.Pending);
        Assert.Equal((1, 3), (vendor.Calls, exact.Calls));
    }

    [Fact]
    public async Task NonBatteryHidCollectionDoesNotScheduleStandardHidRetries()
    {
        var clock = new Clock();
        var hid = Substitute.For<IHidTransport>();
        var reader = Substitute.For<IStandardHidBatteryReader>();
        reader.Available.Returns(true);
        hid.Enumerate(Cable.Vid, Cable.Pid).Returns([new HidDeviceInfo([1], Cable.Vid, Cable.Pid,
            null, 0, null, "Hub controls", 1, 6, 0)]);
        using var polling = new PollingCoordinator([new(new HidBatteryProvider(hid, reader))], clock);
        await polling.RefreshInterfacesAsync([Cable]).WaitAsync(TimeSpan.FromSeconds(2));
        hid.Received(1).Enumerate(Cable.Vid, Cable.Pid);
        reader.DidNotReceive().Read(Arg.Any<byte[]>(), Arg.Any<int>());
        Assert.False(clock.Pending);
    }

    [Theory]
    [InlineData(true, 1)]
    [InlineData(false, 1)]
    [InlineData(true, 2)]
    [InlineData(true, 3)]
    [InlineData(false, 3)]
    [InlineData(true, 99)]
    public async Task GameProbesOnlyTheMatchingReaderUntilEdgeOrBudget(bool charging, int edgeAt)
    {
        var clock = new Clock();
        var target = new Reader("target", Cable.Vid, 0) { Sample = Mouse with { Charging = !charging } };
        var other = new Reader("other", Cable.Vid, 0x0001);
        using var polling = new PollingCoordinator([new(target), new(other)], clock);
        polling.SetGamePolling(new());
        await polling.PollOnceAsync();
        target.Next = calls => calls > edgeAt ? Mouse with { Via = "USB", Charging = charging } : target.Sample;
        await polling.RefreshInterfacesAsync([(0, 0, true), (0x7777, 0x5678, true)]);
        Assert.Equal(1, target.Calls);
        var burst = polling.RefreshInterfacesAsync([Cable, Cable]);
        if (edgeAt > 1) await clock.Next(1000);
        if (edgeAt > 2) await clock.Next(1500);
        await burst.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(1 + Math.Min(3, edgeAt), target.Calls);
        Assert.Equal(1, other.Calls);
        var result = Assert.Single(polling.Snapshot.Statuses, s => s.Key == Mouse.Key);
        Assert.Equal(edgeAt > 3 ? !charging : charging, result.Charging);
        Assert.Equal([Mouse.Key], polling.Snapshot.FreshKeys);
        if (charging && edgeAt <= 3)
        {
            clock.Advance(299_999);
            await polling.PollOnceAsync();
            Assert.Equal(1 + edgeAt, target.Calls);
            clock.Advance(1);
            await polling.PollOnceAsync();
            Assert.Equal(2 + edgeAt, target.Calls);
        }
    }

    [Theory]
    [InlineData(1, 3024, false, false)]
    [InlineData(1, 2500, true, false)]
    [InlineData(2, 1700, false, false)]
    [InlineData(1, 3024, false, true)]
    public async Task SlowReadKeepsOneFinalSampleUnlessTheEdgeIsAlreadyKnown(
        int slowAttempt, int durationMs, bool initialCharge, bool immediateEdge)
    {
        var clock = new Clock();
        var reader = new Reader("target", Cable.Vid, Cable.Pid) { Sample = Mouse with { Charging = initialCharge } };
        using var polling = new PollingCoordinator([new(reader)], clock, maxConcurrentReaders: 1);
        polling.SetGamePolling(new());
        await polling.PollOnceAsync();
        reader.Next = call =>
        {
            int attempt = call - 1;
            if (attempt == slowAttempt) clock.Advance(durationMs);
            return attempt > slowAttempt || immediateEdge
                ? reader.Sample with { Charging = !initialCharge } : reader.Sample;
        };
        var job = polling.RefreshInterfacesAsync([Cable]);
        if (slowAttempt == 2) await clock.Next(1000);
        await job.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.False(clock.Pending);
        Assert.Equal(1 + slowAttempt + (immediateEdge ? 0 : 1), reader.Calls);
        Assert.Equal(!initialCharge, Assert.Single(polling.Snapshot.Statuses).Charging);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(99)]
    public async Task WiredReplyBeforeTheChargeBitDoesNotWaitForAnInactiveReceiver(int chargeAt)
    {
        var clock = new Clock();
        var fixture = new WL.Fixture();
        var radio = fixture.Add(WL.Entry(0xa880), new() { Feature = WL.Feature(92) });
        var provider = new WLmouseProvider(fixture, fixture.Clock);
        using var polling = new PollingCoordinator([new(provider)], clock);
        polling.SetGamePolling(new());
        var initial = Assert.Single((await polling.PollOnceAsync()).Statuses);
        Assert.False(initial.Charging);
        radio.Feature = null;
        var usb = WL.Entry(0xa881);
        var cable = fixture.Add(usb, new() { Feature = WL.Feature(92) });
        var job = polling.RefreshInterfacesAsync([(usb.VendorId, usb.ProductId, false)]);
        var retry = await clock.Take(1000);
        Assert.False(Assert.Single(polling.Snapshot.Statuses).Charging);
        if (chargeAt == 2) cable.Feature = WL.Feature(92, 1);
        retry();
        if (chargeAt > 2)
        {
            retry = await clock.Take(1500);
            if (chargeAt == 3) cable.Feature = WL.Feature(92, 1);
            retry();
        }
        await job.WaitAsync(TimeSpan.FromSeconds(5));
        var last = Assert.Single(polling.Snapshot.Statuses);
        Assert.Equal(initial.Key, last.Key);
        Assert.Equal(chargeAt <= 3, last.Charging);
        Assert.Single(radio.Sent);
        Assert.Equal(0, radio.InputReads);
        Assert.Equal(Math.Min(3, chargeAt), cable.Sent.Count);
        Assert.Equal(fixture.Opens, fixture.Closes);
    }

    [Theory]
    [InlineData(94, 97, false, false)]
    [InlineData(94, 97, true, true)]
    [InlineData(99, 100, true, false)]
    [InlineData(55, 100, false, true)]
    public async Task UnpluggedFullNeedsAFreshConfirmationForOnlyThatDevice(
        int startingLevel, int confirmedLevel, bool game, bool passive)
    {
        var clock = new Clock();
        var target = new Reader("target", Cable.Vid, Cable.Pid)
            { Sample = Mouse with { Level = startingLevel, Charging = true } };
        var other = new Reader("other", Cable.Vid, 1);
        using var polling = new PollingCoordinator([new(target), new(other)], clock);
        if (game) polling.SetGamePolling(new());
        List<BatteryNotification> delivered = [];
        var manager = new BatteryNotificationManager(Substitute.For<IUserNotificationState>(), delivered.Add);
        var options = new NotificationOptions();
        DeviceStatus Current() => Assert.Single(polling.Snapshot.Statuses, s => s.Key == Mouse.Key).WithPowerState();
        await polling.PollOnceAsync();
        manager.Process(Current(), options);
        target.Sample = Mouse with { Level = 100, Charging = false };
        if (passive) target.Emit(target.Sample);
        else await polling.RefreshInterfacesAsync([Cable]).WaitAsync(TimeSpan.FromSeconds(5));
        var pending = Current();
        Assert.True(pending.IsLevelPending);
        Assert.Equal(startingLevel, pending.Level);
        Assert.False(pending.Charging);
        Assert.False(pending.Full);
        manager.Process(pending, options);
        var toast = manager.VisibleState(Mouse.Key, options)!;
        Assert.False(toast.IsFull);
        Assert.False(toast.IsCharging);
        Assert.Empty(delivered);
        int reads = target.Calls;
        clock.Advance(4999);
        await polling.PollOnceAsync();
        Assert.Equal(reads, target.Calls);
        target.Sample = target.Sample with { Level = confirmedLevel };
        clock.Advance(1);
        await polling.PollOnceAsync();
        Assert.Equal(reads + 1, target.Calls);
        Assert.Equal(1, other.Calls);
        Assert.False(Current().IsLevelPending);
        Assert.Equal(confirmedLevel, Current().Level);
        manager.Process(Current(), options);
        manager.Process(Current(), options);
        if (confirmedLevel == 100) Assert.Equal("full", Assert.Single(delivered).Kind);
        else Assert.Empty(delivered);
        clock.Advance(5000);
        await polling.PollOnceAsync();
        Assert.Equal(reads + 1, target.Calls);
    }

    [Theory]
    [InlineData(true, 100, false)]
    [InlineData(false, 99, true)]
    [InlineData(false, 100, true)]
    public async Task FullOnPowerOrExplicitFullIsStillImmediate(bool powered, int level, bool hardwareFull)
    {
        var clock = new Clock();
        var target = new Reader("target", Cable.Vid, Cable.Pid)
            { Sample = Mouse with { Level = 94, Charging = true } };
        using var polling = new PollingCoordinator([new(target)], clock);
        List<BatteryNotification> delivered = [];
        var manager = new BatteryNotificationManager(Substitute.For<IUserNotificationState>(), delivered.Add);
        manager.Process(Assert.Single((await polling.PollOnceAsync()).Statuses), new());
        target.Sample = Mouse with { Level = level, Full = hardwareFull, Charging = powered };
        var current = Assert.Single((await polling.PollOnceAsync(force: true)).Statuses).WithPowerState();
        Assert.False(current.IsLevelPending);
        manager.Process(current, new());
        Assert.Equal("full", Assert.Single(delivered).Kind);
    }

    [Fact]
    public async Task EarlyRepeatedFullDoesNotConfirmOrPostponeTheCheckAndReplugCanStillAlert()
    {
        var clock = new Clock();
        var target = new Reader("target", Cable.Vid, Cable.Pid)
            { Sample = Mouse with { Level = 93, Charging = true } };
        using var polling = new PollingCoordinator([new(target)], clock);
        List<BatteryNotification> delivered = [];
        var manager = new BatteryNotificationManager(Substitute.For<IUserNotificationState>(), delivered.Add);
        async Task<DeviceStatus> Read()
        {
            var status = Assert.Single((await polling.PollOnceAsync(force: true)).Statuses);
            manager.Process(status, new());
            return status;
        }
        await Read();
        target.Sample = Mouse with { Level = 100 };
        Assert.True((await Read()).IsLevelPending);
        clock.Advance(2000);
        Assert.True((await Read()).IsLevelPending);
        clock.Advance(3000);
        Assert.True(polling.HasDueReader());
        target.Sample = Mouse with { Charging = true, Level = 94 };
        Assert.False((await Read()).IsLevelPending);
        Assert.Equal("charging", Assert.Single(delivered).Kind);
        Assert.False(polling.HasDueReader());
    }

    [Theory]
    [InlineData(96, 5941, 99)]
    [InlineData(93, 6017, 99)]
    [InlineData(99, 6000, 100)]
    public async Task UsbRemovalCannotTurnRepeatedBatteryOnlyReportsIntoFull(
        int startingLevel, int repeatAfterMs, int settled)
    {
        var clock = new Clock();
        var reader = new Reader("target", Cable.Vid, Cable.Pid)
            { Sample = Mouse with { Charging = true, Level = startingLevel } };
        using var polling = new PollingCoordinator([new(reader)], clock);
        polling.SetGamePolling(new());
        List<BatteryNotification> delivered = [];
        var manager = new BatteryNotificationManager(Substitute.For<IUserNotificationState>(), delivered.Add);
        DeviceStatus Process()
        {
            var sample = Assert.Single(polling.Snapshot.Statuses).WithPowerState();
            manager.Process(sample, new());
            return sample;
        }
        await polling.PollOnceAsync();
        Process();
        reader.Next = call => call <= 3 ? reader.Sample : Mouse with { Level = 100 };
        var job = polling.RefreshInterfacesAsync([(Cable.Vid, Cable.Pid, true, false)]);
        await clock.Next(1000);
        await clock.Next(1500);
        await job.WaitAsync(TimeSpan.FromSeconds(5));
        var pending = Process();
        Assert.True(pending.AfterUnplug);
        Assert.True(pending.IsLevelPending);
        Assert.False(pending.Charging);
        Assert.Equal(startingLevel, pending.Level);
        clock.Advance(repeatAfterMs);
        await polling.PollOnceAsync(force: true);
        Assert.True(Process().IsLevelPending);
        Assert.Empty(delivered);
        clock.Advance(15000 - repeatAfterMs);
        reader.Next = null;
        reader.Sample = Mouse with { Level = settled };
        await polling.PollOnceAsync();
        var last = Process();
        Assert.False(last.IsLevelPending);
        Assert.True(last.AfterUnplug);
        Assert.Equal(settled, last.Level);
        clock.Advance(300000);
        await polling.PollOnceAsync();
        Process();
        Assert.Empty(delivered);
        var visible = manager.VisibleState(Mouse.Key, new())!;
        Assert.False(visible.IsFull);
        Assert.NotEqual("Full", visible.EventKind);
        reader.Sample = Mouse with { Level = 95, Charging = true };
        await polling.RefreshInterfacesAsync([(Cable.Vid, Cable.Pid, true, true)]);
        Assert.False(Process().AfterUnplug);
        reader.Sample = Mouse with { Level = 100, Charging = true };
        await polling.PollOnceAsync(force: true);
        Process();
        Assert.Equal(["charging", "full"], delivered.Select(n => n.Kind));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task OnlyTheMatchingRemovalCanSuppressInferredCompletion(bool realFull)
    {
        var clock = new Clock();
        var target = new Reader("target", Cable.Vid, Cable.Pid)
            { Sample = Mouse with { Level = 98, Charging = true } };
        using var polling = new PollingCoordinator([new(target)], clock);
        List<BatteryNotification> delivered = [];
        var manager = new BatteryNotificationManager(Substitute.For<IUserNotificationState>(), delivered.Add);
        manager.Process(Assert.Single((await polling.PollOnceAsync()).Statuses), new());
        target.Sample = Mouse with { Level = 100, Full = realFull };
        if (realFull)
            await polling.RefreshInterfacesAsync([(Cable.Vid, Cable.Pid, true, false)]);
        else
            await polling.RefreshInterfacesAsync([(Cable.Vid, Cable.Pid, true, true), (0x0781, 0x5581, false, false)]);
        DeviceStatus row = Assert.Single(polling.Snapshot.Statuses);
        Assert.False(row.AfterUnplug);
        manager.Process(row, new());
        if (!realFull)
        {
            Assert.True(row.IsLevelPending);
            clock.Advance(5000);
            manager.Process(Assert.Single((await polling.PollOnceAsync()).Statuses), new());
        }
        Assert.Equal("full", Assert.Single(delivered).Kind);
    }

    [Theory]
    [InlineData(15000, true)]
    [InlineData(31000, false)]
    public async Task DelayedDisconnectSurvivesProbeAndArrivalButEvidenceExpires(int elapsedMs, bool protectedEdge)
    {
        var clock = new Clock();
        var target = new Reader("target", Cable.Vid, Cable.Pid)
            { Sample = Mouse with { Level = 96, Charging = true } };
        using var polling = new PollingCoordinator([new(target)], clock);
        await polling.PollOnceAsync();
        foreach (bool arrived in new[] { false, true })
        {
            var batch = polling.RefreshInterfacesAsync([(Cable.Vid, Cable.Pid, true, arrived)]);
            await clock.Next(1000);
            await clock.Next(1500);
            await batch.WaitAsync(TimeSpan.FromSeconds(5));
        }
        clock.Advance(elapsedMs - 5000);
        target.Emit(Mouse with { Level = 100 });
        var pending = Assert.Single(polling.Snapshot.Statuses);
        Assert.True(pending.IsLevelPending);
        Assert.Equal(protectedEdge, pending.AfterUnplug);
    }

    [Fact]
    public async Task UnknownPowerCannotTurnAnUnpluggedLevelIntoFull()
    {
        var clock = new Clock();
        var target = new Reader("target", Cable.Vid, Cable.Pid)
            { Sample = Mouse with { Level = 93, Charging = true } };
        using var polling = new PollingCoordinator([new(target)], clock);
        List<BatteryNotification> delivered = [];
        var manager = new BatteryNotificationManager(Substitute.For<IUserNotificationState>(), delivered.Add);
        manager.Process(Assert.Single((await polling.PollOnceAsync()).Statuses), new());
        target.Sample = Mouse with { Level = 100 };
        await polling.RefreshInterfacesAsync([(Cable.Vid, Cable.Pid, true, false)]);
        manager.Process(Assert.Single(polling.Snapshot.Statuses), new());
        foreach (bool known in new[] { false, true, true })
        {
            clock.Advance(16000);
            target.Sample = target.Sample with { ChargingKnown = known };
            var row = Assert.Single((await polling.PollOnceAsync(force: true)).Statuses);
            Assert.True(row.AfterUnplug);
            manager.Process(row, new());
            Assert.False(manager.VisibleState(row.Key, new())!.IsFull);
        }
        Assert.Empty(delivered);
    }

    [Fact]
    public async Task WLmouseBeastXSwitchesBetweenReceiverAndCableWithOneKeyAndOneAlert()
    {
        var fixture = new WL.Fixture();
        var radio = WL.Entry(0xa880);
        var usb = WL.Entry(0xa881);
        fixture.Add(radio, new() { Feature = WL.Feature(55), Caps = new(0, 0, 65) });
        var presence = Substitute.For<IHidPresenceSource>();
        presence.InterfacePaths().Returns(_ => fixture.Entries.Select(row =>
            System.Text.Encoding.ASCII.GetString(row.Path)).ToHashSet());
        var transport = new HidEnumerationCache(fixture, presence, fixture.Clock);
        var provider = new WLmouseProvider(transport, fixture.Clock, Substitute.For<IWLmouseReportCaps>());
        using var polling = new PollingCoordinator([new(provider)]);
        polling.SetGamePolling(new());
        List<BatteryNotification> delivered = [];
        long now = 0;
        var manager = new BatteryNotificationManager(Substitute.For<IUserNotificationState>(), delivered.Add,
            milliseconds: () => now);
        var initial = Assert.Single((await polling.PollOnceAsync()).Statuses);
        manager.Process(initial, new());
        Assert.False(initial.Charging);
        now = 16_000;
        fixture.Add(usb, new() { Feature = WL.Feature(55, 1), Caps = new(0, 0, 65) });
        await polling.RefreshInterfacesAsync([(usb.VendorId, usb.ProductId, false)]);
        var plugged = Assert.Single(polling.Snapshot.Statuses);
        Assert.True(plugged.Charging);
        Assert.Equal(initial.Key, plugged.Key);
        manager.Process(plugged, new());
        manager.Process(plugged, new());
        fixture.Entries = [radio];
        await polling.RefreshInterfacesAsync([(usb.VendorId, usb.ProductId, false)]);
        var unplugged = Assert.Single(polling.Snapshot.Statuses);
        Assert.False(unplugged.Charging);
        Assert.Equal(initial.Key, unplugged.Key);
        manager.Process(unplugged, new());
        var alert = Assert.Single(delivered);
        Assert.Equal((initial.Key, "charging"), (alert.DeviceKey, alert.Kind));
        Assert.Equal(3, fixture.Opens);
    }

    [Fact]
    public async Task ANewBurstSupersedesOutstandingChecksAndSuspendInvalidatesThem()
    {
        var clock = new Clock();
        var reader = new Reader("target", Cable.Vid, Cable.Pid);
        using var polling = new PollingCoordinator([new(reader)], clock);
        await polling.PollOnceAsync();
        var first = polling.RefreshInterfacesAsync([Cable]);
        var old = await clock.Take(1000);
        reader.Sample = Mouse with { Charging = true };
        await polling.RefreshInterfacesAsync([Cable]);
        old();
        await first;
        Assert.Equal(3, reader.Calls);
        var second = polling.RefreshInterfacesAsync([Cable]);
        var pending = await clock.Take(1000);
        polling.Suspend();
        polling.Resume();
        pending();
        await second;
        Assert.Equal(4, reader.Calls);
        polling.SetProviderEnabled(reader.Name, false);
        await polling.RefreshInterfacesAsync([Cable]);
        Assert.Equal(4, reader.Calls);
    }

    [Fact]
    public async Task StandardHidOnlyTouchesTheNamedCollectionAndKeepsPeersWithoutMarkingThemFresh()
    {
        var hid = Substitute.For<IHidTransport>();
        var reader = Substitute.For<IStandardHidBatteryReader>();
        reader.Available.Returns(true);
        var first = new HidDeviceInfo([1], Cable.Vid, Cable.Pid, null, 0, null, "First", 6, 32, 0);
        var second = new HidDeviceInfo([2], 0x4321, 0x8765, null, 0, null, "Second", 6, 32, 0);
        hid.Enumerate(0, 0).Returns([first, second]);
        hid.Enumerate(Cable.Vid, Cable.Pid).Returns([first]);
        reader.Read(Arg.Any<byte[]>(), Arg.Any<int>()).Returns(new StandardBattery(55, false, false, true));
        using var polling = new PollingCoordinator([new(new HidBatteryProvider(hid, reader))]);
        polling.SetGamePolling(new());
        await polling.PollOnceAsync();
        reader.Read(Arg.Any<byte[]>(), Cable.Vid).Returns(new StandardBattery(55, true, false, true));
        await polling.RefreshInterfacesAsync([Cable, (0x4321, 0x8765, false)]);
        hid.DidNotReceive().Enumerate(0x4321, 0x8765);
        hid.Received(1).Enumerate(0, 0);
        hid.Received(1).Enumerate(Cable.Vid, Cable.Pid);
        reader.Received(1).Read(Arg.Any<byte[]>(), 0x4321);
        var snapshot = polling.Snapshot;
        Assert.Equal(["hid:1234:5678"], snapshot.FreshKeys);
        Assert.Equal(2, snapshot.Statuses.Count);
        Assert.True(Assert.Single(snapshot.Statuses, s => s.Key == "hid:1234:5678").Charging);
        Assert.False(Assert.Single(snapshot.Statuses, s => s.Key == "hid:4321:8765").Charging);
    }

    [Fact]
    public async Task BusyReaderFinishesBeforeTheCableProbeCanAcquireItsLease()
    {
        var reader = new Reader("target", Cable.Vid, 0);
        using var polling = new PollingCoordinator([new(reader)], maxConcurrentReaders: 1);
        await polling.PollOnceAsync();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        reader.BeforeReturn = () => { started.SetResult(); return release.Task; };
        var scheduled = polling.PollOnceAsync(force: true);
        await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        var probe = polling.RefreshInterfacesAsync([Cable]);
        Assert.Equal(2, reader.Calls);
        reader.BeforeReturn = null;
        reader.Sample = Mouse with { Charging = true };
        release.SetResult();
        await Task.WhenAll(scheduled, probe).WaitAsync(TimeSpan.FromSeconds(5));
        Assert.True(Assert.Single(polling.Snapshot.Statuses).Charging);
        Assert.Equal(3, reader.Calls);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task PendingRefreshSurvivesACableProbeThatWinsTheRetiredLease(bool quiet)
    {
        // #957 review (HeyOkay): a whole standard-HID read is blocked, RequestRefresh arrives, a
        // cable probe waits for the lease, and nothing pumps afterwards. The blocked read honours
        // the request when it completes, but the waiting probe takes the lease it retires before
        // that re-read is admitted (AfterLeaseReleased holds the handoff until the probe started).
        // The probe reads only the cable, so the unrelated keyboard must still be read once.
        var clock = new Clock();
        var hid = Substitute.For<IHidTransport>();
        var reader = Substitute.For<IStandardHidBatteryReader>();
        reader.Available.Returns(true);
        var cable = new HidDeviceInfo([1], Cable.Vid, Cable.Pid, null, 0, null, "Headset", 6, 32, 0);
        var keyboard = new HidDeviceInfo([2], 0x4321, 0x8765, null, 0, null, "Keyboard", 6, 32, 0);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var release = new ManualResetEventSlim(false);
        using var probeStarted = new ManualResetEventSlim(false);
        int wholeReads = 0, cableReads = 0, keyboardReads = 0, probeReads = 0;
        hid.Enumerate(0, 0).Returns(_ =>
        {
            if (Interlocked.Increment(ref wholeReads) == 2)
            {
                entered.TrySetResult();
                release.Wait(TimeSpan.FromSeconds(10));
            }
            return [cable, keyboard];
        });
        hid.Enumerate(Cable.Vid, Cable.Pid).Returns(_ =>
        {
            Interlocked.Increment(ref probeReads);
            probeStarted.Set();
            return [cable];
        });
        // The cable starts charging between the blocked read and the probe: the probe sees the edge.
        reader.Read(Arg.Any<byte[]>(), Cable.Vid).Returns(_ =>
            new StandardBattery(55, Interlocked.Increment(ref cableReads) >= 3, false, true));
        reader.Read(Arg.Any<byte[]>(), 0x4321).Returns(_ =>
        {
            Interlocked.Increment(ref keyboardReads);
            return new StandardBattery(70, false, false, true);
        });
        using var polling = new PollingCoordinator([new(new HidBatteryProvider(hid, reader), Interval: TimeSpan.FromSeconds(60))], clock);
        if (quiet) polling.SetGamePolling(new());
        await polling.PollOnceAsync();
        Assert.Equal((1, 1, 1), (wholeReads, cableReads, keyboardReads));
        var whole = polling.PollOnceAsync(force: true);
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        polling.RequestRefresh();
        var probe = polling.RefreshInterfacesAsync([Cable]);
        await clock.Take(500); // The probe waits for the busy lease; this bound never fires.
        Assert.Equal(0, probeReads);
        int handoffs = 0;
        bool probeWon = false;
        var reread = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        polling.AfterLeaseReleased = () =>
        {
            int handoff = Interlocked.Increment(ref handoffs);
            if (handoff == 1) probeWon = probeStarted.Wait(TimeSpan.FromSeconds(5));
            else if (handoff == 3) reread.TrySetResult(); // Blocked read, probe, then the re-read.
        };
        release.Set(); // No pump from here on.
        await whole.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.True(probeWon);
        await probe.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(1, probeReads);
        await reread.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(3, wholeReads);
        Assert.Equal(3, keyboardReads); // Seed, blocked read, and exactly one read for the request.
        var snapshot = polling.Snapshot;
        Assert.Equal(["hid:1234:5678", "hid:4321:8765"], snapshot.FreshKeys.Order());
        Assert.True(Assert.Single(snapshot.Statuses, s => s.Key == "hid:1234:5678").Charging);
        Assert.Equal(70, Assert.Single(snapshot.Statuses, s => s.Key == "hid:4321:8765").Level);
        // The request is answered: the next whole read waits for the normal (or quiet) interval.
        Assert.False(polling.HasDueReader());
        clock.Advance(quiet ? 299_999 : 59_999);
        await polling.PollOnceAsync();
        Assert.Equal((3, 3), (wholeReads, keyboardReads));
        clock.Advance(1);
        await polling.PollOnceAsync();
        Assert.Equal((4, 4), (wholeReads, keyboardReads));
    }

    [Fact]
    public async Task PassiveReportsOnlyPatchLiveMatchingKeysAndWinAgainstAnOlderPoll()
    {
        var reader = new Reader("target", Cable.Vid, 0);
        using var polling = new PollingCoordinator([new(reader)]);
        reader.Emit(Mouse with { Charging = true });
        Assert.Empty(polling.Snapshot.Statuses);
        await polling.PollOnceAsync();
        long revision = polling.Snapshot.Revision;
        reader.Emit(Mouse with { Charging = true, Key = "receiver:serial-B" });
        reader.Emit(Mouse with { Charging = true, ChargingKnown = false });
        reader.Emit(Mouse with { Charging = true, PollingStale = true });
        Assert.Equal(revision, polling.Snapshot.Revision);
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var finish = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        reader.BeforeReturn = () => { started.SetResult(); return finish.Task; };
        var poll = polling.PollOnceAsync(force: true);
        await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        reader.Emit(Mouse with { Charging = true, Level = null });
        reader.Emit(Mouse with { Charging = true });
        Assert.Equal(revision + 1, polling.Snapshot.Revision);
        finish.SetResult();
        await poll;
        var actual = Assert.Single(polling.Snapshot.Statuses);
        Assert.Equal((Mouse.Key, Mouse.Via, Mouse.Level, true), (actual.Key, actual.Via, actual.Level, actual.Charging));
        Assert.Empty(actual.UiParams);
        reader.Emit(Mouse);
        Assert.False(Assert.Single(polling.Snapshot.Statuses).Charging);
        Assert.Equal(2, reader.Calls);
        polling.Suspend();
        reader.Emit(Mouse with { Charging = true });
        polling.Resume();
        reader.Emit(Mouse with { Charging = true });
        Assert.False(Assert.Single(polling.Snapshot.Statuses).Charging);
        polling.Dispose();
        Assert.False(reader.Subscribed);
    }

    [Fact]
    public void StartupResumeUnknownAndRepeatedReportsCannotInventAChargingAlert()
    {
        long time = 0;
        List<BatteryNotification> delivered = [];
        var manager = new BatteryNotificationManager(Substitute.For<IUserNotificationState>(), delivered.Add,
            milliseconds: () => time);
        void Send(DeviceStatus status) => manager.Process(status, new(Low: 0, ChargingStarted: !manager.InStartupGrace));
        var usb = Mouse with { Charging = true, Via = "USB" };
        Send(Mouse); Send(usb);
        time = 15_000;
        Send(usb); Send(Mouse); Send(Mouse with { ChargingKnown = false }); Send(usb);
        Send(usb with { Key = "receiver:serial-B" });
        Assert.Empty(delivered);
        Send(Mouse); Send(usb); Send(usb);
        Assert.Equal(Mouse.Key, Assert.Single(delivered).DeviceKey);
        Assert.Equal("charging", delivered[0].Kind);
        manager.ResetContinuity();
        time += 14_999;
        Send(Mouse); Send(usb);
        time++;
        Send(usb);
        Assert.Single(delivered);
    }

    [Fact]
    public void ProfileReconfigurationPublishesOneIndependentSetOfThresholds()
    {
        var settings = new PollingSettingsSnapshot();
        var custom = new JsonObject { [Mouse.Key] = 15 };
        var profile = new JsonObject { ["lows"] = custom, ["notify_critical"] = false };
        settings.Configure(profile);
        var old = settings.Policy!;
        custom[Mouse.Key] = 0;
        settings.Configure(profile);
        Assert.Equal(60, old.IntervalSeconds(Mouse, 120));
        Assert.Equal(300, settings.Policy!.IntervalSeconds(Mouse, 120));
        profile["notify_critical"] = true;
        settings.Configure(profile);
        Assert.Equal(30, settings.Policy!.IntervalSeconds(Mouse, 120));
        profile["notify"] = false;
        settings.Configure(profile);
        Assert.Equal(300, settings.Policy!.IntervalSeconds(Mouse, 120));
        profile["quiet_fullscreen"] = false;
        settings.Configure(profile);
        Assert.Null(settings.Policy);
    }

    private sealed class Reader(string name, ushort vid, ushort pid) : IDeviceProvider, IChargeSignalSource
    {
        private readonly HidEnumerationCache transport = new(Substitute.For<IHidTransport>(), new EmptyPresence());
        public string Name => name;
        public IReadOnlyList<string> Diagnostics => [];
        public DeviceStatus Sample = Mouse with { Key = name == "target" ? Mouse.Key : name, Level = name == "target" ? 9 : 80 };
        public int Calls;
        public Func<int, DeviceStatus>? Next;
        public Func<Task>? BeforeReturn;
        public event Action<DeviceStatus>? ChargeChanged;
        public bool Subscribed => ChargeChanged is not null;
        public void Emit(DeviceStatus row) => ChargeChanged?.Invoke(row);
        public async Task<IReadOnlyList<DeviceStatus>> PollAsync(CancellationToken cancellationToken = default)
        {
            Calls++;
            await Task.Yield();
            transport.Enumerate(vid, pid);
            var row = Next?.Invoke(Calls) ?? Sample;
            if (BeforeReturn is not null) await BeforeReturn();
            return [row];
        }
    }

    private sealed class EmptyPresence : IHidPresenceSource
    {
        public IReadOnlySet<string> InterfacePaths() => new HashSet<string>();
    }

    // Only the two short retry timers use virtual time. Real watchdogs stay in
    // place so a broken test cannot hang the full suite.
    private sealed class Clock : TimeProvider
    {
        private readonly Channel<(TimeSpan Delay, Action Fire)> timers = Channel.CreateUnbounded<(TimeSpan, Action)>();
        public bool Pending => timers.Reader.TryPeek(out _);
        private long now;
        public override long TimestampFrequency => 1000;
        public override long GetTimestamp() => Interlocked.Read(ref now);
        public void Advance(long ms) => Interlocked.Add(ref now, ms);
        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            if (dueTime.TotalSeconds > 3) return base.CreateTimer(callback, state, dueTime, period);
            timers.Writer.TryWrite((dueTime, () => { Advance((long)dueTime.TotalMilliseconds); callback(state); }));
            return new Timer(_ => { }, null, Timeout.Infinite, Timeout.Infinite);
        }
        public async Task<Action> Take(int expected)
        {
            var next = await timers.Reader.ReadAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Equal(TimeSpan.FromMilliseconds(expected), next.Delay);
            return next.Fire;
        }
        public async Task Next(int expected) => (await Take(expected))();
    }
}
