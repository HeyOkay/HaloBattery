using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers;
using HaloBattery.Core.Providers.Vendors.Earbuds;
using HaloBattery.Core.Scheduling;
using HaloBattery.Core.Transport;
using NSubstitute;
using static HaloBattery.Tests.EarbudAdvertisementParserTests;

namespace HaloBattery.Tests;

/// <summary>Drives an earbud reader against a fake watcher and a scripted monotonic clock.</summary>
internal sealed class BudsRig : IAsyncDisposable
{
    public static readonly TimeSpan Quiet = TimeSpan.FromHours(1);
    public double T = 1000;
    public readonly FakeBleWatcherApi Api = new();
    public readonly BleAdvertisementHub Hub;
    public readonly ConnectedBluetoothDevices Connected;
    public readonly AdvertBudsProvider Provider;
    private readonly List<BackgroundDeviceUpdate> published = [];
    private CancellationTokenSource cancel = new();
    private Task? watch;

    private BudsRig(Func<BleAdvertisementHub, Func<double>, ConnectedBluetoothDevices, AdvertBudsProvider> create)
    {
        Hub = new(Api);
        Connected = new(() => T);
        Provider = create(Hub, () => T, Connected);
    }

    /// <summary>The Bluetooth reader's list of devices connected to this PC, with an Apple
    /// product id per device (null: not an Apple device).</summary>
    public void Connect(params ushort?[] products) => Connected.Publish(products.Select((product, i) =>
        new ConnectedBluetoothDevice("A0B1C2D3E4" + i.ToString("X2", System.Globalization.CultureInfo.InvariantCulture), "My device " + i, "headset", true, product)));

    // Quiet republish and coalesce: after its first publication the watch loop projects nothing
    // by itself, so a test reads the state deterministically through Project(). The user's own
    // AirPods 3 (0x2013, the model of Capture) are connected unless a test says otherwise.
    public static BudsRig AirPods(TimeSpan? republish = null, TimeSpan? coalesce = null, TimeSpan? listenFirst = null, bool connected = true)
    {
        var rig = new BudsRig((hub, clock, list) => new AirPodsProvider(hub, clock, listenFirst ?? TimeSpan.Zero, republish ?? Quiet, coalesce ?? Quiet, list));
        if (connected) rig.Connect(0x2013);
        return rig;
    }
    public static BudsRig FastPair() =>
        new((hub, clock, _) => new FastPairProvider(hub, clock, TimeSpan.Zero, Quiet, Quiet));

    public IReadOnlyList<BackgroundDeviceUpdate> Published { get { lock (published) return published.ToArray(); } }
    public Task? Watch => watch;

    public async Task StartAsync()
    {
        cancel = new();
        int before = Published.Count;
        watch = Provider.WatchAsync(update => { lock (published) published.Add(update); }, cancel.Token);
        await FakeBleWatcherApi.Until(() => Published.Count > before || watch.IsCompleted, "the first publication");
        if (watch.IsFaulted) await watch;
    }

    public async Task StopAsync()
    {
        cancel.Cancel();
        if (watch is not null)
            try { await watch.WaitAsync(TimeSpan.FromSeconds(5)); } catch (Exception) { /* a test that cares awaits Watch itself */ }
    }

    public void Hear(byte[] data, short rssi = -50, ulong address = 0xAABBCCDDEEFF) => Api.Hear(FakeBleWatcherApi.Apple(data, rssi, address));
    public void HearFastPair(byte[] data, short rssi = -50, ulong address = 0x112233445566) => Api.Hear(FakeBleWatcherApi.FastPair(data, rssi, address));

    public List<(string Key, string Name, int? Level, bool Charging, bool Online)> Rows() =>
        Provider.Project().Statuses.Select(s => (s.Key, s.Name, s.Level, s.Charging, s.Online)).ToList();
    public string Diagnostics => string.Join("\n", Provider.Diagnostics);

    public async ValueTask DisposeAsync()
    {
        await StopAsync();
        Api.LetStop.Set();
        await Hub.Idle.WaitAsync(TimeSpan.FromSeconds(5));
    }
}

/// <summary>#40: the AirPods and Fast Pair readers' state - port of Python PR #699's provider tests -
/// and how the coordinator's lease starts and stops the shared listener.</summary>
public sealed class EarbudProviderTests
{
    [Fact]
    public async Task ListensForAppleOnlyAndShowsTheWeakerEarbud()
    {
        await using var rig = BudsRig.AirPods();
        await rig.StartAsync();
        Assert.Empty(rig.Published[0].Statuses);                     // listening, nothing heard yet
        Assert.Empty(rig.Rows());
        rig.HearFastPair(AccountData(FastPairAdvertisement.BatteryShow, 50, 50, 50));   // not Apple's: not ours
        Assert.Empty(rig.Rows());
        rig.Hear(Capture);
        var (statuses, fresh) = rig.Provider.Project();
        var buds = Assert.Single(statuses);
        Assert.Equal(("airpods:2013", "AirPods 3", (int?)80, false, true, "headset", "about 80%", "airpods"),
            (buds.Key, buds.Name, buds.Level, buds.Charging, buds.Online, buds.Kind, buds.Approx, buds.Source));
        Assert.Equal("state.approx", buds.UiMessage);
        Assert.Equal(80, buds.UiParams["level"]);
        Assert.True(buds.IsCoarseReading);
        Assert.Equal(["airpods:2013"], fresh);
        Assert.Empty(rig.Provider.Project().Fresh);                   // nothing new since
    }

    [Fact]
    public async Task TheCaseIsAnEntryOfItsOwnAndStaysGreyedWhileTheEarbudsAreOut()
    {
        await using var rig = BudsRig.AirPods();
        await rig.StartAsync();
        rig.Hear(Message(status: 0x75, pods: 0x99, flags: 0x76));      // both in the open case, charging
        Assert.Equal([("airpods:2013", "AirPods 3", 90, true, true), ("airpods:2013:case", "AirPods 3 case", 60, true, true)], rig.Rows());
        rig.T += 30;
        rig.Hear(Capture);                                             // in the ears: no case level
        Assert.Equal([("airpods:2013", "AirPods 3", 80, false, true), ("airpods:2013:case", "AirPods 3 case", 60, false, false)], rig.Rows());
    }

    [Fact]
    public async Task APairTooFarAwayIsIgnored()
    {
        await using var rig = BudsRig.AirPods();
        await rig.StartAsync();
        rig.Hear(Capture, rssi: -80);
        Assert.Empty(rig.Rows());
        Assert.Contains("AirPods 3: 1 advertisement(s) weaker than -70 dBm (best -80 dBm) ignored", rig.Diagnostics);
    }

    [Fact]
    public async Task OfTwoPairsOfOneModelTheCloserOneWins()
    {
        await using var rig = BudsRig.AirPods();
        await rig.StartAsync();
        rig.Hear(Message(pods: 0x33), rssi: -60, address: 1);          // someone else's, 30 %
        rig.Hear(Message(pods: 0x88), rssi: -45, address: 2);          // yours, 80 %
        rig.Hear(Message(pods: 0x22), rssi: -62, address: 1);          // theirs again: ignored
        Assert.Equal(80, rig.Rows()[0].Level);
        rig.Hear(Message(pods: 0x77), rssi: -50, address: 2);          // yours, a little weaker now
        Assert.Equal(70, rig.Rows()[0].Level);
        rig.T += AdvertBudsProvider.BestWindowSeconds + 1;
        rig.Hear(Message(pods: 0x22), rssi: -62, address: 1);          // yours went quiet: theirs is all there is
        Assert.Equal(20, rig.Rows()[0].Level);
    }

    [Fact]
    public async Task UnknownModelsAreNotGuessed()
    {
        await using var rig = BudsRig.AirPods();
        await rig.StartAsync();
        rig.Hear(Message(model: 0x200A));                              // AirPods Max: one battery
        Assert.Empty(rig.Rows());
        Assert.Contains("model 0x200A, not an earbud model known here: 1 advertisement(s) ignored", rig.Diagnostics);
    }

    [Fact]
    public async Task SilenceGreysThenDropsAndNeverKeepsAChargingFlag()
    {
        await using var rig = BudsRig.AirPods();
        await rig.StartAsync();
        rig.Hear(Message(status: 0x75, pods: 0x99, flags: 0x76));
        rig.T += AdvertBudsProvider.FreshSeconds + 1;
        Assert.Equal([("airpods:2013", "AirPods 3", 90, false, false), ("airpods:2013:case", "AirPods 3 case", 60, false, false)], rig.Rows());
        rig.T += AdvertBudsProvider.KeepSeconds;
        Assert.Empty(rig.Rows());
        Assert.Contains("AirPods 3: nothing for 1861 s; dropped", rig.Diagnostics);
    }

    [Fact]
    public async Task ANewWinningPairDoesNotInheritThePreviousPairsCase()
    {
        await using var rig = BudsRig.AirPods();
        await rig.StartAsync();
        rig.Hear(Message(status: 0x75, pods: 0x99, flags: 0x01), rssi: -60, address: 1);   // A: case 10 %
        Assert.Contains(("airpods:2013:case", "AirPods 3 case", 10, false, true), rig.Rows());
        rig.Hear(Message(pods: 0x88), rssi: -50, address: 2);          // B, closer, says no case
        Assert.Equal([("airpods:2013", "AirPods 3", 80, false, true)], rig.Rows());
        rig.T += AdvertBudsProvider.FreshSeconds + 1;                  // greyed: still B's, no case
        Assert.Equal([("airpods:2013", "AirPods 3", 80, false, false)], rig.Rows());
        rig.Hear(Message(status: 0x75, pods: 0x88, flags: 0x04), rssi: -50, address: 2);
        Assert.Contains(("airpods:2013:case", "AirPods 3 case", 40, false, true), rig.Rows());
    }

    [Fact]
    public async Task TheDiagnosticsShowDecodedValuesButNoAddressOrRawBytes()
    {
        await using var rig = BudsRig.AirPods();
        await rig.StartAsync();
        rig.Hear(Capture, rssi: -52, address: 0xA1B2C3D4E5F6);
        rig.Rows();
        string diagnostics = rig.Diagnostics;
        Assert.Contains("[AirPods] listening for Bluetooth LE advertisements (passive): started; 1 matching advertisement(s) so far", diagnostics);
        Assert.Contains("[AirPods] AirPods 3 -52 dBm, 0 s ago: left 80%, right 90%, case ?, in ear LR", diagnostics);
        foreach (string secret in new[] { "a1b2c3d4e5f6", "a1:b2", 0xA1B2C3D4E5F6UL.ToString(), Convert.ToHexString(Capture).ToLowerInvariant(),
            BitConverter.ToString(Capture).Replace('-', ' ').ToLowerInvariant(), "20 2b 98 8f", "202b988f" })
            Assert.DoesNotContain(secret, diagnostics.ToLowerInvariant());
    }

    [Fact]
    public async Task NothingHeardNamesWhatMakesTheEarbudsAdvertise()
    {
        await using var rig = BudsRig.AirPods();
        await rig.StartAsync();
        rig.Rows();
        Assert.Contains("[AirPods] nothing heard nearby (AirPods advertise while the case is open or an earbud is out of it)", rig.Diagnostics);
    }

    [Fact]
    public async Task StoppingTheWatchStopsListeningForgetsReadingsAndDropsLateEvents()
    {
        await using var rig = BudsRig.AirPods();
        await rig.StartAsync();
        rig.Hear(Message(status: 0x75, pods: 0x99, flags: 0x76));
        Assert.Equal(2, rig.Rows().Count);
        var late = rig.Api.Callback!;
        rig.Api.LetStop.Reset();                                       // the old watcher is slow to end
        await rig.StopAsync();                                         // the type was turned off
        Assert.False(rig.Hub.Listening);
        late(FakeBleWatcherApi.Apple(Capture));                        // already on its way
        Assert.Empty(rig.Rows());                                      // nothing kept, nothing let in
        var restart = rig.StartAsync();                                // turned on again ...
        await Task.Delay(100);
        Assert.Equal(1, rig.Api.Runs);                                 // ... but the old watcher has not ended
        rig.Api.LetStop.Set();
        await restart;
        Assert.Equal(2, rig.Api.Runs);                                 // now a new one listens
        Assert.Equal(1, rig.Api.MaxRunning);
        late(FakeBleWatcherApi.Apple(Capture));                        // still not let in
        Assert.Empty(rig.Rows());
        rig.Connect(0x2013);                                           // the Bluetooth reader's next list
        rig.Hear(Capture);                                             // the new watcher's
        Assert.Equal([("airpods:2013", "AirPods 3", 80, false, true)], rig.Rows());
    }

    [Fact]
    public async Task OneLeaseAtATimeAndAPollDuringTheWatchStartsNoSecondListener()
    {
        await using var rig = BudsRig.AirPods();
        await rig.StartAsync();
        rig.Hear(Capture);
        rig.Rows();
        await Assert.ThrowsAsync<InvalidOperationException>(() => rig.Provider.WatchAsync(_ => { }, CancellationToken.None));
        var polled = await rig.Provider.PollAsync();
        Assert.Equal(80, Assert.Single(polled).Level);
        Assert.Equal(1, rig.Api.Runs);
    }

    [Fact]
    public async Task ABluetoothFailureEndsTheWatchSoTheCoordinatorRetriesIt()
    {
        await using (var rig = BudsRig.AirPods(coalesce: TimeSpan.Zero))
        {
            rig.Api.FailStart = new IOException("The Bluetooth LE advertisement watcher is aborted (Bluetooth off?).");
            await Assert.ThrowsAsync<IOException>(rig.StartAsync);
        }
        await using (var rig = BudsRig.AirPods(coalesce: TimeSpan.Zero))
        {
            await rig.StartAsync();
            rig.Api.Abort();                                           // the radio goes away while listening
            await FakeBleWatcherApi.Until(() => rig.Watch!.IsCompleted, "the watch to end");
            await Assert.ThrowsAsync<IOException>(() => rig.Watch!);
        }
    }

    [Fact]
    public async Task ChangesArePublishedPromptlyAndRepeatsAreNot()
    {
        await using var rig = BudsRig.AirPods(coalesce: TimeSpan.Zero);
        await rig.StartAsync();
        rig.Hear(Capture);
        await FakeBleWatcherApi.Until(() => rig.Published.Count == 2, "a publication for the new reading");
        var update = rig.Published[1];
        Assert.Equal(80, Assert.Single(update.Statuses).Level);
        Assert.Equal(["airpods:2013"], update.FreshKeys);
        rig.Hear(Capture);                                             // the same again: no new publication
        await Task.Delay(100);
        Assert.Equal(2, rig.Published.Count);
        rig.Hear(Message(pods: 0x77, status: 0x2B, flags: 0x8F));      // 70 %
        await FakeBleWatcherApi.Until(() => rig.Published.Count == 3, "a publication for the change");
        Assert.Equal(70, rig.Published[2].Statuses[0].Level);
        rig.Provider.RequestBackgroundRefresh();
        await FakeBleWatcherApi.Until(() => rig.Published.Count == 4, "a refresh publication");
        Assert.Empty(rig.Published[3].FreshKeys);
    }

    [Fact]
    public async Task TheListenerIsRepublishedPeriodicallySoAgingShowsWithoutNewAdverts()
    {
        await using var rig = BudsRig.AirPods(republish: TimeSpan.FromMilliseconds(50), coalesce: TimeSpan.Zero);
        await rig.StartAsync();
        rig.Hear(Capture);
        await FakeBleWatcherApi.Until(() => rig.Published.Any(u => u.Statuses.Count == 1 && u.Statuses[0].Online), "a live reading");
        rig.T += AdvertBudsProvider.FreshSeconds + 1;
        await FakeBleWatcherApi.Until(() => rig.Published[^1] is { Statuses: [{ Online: false }] }, "the reading greyed");
    }

    [Fact]
    public async Task AOneShotPollListensBrieflyThenStops()
    {
        await using var rig = BudsRig.AirPods(listenFirst: TimeSpan.FromSeconds(5));
        var poll = rig.Provider.PollAsync();
        await rig.Api.Started.WaitAsync(TimeSpan.FromSeconds(5));
        rig.Hear(Capture);                                             // the first reading ends the wait
        var statuses = await poll.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(80, Assert.Single(statuses).Level);
        await rig.Hub.Idle.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.False(rig.Hub.Listening);
        Assert.Equal(0, rig.Api.Running);
    }

    [Fact]
    public async Task AFinishedOneShotPollsReadingIsForgottenWhenTheTypeIsTurnedOff()
    {
        // Review on #747: a one-shot poll that finished has no lease left to cancel, so turning
        // the type off reaches the reader only through ForgetReadings. Turned on again, the
        // first publication must not show the earbuds heard before.
        await using var rig = BudsRig.AirPods(listenFirst: TimeSpan.FromSeconds(5));
        var poll = rig.Provider.PollAsync();
        await rig.Api.Started.WaitAsync(TimeSpan.FromSeconds(5));
        rig.Hear(Message(status: 0x75, pods: 0x99, flags: 0x76));     // earbuds and case
        Assert.Equal(2, (await poll.WaitAsync(TimeSpan.FromSeconds(5))).Count);
        await rig.Hub.Idle.WaitAsync(TimeSpan.FromSeconds(5));
        rig.Provider.ForgetReadings();                                 // the type was turned off
        Assert.Empty(rig.Provider.Diagnostics);
        await rig.StartAsync();                                        // and on again: nothing heard yet
        Assert.Empty(rig.Published[^1].Statuses);
        Assert.Empty(rig.Rows());
        rig.Connect(0x2013);                                           // the Bluetooth reader's next list
        rig.Hear(Capture);                                             // only what it hears from now on
        Assert.Equal([("airpods:2013", "AirPods 3", 80, false, true)], rig.Rows());
    }

    // ---- only your own AirPods: BatteryTray's rule (qu1ncky/BatteryTray
    // src/providers/bluetooth/windows.rs @0d0cb99): advertisements count only while AirPods of the
    // same model are connected to this PC

    [Fact]
    public async Task AStrangersAirPodsMakeNoEntryWhileNoAirPodsAreConnectedHere()
    {
        await using var rig = BudsRig.AirPods(connected: false);
        await rig.StartAsync();
        rig.Hear(Capture);                                             // no list yet (Bluetooth type off)
        Assert.Empty(rig.Rows());
        Assert.Contains("[AirPods] no recent list of Bluetooth devices connected to this PC (the Bluetooth device type is off or has not read yet); nothing is shown", rig.Diagnostics);
        Assert.Contains("[AirPods] no recent list of Bluetooth devices connected to this PC (the Bluetooth device type is off or has not read yet): 1 advertisement(s) ignored", rig.Diagnostics);
        rig.Connect(null, 0x200A);                                     // a mouse, and AirPods Max: no earbud model
        rig.Hear(Capture);
        rig.Hear(Capture, rssi: -40);
        Assert.Empty(rig.Rows());
        Assert.Contains("[AirPods] no AirPods connected to this PC; advertisements are shown only for a model connected here", rig.Diagnostics);
        Assert.Contains("[AirPods] AirPods 3 heard, but no AirPods 3 connected to this PC: 2 advertisement(s) ignored", rig.Diagnostics);
        Assert.Empty(rig.Published.SelectMany(update => update.Statuses));
    }

    [Fact]
    public async Task YourOwnConnectedAirPodsMakeAnEntry()
    {
        await using var rig = BudsRig.AirPods(connected: false);
        await rig.StartAsync();
        rig.Connect(null, 0x2013);
        rig.Hear(Capture);
        Assert.Equal([("airpods:2013", "AirPods 3", 80, false, true)], rig.Rows());
        Assert.Contains("[AirPods] connected to this PC: AirPods 3", rig.Diagnostics);
    }

    [Fact]
    public async Task AirPodsOfAnotherModelThanTheConnectedOnesMakeNoEntry()
    {
        await using var rig = BudsRig.AirPods(connected: false);
        await rig.StartAsync();
        rig.Connect(0x2014);                                           // your AirPods Pro 2
        rig.Hear(Capture, rssi: -40);                                  // someone's AirPods 3, close by
        Assert.Empty(rig.Rows());
        Assert.Contains("[AirPods] AirPods 3 heard, but no AirPods 3 connected to this PC: 1 advertisement(s) ignored", rig.Diagnostics);
        rig.Hear(Message(model: 0x2014, pods: 0x66), rssi: -55);       // yours
        Assert.Equal([("airpods:2014", "AirPods Pro 2", 60, false, true)], rig.Rows());
        Assert.Contains("[AirPods] connected to this PC: AirPods Pro 2", rig.Diagnostics);
    }

    [Fact]
    public async Task AfterYourAirPodsDisconnectNothingNewIsLetInAndTheLastReadingGreysThenGoes()
    {
        await using var rig = BudsRig.AirPods();
        await rig.StartAsync();
        rig.Hear(Message(status: 0x75, pods: 0x99, flags: 0x76));      // yours, in the open case
        Assert.Equal([("airpods:2013", "AirPods 3", 90, true, true), ("airpods:2013:case", "AirPods 3 case", 60, true, true)], rig.Rows());
        rig.T += 10;
        rig.Connect();                                                 // disconnected from this PC
        rig.Hear(Capture);                                             // 80 %: no longer let in
        Assert.Equal([("airpods:2013", "AirPods 3", 90, true, true), ("airpods:2013:case", "AirPods 3 case", 60, true, true)], rig.Rows());
        rig.T += 51;                                                   // 61 s after the last reading kept
        Assert.Equal([("airpods:2013", "AirPods 3", 90, false, false), ("airpods:2013:case", "AirPods 3 case", 60, false, false)], rig.Rows());
        rig.T += 1800;
        Assert.Empty(rig.Rows());
    }

    [Fact]
    public async Task AListOfConnectedDevicesOlderThanFourMinutesCountsAsNone()
    {
        await using var rig = BudsRig.AirPods();                       // listed at T = 1000
        await rig.StartAsync();
        rig.T += 240;
        rig.Hear(Message(pods: 0x55));
        Assert.Equal([("airpods:2013", "AirPods 3", 50, false, true)], rig.Rows());
        rig.T += 1;
        rig.Hear(Message(pods: 0x44));                                 // 241 s old: ignored
        Assert.Equal([("airpods:2013", "AirPods 3", 50, false, true)], rig.Rows());
        Assert.Contains("[AirPods] no recent list of Bluetooth devices connected to this PC (the Bluetooth device type is off or has not read yet); nothing is shown", rig.Diagnostics);
        rig.Connect(0x2013);
        rig.Hear(Message(pods: 0x44));
        Assert.Equal([("airpods:2013", "AirPods 3", 40, false, true)], rig.Rows());
    }

    [Fact]
    public async Task AfterForgettingTheListFromBeforeIsNotTrustedUntilANewerOne()
    {
        // Sleep or turning the type off: the earbuds may have gone while the PC slept, so the
        // list read before is not used again.
        await using var rig = BudsRig.AirPods();
        rig.Provider.ForgetReadings();
        await rig.StartAsync();
        rig.Hear(Capture);
        Assert.Empty(rig.Rows());
        Assert.Contains("[AirPods] no recent list of Bluetooth devices connected to this PC (the Bluetooth device type is off or has not read yet); nothing is shown", rig.Diagnostics);
        rig.Connect(0x2013);
        rig.Hear(Capture);
        Assert.Equal([("airpods:2013", "AirPods 3", 80, false, true)], rig.Rows());
    }

    /// <summary>Holds the next advertisement on the watcher's thread after it is decoded and before
    /// it is checked and kept, until the test releases it.</summary>
    private static (TaskCompletionSource Reached, TaskCompletionSource Release) HoldNextAdvertisement(BudsRig rig)
    {
        var reached = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        rig.Provider.BeforeKeeping = () =>
        {
            rig.Provider.BeforeKeeping = null;
            reached.SetResult();
            release.Task.Wait(TimeSpan.FromSeconds(10));
        };
        return (reached, release);
    }

    [Fact]
    public async Task AnAdvertisementInFlightWhenReadingsAreForgottenIsNotKeptFromTheListBefore()
    {
        // Review on #836: the connected-model check ran before the reader's lock, so an
        // advertisement could pass it, ForgetReadings (sleep, the type turned off) could clear
        // everything and stop trusting the list, and the advertisement was then kept anyway from
        // the list read before. The check now runs under the lock, after the forget.
        await using var rig = BudsRig.AirPods();
        await rig.StartAsync();
        var (reached, release) = HoldNextAdvertisement(rig);
        var hear = Task.Run(() => rig.Hear(Capture));                  // Windows' thread
        await reached.Task.WaitAsync(TimeSpan.FromSeconds(5));         // decoded, not yet kept
        rig.Provider.ForgetReadings();                                 // the PC goes to sleep
        release.SetResult();
        await hear.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Empty(rig.Rows());
        Assert.Contains("[AirPods] no recent list of Bluetooth devices connected to this PC (the Bluetooth device type is off or has not read yet): 1 advertisement(s) ignored", rig.Diagnostics);
    }

    [Fact]
    public async Task AnAdvertisementInFlightIsCheckedAgainstTheListWhenItIsKept()
    {
        await using var rig = BudsRig.AirPods();
        await rig.StartAsync();
        var (reached, release) = HoldNextAdvertisement(rig);           // no forget: your AirPods as usual
        var hear = Task.Run(() => rig.Hear(Message(pods: 0x77)));
        await reached.Task.WaitAsync(TimeSpan.FromSeconds(5));
        release.SetResult();
        await hear.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal([("airpods:2013", "AirPods 3", 70, false, true)], rig.Rows());
        (reached, release) = HoldNextAdvertisement(rig);
        hear = Task.Run(() => rig.Hear(Capture));
        await reached.Task.WaitAsync(TimeSpan.FromSeconds(5));
        rig.Provider.ForgetReadings();                                 // sleep ...
        rig.Connect(0x2013);                                           // ... and the Bluetooth reader's newer list
        release.SetResult();
        await hear.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal([("airpods:2013", "AirPods 3", 80, false, true)], rig.Rows());
    }

    [Theory]
    [InlineData(@"BTHENUM\{0000110B-0000-1000-8000-00805F9B34FB}_VID&0001004C_PID&2014\7&2B2A3C4D&0&A0B1C2D3E4F5_C00000000", 0x2014)]
    [InlineData(@"bthenum\{0000111e-0000-1000-8000-00805f9b34fb}_vid&0001004c_pid&200e\7&1&0&a0b1c2d3e4f5_c00000000", 0x200E)]
    [InlineData(@"BTHENUM\{00001124-0000-1000-8000-00805F9B34FB}_VID&000205AC_PID&030D\7&1&0&A0B1C2D3E4F5_C00000000", null)]   // Apple's USB vendor id
    [InlineData(@"BTHENUM\{0000110B-0000-1000-8000-00805F9B34FB}_LOCALMFG&0002\7&1&0&A0B1C2D3E4F5_C00000000", null)]
    [InlineData(@"BTHENUM\{0000110B-0000-1000-8000-00805F9B34FB}_VID&0001004C_PID&20\7&1", null)]
    [InlineData(@"BTHENUM\{0000110B-0000-1000-8000-00805F9B34FB}_VID&0001004C_PID&20145\7&1", null)]
    [InlineData(@"BTHENUM\DEV_A0B1C2D3E4F5\7&1", null)]
    public void TheAppleProductComesFromTheDeviceIdRecordInTheInstanceId(string instanceId, int? product) =>
        Assert.Equal(product is int value ? (ushort?)value : null, BluetoothPnpProvider.AppleProductOf(instanceId));

    [Fact]
    public void TheBluetoothReaderListsTheAppleProductOfEachConnectedDevice()
    {
        var board = new ConnectedBluetoothDevices(() => 5);
        new BluetoothPnpProvider(connectedDevices: board).HandleSnapshot(new BluetoothSnapshot([
            // a profile node first, then the root node without the record: the product id stays
            new BluetoothNode(@"BTHENUM\{0000110B-0000-1000-8000-00805F9B34FB}_VID&0001004C_PID&2014\7&2B2A3C4D&0&A0B1C2D3E4F5_C00000000", "My AirPods Pro", "OK", null, true),
            new BluetoothNode(@"BTHENUM\DEV_A0B1C2D3E4F5\1", "My AirPods Pro", "OK", null, true),
            new BluetoothNode(@"BTHENUM\DEV_223344556677\1", "Speaker", "OK", null, true),
            new BluetoothNode(@"BTHENUM\{0000110B-0000-1000-8000-00805F9B34FB}_LOCALMFG&0002\7&1&0&223344556677_C00000000", "Speaker", "OK", null, true)], []));
        Assert.Equal(new (string, ushort?)[] { ("223344556677", null), ("A0B1C2D3E4F5", 0x2014) },
            board.Latest!.Devices.OrderBy(d => d.Address, StringComparer.Ordinal).Select(d => (d.Address, d.AppleProduct)));
    }

    [Fact]
    public async Task TheRegistryGivesTheAirPodsReaderTheBluetoothReadersList()
    {
        var bluetooth = Substitute.For<IBluetoothSnapshotSource>();
        bluetooth.ReadAsync(default).ReturnsForAnyArgs(new BluetoothSnapshot([
            new BluetoothNode(@"BTHENUM\DEV_A0B1C2D3E4F5\1", "My AirPods Pro", "OK", null, true),
            new BluetoothNode(@"BTHENUM\{0000110B-0000-1000-8000-00805F9B34FB}_VID&0001004C_PID&2014\7&2B2A3C4D&0&A0B1C2D3E4F5_C00000000", "My AirPods Pro", "OK", null, true)], []));
        var providers = ProviderRegistry.Create(hid: Substitute.For<IHidTransport>(), bluetooth: bluetooth);
        await providers.OfType<BluetoothPnpProvider>().Single().PollAsync();
        var airPods = providers.OfType<AirPodsProvider>().Single();
        airPods.Project();
        Assert.Contains("[AirPods] connected to this PC: AirPods Pro 2", airPods.Diagnostics);
    }

    // ---- Fast Pair

    [Fact]
    public async Task FastPairListensForItsServiceAndShowsEarbudsAndCaseAtFullResolution()
    {
        await using var rig = BudsRig.FastPair();
        await rig.StartAsync();
        rig.Hear(Capture);                                             // Apple's: not ours
        Assert.Empty(rig.Rows());
        rig.HearFastPair(AccountData(FastPairAdvertisement.BatteryShow, 0x55, 0x80 | 64, 0x80 | 37));
        var statuses = rig.Provider.Project().Statuses;
        Assert.Equal([("fastpair:earbuds", "Fast Pair earbuds", 64, true, true, ""), ("fastpair:earbuds:case", "Fast Pair earbuds case", 37, true, true, "")],
            statuses.Select(s => (s.Key, s.Name, s.Level, s.Charging, s.Online, s.Approx)).ToList());
        Assert.All(statuses, s => Assert.Equal(("headset", "fastpair"), (s.Kind, s.Source)));
    }

    [Fact]
    public async Task FastPairASingleBatteryIsAHeadphone()
    {
        await using var rig = BudsRig.FastPair();
        await rig.StartAsync();
        rig.HearFastPair(AccountData(FastPairAdvertisement.BatteryShow, 72));
        Assert.Equal([("fastpair:headphones", "Fast Pair headphones", 72, false, true)], rig.Rows());
    }

    [Fact]
    public async Task FastPairTheLiveAdvertisementShowsTheKnownEarbudAndTheCase()
    {
        await using var rig = BudsRig.FastPair();
        await rig.StartAsync();
        rig.HearFastPair(LiveFastPair, rssi: -90);                     // as heard: two rooms away
        Assert.Empty(rig.Rows());
        rig.HearFastPair(LiveFastPair, rssi: -55);                     // left unknown, right 85 %, case 90 %
        Assert.Equal([("fastpair:earbuds", "Fast Pair earbuds", 85, false, true), ("fastpair:earbuds:case", "Fast Pair earbuds case", 90, false, true)], rig.Rows());
    }

    [Fact]
    public async Task FastPairAdvertisementsWithoutBatteriesAreOnlyCounted()
    {
        await using var rig = BudsRig.FastPair();
        await rig.StartAsync();
        rig.HearFastPair(AccountData());
        rig.HearFastPair(Convert.FromHexString("123456"));
        rig.HearFastPair(AccountData(FastPairAdvertisement.BatteryShow, 0x7F, 0xFF, 0x7F));
        Assert.Empty(rig.Rows());
        Assert.Contains("[Fast Pair] advertisement without battery values: 1 advertisement(s) ignored", rig.Diagnostics);
        Assert.Contains("[Fast Pair] pairing-mode advertisement (model id only, no battery): 1 advertisement(s) ignored", rig.Diagnostics);
        Assert.Contains("[Fast Pair] battery values all unknown: 1 advertisement(s) ignored", rig.Diagnostics);
    }

    [Fact]
    public async Task FastPairWeakSignalsAreIgnored()
    {
        await using var rig = BudsRig.FastPair();
        await rig.StartAsync();
        rig.HearFastPair(AccountData(FastPairAdvertisement.BatteryShow, 50, 50, 50), rssi: -85);
        Assert.Empty(rig.Rows());
    }

    // ---- the coordinator's lease: off means no watcher

    private static readonly ConnectedBluetoothDevice MyAirPods3 = new("A0B1C2D3E4F5", "My AirPods", "headset", true, 0x2013);

    private static ConnectedBluetoothDevices ConnectedAirPods3()
    {
        var connected = new ConnectedBluetoothDevices();
        connected.Publish([MyAirPods3]);
        return connected;
    }

    private static (PollingCoordinator Polling, FakeBleWatcherApi Api, BleAdvertisementHub Hub, AirPodsProvider AirPods, FastPairProvider FastPair) Coordinated()
    {
        var api = new FakeBleWatcherApi();
        var hub = new BleAdvertisementHub(api);
        var airPods = new AirPodsProvider(hub, listenFirst: TimeSpan.Zero, republish: BudsRig.Quiet, coalesce: TimeSpan.Zero, connected: ConnectedAirPods3());
        var fastPair = new FastPairProvider(hub, listenFirst: TimeSpan.Zero, republish: BudsRig.Quiet, coalesce: TimeSpan.Zero);
        return (new PollingCoordinator([new(airPods), new(fastPair)]), api, hub, airPods, fastPair);
    }

    [Fact]
    public async Task TurnedOffBeforeTheFirstPollNoWatcherEverStarts()
    {
        var (polling, api, hub, _, _) = Coordinated();
        using var _p = polling;
        polling.SetProviderEnabled("airpods", false);
        polling.SetProviderEnabled("fastpair", false);
        for (int i = 0; i < 3; i++) await polling.PollOnceAsync(force: true);
        Assert.Equal(0, api.Runs);
        Assert.Equal(0, hub.SessionsStarted);
        Assert.Empty(polling.Snapshot.Statuses);
    }

    [Fact]
    public async Task ResumeCannotExposeThePreviousListeningSession()
    {
        var (polling, api, hub, _, _) = Coordinated();
        using var lifetime = polling;
        polling.SetProviderEnabled("fastpair", false);
        await polling.PollOnceAsync();
        await FakeBleWatcherApi.Until(() => hub.Listening, "the AirPods watcher");
        api.Hear(FakeBleWatcherApi.Apple(Capture));
        await FakeBleWatcherApi.Until(() => polling.Snapshot.Statuses.Count > 0, "an AirPods reading");
        var revision = polling.Snapshot.Revision;
        polling.Suspend();
        polling.Resume();
        Assert.True(polling.Snapshot.Revision > revision);
        Assert.Empty(polling.Snapshot.Statuses);
        Assert.Empty(polling.Snapshot.FreshKeys);
    }

    [Fact]
    public async Task BothReadersShareOneWatcherWhichStopsOnlyWhenBothAreTurnedOff()
    {
        var (polling, api, hub, _, _) = Coordinated();
        using var _p = polling;
        await polling.PollOnceAsync();
        await FakeBleWatcherApi.Until(() => api.Runs == 1 && hub.Listening, "the shared watcher");
        api.Hear(FakeBleWatcherApi.Apple(Capture));
        await FakeBleWatcherApi.Until(() => polling.Snapshot.Statuses.Any(s => s.Key == "airpods:2013"), "the AirPods reading");
        polling.SetProviderEnabled("airpods", false);                  // AirPods off: its entry goes at once
        Assert.DoesNotContain(polling.Snapshot.Statuses, s => s.Key.StartsWith("airpods", StringComparison.Ordinal));
        await Task.Delay(100);
        Assert.True(hub.Listening);                                    // Fast Pair still listens
        Assert.Equal(1, api.Runs);
        polling.SetProviderEnabled("fastpair", false);
        await FakeBleWatcherApi.Until(() => !hub.Listening && api.Running == 0, "the watcher to stop at once");
        await polling.PollOnceAsync(force: true);
        Assert.Equal(1, api.Runs);                                     // nothing starts while both are off
        polling.SetProviderEnabled("airpods", true);
        await polling.PollOnceAsync(force: true);
        await FakeBleWatcherApi.Until(() => api.Runs == 2 && hub.Listening, "a new watcher once turned on");
        await polling.PollOnceAsync();
        Assert.DoesNotContain(polling.Snapshot.Statuses, s => s.Key.StartsWith("airpods", StringComparison.Ordinal));   // nothing kept from before
        polling.SetProviderEnabled("airpods", false);
        await FakeBleWatcherApi.Until(() => !hub.Listening && api.Running == 0, "the watcher to stop again");
    }

    private sealed class Seconds : TimeProvider
    {
        public long Now = 100;
        public override long TimestampFrequency => 1;
        public override long GetTimestamp() => Volatile.Read(ref Now);
    }

    [Fact]
    public async Task AFallbackPollsReadingIsNotShownAfterTheTypeIsTurnedOffAndOnAgain()
    {
        // Review on #747, end to end: three failed watches put AirPods on the coordinator's
        // one-shot fallback; that poll hears the earbuds and finishes. Turned off and on again
        // with no new advertisement, the restarted watch shows nothing from before.
        var api = new FakeBleWatcherApi { FailStart = new IOException("The Bluetooth LE advertisement watcher is aborted (Bluetooth off?).") };
        var hub = new BleAdvertisementHub(api);
        var connected = ConnectedAirPods3();
        var airPods = new AirPodsProvider(hub, listenFirst: TimeSpan.FromSeconds(5), republish: BudsRig.Quiet, coalesce: TimeSpan.Zero, connected: connected);
        var time = new Seconds();
        using var polling = new PollingCoordinator([new(airPods)], time);
        for (int failed = 1; failed <= 3; failed++)
        {
            long revision = polling.Snapshot.Revision;
            Interlocked.Add(ref time.Now, 61);                         // past any backoff
            await polling.PollOnceAsync();
            await FakeBleWatcherApi.Until(() => api.Runs == failed && api.Running == 0 && polling.Snapshot.Revision > revision, $"failed watch {failed}");
        }
        api.FailStart = null;
        Interlocked.Add(ref time.Now, 61);
        var fallback = polling.PollOnceAsync();
        await api.Started.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(4, api.Runs);
        api.Hear(FakeBleWatcherApi.Apple(Message(status: 0x75, pods: 0x99, flags: 0x76)));
        await fallback.WaitAsync(TimeSpan.FromSeconds(10));
        await FakeBleWatcherApi.Until(() => polling.Snapshot.Statuses.Count(s => s.Key.StartsWith("airpods", StringComparison.Ordinal)) == 2, "the fallback poll's reading");
        await hub.Idle.WaitAsync(TimeSpan.FromSeconds(5));             // the one-shot listener has stopped
        polling.SetProviderEnabled("airpods", false);
        polling.SetProviderEnabled("airpods", true);
        await polling.PollOnceAsync();                                 // a new watch and its first publication
        await FakeBleWatcherApi.Until(() => api.Runs == 5 && hub.Listening, "the new watch");
        Assert.DoesNotContain(polling.Snapshot.Statuses, s => s.Key.StartsWith("airpods", StringComparison.Ordinal));
        connected.Publish([MyAirPods3]);                               // the Bluetooth reader's next list
        api.Hear(FakeBleWatcherApi.Apple(Capture));
        await FakeBleWatcherApi.Until(() => polling.Snapshot.Statuses.Any(s => s.Key == "airpods:2013" && s.Level == 80), "the new reading");
        polling.SetProviderEnabled("airpods", false);
        await FakeBleWatcherApi.Until(() => !hub.Listening && api.Running == 0, "the watcher to stop");
    }

    [Fact]
    public async Task AFallbackPollsReadingIsNotShownAfterSleepAndResume()
    {
        // Review on #747: Suspend made the provider forget, but the coordinator still merged the
        // rows that poll had published. After resume, with no new advertisement and the next
        // publication held back, the earbuds and case must be gone; a watch that then fails
        // must not bring them back as stale rows either.
        var api = new FakeBleWatcherApi { FailStart = new IOException("The Bluetooth LE advertisement watcher is aborted (Bluetooth off?).") };
        var hub = new BleAdvertisementHub(api);
        var airPods = new AirPodsProvider(hub, listenFirst: TimeSpan.FromSeconds(5), republish: BudsRig.Quiet, coalesce: TimeSpan.Zero, connected: ConnectedAirPods3());
        var time = new Seconds();
        using var polling = new PollingCoordinator([new(airPods)], time);
        for (int failed = 1; failed <= 3; failed++)
        {
            long revision = polling.Snapshot.Revision;
            Interlocked.Add(ref time.Now, 61);
            await polling.PollOnceAsync();
            await FakeBleWatcherApi.Until(() => api.Runs == failed && api.Running == 0 && polling.Snapshot.Revision > revision, $"failed watch {failed}");
        }
        api.FailStart = null;
        Interlocked.Add(ref time.Now, 61);
        var fallback = polling.PollOnceAsync();
        await api.Started.WaitAsync(TimeSpan.FromSeconds(5));
        api.Hear(FakeBleWatcherApi.Apple(Message(status: 0x75, pods: 0x99, flags: 0x76)));
        await fallback.WaitAsync(TimeSpan.FromSeconds(10));
        await FakeBleWatcherApi.Until(() => polling.Snapshot.Statuses.Count(s => s.Key.StartsWith("airpods", StringComparison.Ordinal)) == 2, "the fallback poll's reading");
        await hub.Idle.WaitAsync(TimeSpan.FromSeconds(5));             // the one-shot listener has stopped
        long before = polling.Snapshot.Revision;
        polling.Suspend();
        polling.Resume();                                              // no poll yet: the next publication is held back
        var resumed = polling.Snapshot;
        Assert.DoesNotContain(resumed.Statuses, s => s.Key.StartsWith("airpods", StringComparison.Ordinal));
        Assert.True(resumed.Revision > before);                        // the tray's next snapshot copy sees the change
        api.FailStart = new IOException("The Bluetooth LE advertisement watcher is aborted (Bluetooth off?).");
        int runs = api.Runs;
        await polling.PollOnceAsync();                                 // the first watch after resume fails
        await FakeBleWatcherApi.Until(() => api.Runs == runs + 1 && api.Running == 0 && polling.Snapshot.Errors.Count == 1, "the failed watch after resume");
        Assert.DoesNotContain(polling.Snapshot.Statuses, s => s.Key.StartsWith("airpods", StringComparison.Ordinal));
    }

    [Fact]
    public void TheWholeRegistryFitsOneCoordinator()
    {
        var providers = ProviderRegistry.Create(hid: Substitute.For<IHidTransport>());
        Assert.Contains(providers, p => p is AirPodsProvider);
        Assert.Contains(providers, p => p is FastPairProvider);
        using var polling = new PollingCoordinator(providers.Select(p => new PollRegistration(p)));
        Assert.Equal(providers.Count, polling.Snapshot.Diagnostics.Count);
    }
}
