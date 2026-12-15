using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers;
using HaloBattery.Core.Providers.Vendors.Earbuds;
using HaloBattery.Core.Scheduling;
using HaloBattery.Core.Transport;

namespace HaloBattery.Tests;

/// <summary>A scripted RFCOMM transport: never opens a socket.</summary>
internal sealed class FakeRfcomm : IRfcommTransport
{
    public readonly List<(ulong Address, int Channel)> Connects = [];
    public readonly List<FakeRfcommConnection> Connections = [];
    public Exception? Fail;
    public Func<FakeRfcommConnection> Next = () => new([]);

    public Task<IRfcommConnection> ConnectAsync(ulong address, int channel, TimeSpan timeout, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (Connects) Connects.Add((address, channel));
        if (Fail is not null) return Task.FromException<IRfcommConnection>(Fail);
        var connection = Next();
        lock (Connections) Connections.Add(connection);
        return Task.FromResult<IRfcommConnection>(connection);
    }

    public static FakeRfcommConnection Replying(params byte[][] chunks) => new(chunks);
}

internal sealed class FakeRfcommConnection(IEnumerable<byte[]> chunks, bool hang = false, bool closeAtEnd = false) : IRfcommConnection
{
    private readonly Queue<byte[]> chunks = new(chunks);
    public readonly List<byte[]> Sent = [];
    public readonly TaskCompletionSource Receiving = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public volatile bool Disposed;
    /// <summary>Holds every reply until it completes.</summary>
    public Task? Hold { get; init; }

    public Task SendAsync(byte[] data, TimeSpan timeout, CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(Disposed, this);
        Sent.Add(data.ToArray());
        return Task.CompletedTask;
    }

    public async Task<int> ReceiveAsync(byte[] buffer, TimeSpan timeout, CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(Disposed, this);
        Receiving.TrySetResult();
        if (Hold is not null) await Hold.WaitAsync(cancellationToken);
        if (hang) await Task.Delay(Timeout.Infinite, cancellationToken);
        if (chunks.Count == 0) return closeAtEnd ? 0 : throw new TimeoutException();
        byte[] chunk = chunks.Dequeue();
        chunk.CopyTo(buffer, 0);
        return chunk.Length;
    }

    public void Dispose() => Disposed = true;
}

/// <summary>#663: the HUAWEI FreeBuds reader with a fake RFCOMM transport, a fake list of
/// connected devices and a scripted monotonic clock.</summary>
public sealed class HuaweiBudsProviderTests
{
    private const string Address = "AABBCCDDEEFF";
    private static readonly byte[] Tx = HuaweiBudsProtocolTests.Tx, Rx = HuaweiBudsProtocolTests.Rx;
    private const string NoEntry = "no entry from this reader; Windows' own Bluetooth level stays";

    private sealed class Rig
    {
        public double T = 1000;
        public readonly FakeRfcomm Rfcomm = new();
        public readonly ConnectedBluetoothDevices Board;
        public readonly HuaweiBudsProvider Provider;
        public Rig() { Board = new(() => T); Provider = new(Board, Rfcomm, () => T, TimeSpan.FromHours(1)); }
        public void Connected(params ConnectedBluetoothDevice[] devices) => Board.Publish(devices);
        public void FreeBuds(string name = "FreeBuds") => Connected(new ConnectedBluetoothDevice(Address, name, "headset"));
        public Task<IReadOnlyList<DeviceStatus>> Poll() => Provider.PollAsync();
        public string Diagnostics => string.Join("\n", Provider.Diagnostics);
    }

    [Fact]
    public async Task DisconnectDuringReadDiscardsTheReplyAndCachedRows()
    {
        var rig = new Rig();
        rig.FreeBuds();
        rig.Rfcomm.Next = () => { rig.Connected(); return FakeRfcomm.Replying(Rx); };
        var cycle = await rig.Provider.CycleAsync(CancellationToken.None);
        Assert.Single(rig.Rfcomm.Connects);
        Assert.Empty(cycle.Statuses);
        Assert.Empty(cycle.Fresh);
        rig.FreeBuds();
        Assert.Empty(await rig.Poll());
    }

    [Fact]
    public async Task ForgottenSessionCannotRestoreDiagnosticsOrRows()
    {
        var rig = new Rig();
        rig.FreeBuds();
        rig.Rfcomm.Next = () => { rig.Provider.ForgetReadings(); return FakeRfcomm.Replying(Rx); };
        Assert.Empty(await rig.Poll());
        Assert.Single(rig.Rfcomm.Connects);
        Assert.Empty(rig.Provider.Diagnostics);
    }

    [Fact]
    public async Task ReportMasksKeysWithoutChangingDeviceIdentity()
    {
        var rig = new Rig();
        rig.FreeBuds();
        rig.Rfcomm.Next = () => FakeRfcomm.Replying(Rx);
        var statuses = await rig.Poll();
        var report = HaloBattery.Core.Diagnostics.DiagnosticsReport.Generate(new()
        {
            Results = statuses,
            HistoryLines = ["huawei:" + Address],
            RecentLogLines = ["huawei:" + Address + ":case"]
        });
        Assert.DoesNotContain(Address, report);
        Assert.Contains("[huawei:xx:xx:xx:xx:EE:FF:case]", report);
        Assert.Contains(statuses, status => status.Key == "huawei:" + Address);
    }

    [Fact]
    public async Task ProviderMasksAddressesInDeviceNamesAndUnexpectedReplies()
    {
        var rig = new Rig();
        rig.FreeBuds("FreeBuds aa:bb:cc:dd:ee:ff");
        rig.Rfcomm.Next = () => FakeRfcomm.Replying(Convert.FromHexString(Address));
        Assert.Empty(await rig.Poll());
        Assert.DoesNotContain("aa:bb", rig.Diagnostics);
        Assert.DoesNotContain("AA BB", rig.Diagnostics);
        Assert.Contains("xx:xx:xx:xx:EE:FF", rig.Diagnostics);
    }

    [Fact]
    public async Task EarbudsNamedJustFreeBudsAreRead()
    {
        // #663: the reporter's Windows names the earbuds just "FreeBuds"; the test build looked for "FreeBuds Pro 5".
        var rig = new Rig();
        rig.Rfcomm.Next = () => FakeRfcomm.Replying(Rx[..7], Rx[7..]);
        rig.FreeBuds();
        var statuses = await rig.Poll();
        Assert.Equal(new[] { (0xAABBCCDDEEFFUL, 1) }, rig.Rfcomm.Connects);
        var connection = Assert.Single(rig.Rfcomm.Connections);
        Assert.Equal(new[] { Tx }, connection.Sent);
        Assert.True(connection.Disposed);                     // closed right after the answer
        var buds = statuses.Single(s => s.Key == "huawei:" + Address);
        var @case = statuses.Single(s => s.Key == "huawei:" + Address + ":case");
        Assert.Equal(("FreeBuds", 83, true, true, true, "headset", "huawei_buds", false), (buds.Name, buds.Level, buds.Charging, buds.ChargingKnown, buds.Online, buds.Kind, buds.Source, buds.PollingStale));
        Assert.Equal(("FreeBuds case", 69, true, true), (@case.Name, @case.Level, @case.Charging, @case.Online));
        Assert.Equal(2, statuses.Count);
        Assert.DoesNotContain(Address, rig.Diagnostics);      // never the full address
        Assert.DoesNotContain("AA:BB", rig.Diagnostics);
        Assert.Contains("[HUAWEI FreeBuds] FreeBuds (xx:xx:xx:xx:EE:FF): left 83%, right 83%, case 69%, overall 83%, charging flags 010101, read 0 s ago", rig.Diagnostics);
    }

    [Theory]
    [InlineData("HUAWEI FreeBuds Pro 5", "")]
    [InlineData("freebuds 6i", "")]
    [InlineData("HUAWEI FreeClip", "headset")]
    public async Task OtherFreeBudsAndHuaweiEarbudNamesAreRead(string name, string kind)
    {
        var rig = new Rig();
        rig.Rfcomm.Next = () => FakeRfcomm.Replying(Rx);
        rig.Connected(new ConnectedBluetoothDevice(Address, name, kind));
        var statuses = await rig.Poll();
        Assert.Single(rig.Rfcomm.Connects);
        Assert.Equal([name, name + " case"], statuses.Select(s => s.Name));
    }

    [Fact]
    public async Task OtherDevicesAreNeverContacted()
    {
        var rig = new Rig();
        rig.Connected(
            new ConnectedBluetoothDevice("112233445566", "WH-1000XM5", "headset"),
            new ConnectedBluetoothDevice("223344556677", "Galaxy Buds2 Pro", "headset"),
            new ConnectedBluetoothDevice("334455667788", "HUAWEI P60 Pro", "phone"),
            new ConnectedBluetoothDevice("445566778899", "HUAWEI MateBook keyboard", ""),
            new ConnectedBluetoothDevice("5566778899AA", "HUAWEI FreeBuds 6i", "headset", Classic: false));
        Assert.Empty(await rig.Poll());
        Assert.Empty(rig.Rfcomm.Connects);
        Assert.Contains("[HUAWEI FreeBuds] HUAWEI P60 Pro (xx:xx:xx:xx:77:88): not an audio device (kind phone); not contacted", rig.Diagnostics);
        Assert.Contains("[HUAWEI FreeBuds] HUAWEI MateBook keyboard (xx:xx:xx:xx:88:99): not an audio device (kind unknown); not contacted", rig.Diagnostics);
        Assert.Contains("[HUAWEI FreeBuds] HUAWEI FreeBuds 6i (xx:xx:xx:xx:99:AA): connected over Bluetooth LE only; not contacted", rig.Diagnostics);

        var none = new Rig();
        none.Connected(new ConnectedBluetoothDevice("112233445566", "WH-1000XM5", "headset"));
        Assert.Empty(await none.Poll());
        Assert.Equal("[HUAWEI FreeBuds] no connected Bluetooth device named FreeBuds or HUAWEI", none.Diagnostics);
    }

    [Fact]
    public async Task ARefusedConnectionGivesNoEntryAndSaysWhy()
    {
        var rig = new Rig();
        rig.Rfcomm.Fail = new RfcommException("connect", 10061);
        rig.FreeBuds();
        Assert.Empty(await rig.Poll());
        Assert.Equal("[HUAWEI FreeBuds] FreeBuds (xx:xx:xx:xx:EE:FF) channel 1: connection refused or failed at connect " +
            "(WSAECONNREFUSED 10061, refused by the device); " + NoEntry, Assert.Single(rig.Provider.Diagnostics));
    }

    [Fact]
    public async Task NoAnswerToTheConnectionGivesNoEntry()
    {
        var rig = new Rig();
        rig.Rfcomm.Fail = new TimeoutException();
        rig.FreeBuds();
        Assert.Empty(await rig.Poll());
        Assert.Equal("[HUAWEI FreeBuds] FreeBuds (xx:xx:xx:xx:EE:FF) channel 1: no answer to the connection within 6 s; " + NoEntry,
            Assert.Single(rig.Provider.Diagnostics));
    }

    [Fact]
    public async Task NoBatteryReplyGivesNoEntryAndShowsWhatWasReceived()
    {
        var rig = new Rig();
        rig.Rfcomm.Next = () => FakeRfcomm.Replying(new byte[] { 0x00, 0x11, 0x22 });
        rig.FreeBuds();
        Assert.Empty(await rig.Poll());
        Assert.True(Assert.Single(rig.Rfcomm.Connections).Disposed);
        Assert.Equal([
            "[HUAWEI FreeBuds] FreeBuds (xx:xx:xx:xx:EE:FF) channel 1: connected, sent 5A 00 09 00 01 08 01 00 02 00 03 00 FB B9",
            "[HUAWEI FreeBuds] FreeBuds (xx:xx:xx:xx:EE:FF) channel 1: no battery reply within 3 s; received 3 byte(s): 00 11 22; " + NoEntry],
            rig.Provider.Diagnostics);

        var closed = new Rig();
        closed.Rfcomm.Next = () => new FakeRfcommConnection([], closeAtEnd: true);
        closed.FreeBuds();
        Assert.Empty(await closed.Poll());
        Assert.Contains("channel 1: the earbuds closed the channel without a battery reply; received 0 byte(s); " + NoEntry, closed.Diagnostics);
    }

    [Fact]
    public async Task AnotherFrameIsIgnoredAndTheBatteryAfterItRead()
    {
        var rig = new Rig();
        byte[] other = HuaweiBudsProtocol.Encode(0x0107, [(1, [0x01])]);
        rig.Rfcomm.Next = () => FakeRfcomm.Replying(other, Rx);
        rig.FreeBuds();
        Assert.Equal(2, (await rig.Poll()).Count);
        Assert.Contains("channel 1: other frame 0107 ignored", rig.Diagnostics);
    }

    [Fact]
    public async Task OneSessionEveryFiveMinutesAndTheLastReadingBetween()
    {
        var rig = new Rig();
        rig.Rfcomm.Next = () => FakeRfcomm.Replying(Rx);
        rig.FreeBuds();
        var first = await rig.Provider.CycleAsync(CancellationToken.None);
        Assert.Equal(["huawei:" + Address, "huawei:" + Address + ":case"], first.Fresh.Order(StringComparer.Ordinal));

        rig.T += 60; rig.FreeBuds();
        var between = await rig.Provider.CycleAsync(CancellationToken.None);
        Assert.Single(rig.Rfcomm.Connects);                    // no second session
        Assert.Equal(2, between.Statuses.Count);
        Assert.All(between.Statuses, s => Assert.True(s.Online));
        Assert.Empty(between.Fresh);                            // shown, but not a new reading
        Assert.Contains("FreeBuds (xx:xx:xx:xx:EE:FF): next read in 240 s", rig.Diagnostics);

        rig.T += 240; rig.FreeBuds();
        rig.Rfcomm.Next = () => FakeRfcomm.Replying();           // the next session gets no reply
        var noReply = await rig.Poll();
        Assert.Equal(2, rig.Rfcomm.Connects.Count);
        Assert.Equal(new[] { Tx }, rig.Rfcomm.Connections[1].Sent);
        Assert.Equal(2, noReply.Count);                          // the last reading stays
        Assert.All(noReply, s => Assert.True(s.Online));

        rig.T += 61; rig.FreeBuds();                             // 361 s old: greyed
        var old = await rig.Poll();
        Assert.Equal(2, rig.Rfcomm.Connects.Count);
        Assert.All(old, s => Assert.Equal((false, true, false, false), (s.Online, s.PollingStale, s.Charging, s.ChargingKnown)));

        for (int i = 0; i < 6; i++) { rig.T += 300; rig.FreeBuds(); await rig.Poll(); }
        Assert.Empty(await rig.Poll());                          // over 30 minutes old: dropped
        Assert.Equal(8, rig.Rfcomm.Connects.Count);              // still at most one session per 300 s
    }

    [Fact]
    public async Task DisconnectingForgetsTheReading()
    {
        var rig = new Rig();
        rig.Rfcomm.Next = () => FakeRfcomm.Replying(Rx);
        rig.FreeBuds();
        Assert.Equal(2, (await rig.Poll()).Count);
        rig.T += 10; rig.Connected();
        Assert.Empty(await rig.Poll());
        Assert.Contains("[HUAWEI FreeBuds] xx:xx:xx:xx:EE:FF: no longer connected; reading dropped", rig.Diagnostics);
        rig.T += 10; rig.FreeBuds();
        Assert.Empty(await rig.Poll());                          // back, but not asked again before 300 s
        Assert.Single(rig.Rfcomm.Connects);
    }

    [Fact]
    public async Task EarbudsThatDisconnectWhileTheReplyIsAwaitedGetNoEntry()
    {
        // Review on #780: Windows can publish a newer list without the earbuds while the session
        // waits for the reply. That reply must not be shown or cached, and an earlier reading
        // of the same earbuds must not be shown either.
        var rig = new Rig();
        rig.Rfcomm.Next = () => FakeRfcomm.Replying(Rx);
        rig.FreeBuds();
        Assert.Equal(2, (await rig.Poll()).Count);                   // an earlier reading
        rig.T += 300; rig.FreeBuds();
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var connection = new FakeRfcommConnection([Rx]) { Hold = release.Task };
        rig.Rfcomm.Next = () => connection;
        var poll = rig.Poll();
        await connection.Receiving.Task.WaitAsync(TimeSpan.FromSeconds(5));
        rig.Connected();                                             // the earbuds disconnect meanwhile
        release.SetResult();                                         // then the reply arrives
        Assert.Empty(await poll.WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.True(connection.Disposed);
        Assert.Contains("FreeBuds (xx:xx:xx:xx:EE:FF): disconnected while the reply was awaited; reply dropped, " + NoEntry, rig.Diagnostics);
        rig.T += 10; rig.FreeBuds();                                 // back before the next session is due
        Assert.Empty(await rig.Poll());                              // nothing was cached
        Assert.Equal(2, rig.Rfcomm.Connects.Count);
    }

    [Fact]
    public async Task ANewerListThatStillHasTheEarbudsKeepsTheReply()
    {
        var rig = new Rig();
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var connection = new FakeRfcommConnection([Rx]) { Hold = release.Task };
        rig.Rfcomm.Next = () => connection;
        rig.FreeBuds();
        var poll = rig.Poll();
        await connection.Receiving.Task.WaitAsync(TimeSpan.FromSeconds(5));
        rig.Connected(new ConnectedBluetoothDevice("112233445566", "WH-1000XM5", "headset"),
            new ConnectedBluetoothDevice(Address, "FreeBuds", "headset"));   // a newer list, earbuds still in it
        release.SetResult();
        Assert.Equal(2, (await poll.WaitAsync(TimeSpan.FromSeconds(5))).Count);
    }

    [Fact]
    public async Task TurningOffOrSleepForgetsAndWaitsForANewListOfDevices()
    {
        var rig = new Rig();
        rig.Rfcomm.Next = () => FakeRfcomm.Replying(Rx);
        rig.FreeBuds();
        await rig.Poll();
        rig.Provider.ForgetReadings();
        Assert.Empty(rig.Provider.Diagnostics);
        rig.T += 300;
        Assert.Empty(await rig.Poll());                          // the list from before is not trusted
        Assert.Single(rig.Rfcomm.Connects);
        Assert.Contains("no recent list of connected Bluetooth devices", rig.Diagnostics);
        rig.FreeBuds();
        Assert.Equal(2, (await rig.Poll()).Count);
        Assert.Equal(2, rig.Rfcomm.Connects.Count);
    }

    [Fact]
    public async Task AReadingShownBeforeSleepIsGoneAfterResume()
    {
        // Review on #780: Suspend made the reader forget, but the coordinator still showed the
        // rows it had published. After resume, with the next publication held back (no poll
        // yet), the earbuds and case must not be shown.
        var rig = new Rig();
        rig.Rfcomm.Next = () => FakeRfcomm.Replying(Rx);
        rig.FreeBuds();
        using var polling = new PollingCoordinator([new(rig.Provider)]);
        var before = await polling.PollOnceAsync();                 // the watch's first publication
        Assert.Equal(2, before.Statuses.Count(s => s.Key.StartsWith("huawei:", StringComparison.Ordinal)));
        polling.Suspend();
        polling.Resume();
        Assert.DoesNotContain(polling.Snapshot.Statuses, s => s.Key.StartsWith("huawei:", StringComparison.Ordinal));
        Assert.NotNull(polling.SnapshotIfNewerThan(before.Revision));
    }

    [Fact]
    public async Task AnOldListOfConnectedDevicesCountsAsNone()
    {
        var rig = new Rig();
        Assert.Empty(await rig.Poll());
        rig.FreeBuds();
        rig.T += HuaweiBudsProvider.SnapshotMaxAgeSeconds + 1;
        Assert.Empty(await rig.Poll());
        Assert.Empty(rig.Rfcomm.Connects);
        Assert.Equal("[HUAWEI FreeBuds] no recent list of connected Bluetooth devices (the Bluetooth reader is off or has not read yet); nothing is contacted",
            rig.Diagnostics);
    }

    [Fact]
    public async Task CancellationClosesTheChannel()
    {
        var rig = new Rig();
        var connection = new FakeRfcommConnection([], hang: true);
        rig.Rfcomm.Next = () => connection;
        rig.FreeBuds();
        using var cancel = new CancellationTokenSource();
        var poll = rig.Provider.PollAsync(cancel.Token);
        await connection.Receiving.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.False(connection.Disposed);
        cancel.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => poll);
        Assert.True(connection.Disposed);
        Assert.Empty(await rig.Poll());                          // nothing kept from the cancelled session
    }

    [Fact]
    public async Task TheWatchPublishesTheReadingAsFresh()
    {
        var rig = new Rig();
        rig.Rfcomm.Next = () => FakeRfcomm.Replying(Rx);
        rig.FreeBuds();
        var published = new List<BackgroundDeviceUpdate>();
        using var cancel = new CancellationTokenSource();
        var watch = rig.Provider.WatchAsync(update => { lock (published) published.Add(update); }, cancel.Token);
        await FakeBleWatcherApi.Until(() => { lock (published) return published.Count > 0; }, "the first publication");
        BackgroundDeviceUpdate first;
        lock (published) first = published[0];
        Assert.Equal(2, first.Statuses.Count);
        Assert.Equal(2, first.FreshKeys.Count);
        cancel.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => watch);
    }

    [Fact]
    public void WindowsOwnEntryForTheSameEarbudsIsHidden()
    {
        var windows = new DeviceStatus("bt:" + Address, "FreeBuds", 80, Online: true, Source: "bluetooth", Kind: "headset");
        var other = new DeviceStatus("bt:112233445566", "WH-1000XM5", 60, Online: true, Source: "bluetooth", Kind: "headset");
        var buds = new DeviceStatus("huawei:" + Address, "FreeBuds", 83, Source: "huawei_buds", Kind: "headset");
        var @case = new DeviceStatus("huawei:" + Address + ":case", "FreeBuds case", 69, Source: "huawei_buds", Kind: "headset");
        Assert.Equal(["huawei:" + Address, "huawei:" + Address + ":case", "bt:112233445566"],
            DeviceDeduplicator.Merge([windows, other, buds, @case]).Select(s => s.Key));
        // also while the HUAWEI reading is greyed between sessions
        var grey = buds with { Online = false, PollingStale = true };
        Assert.DoesNotContain(DeviceDeduplicator.Merge([windows, grey]), s => s.Key == windows.Key);
        // only the case known: still the same earbuds
        Assert.DoesNotContain(DeviceDeduplicator.Merge([windows, @case]), s => s.Key == windows.Key);
        // without a HUAWEI reading Windows' own entry stays
        Assert.Contains(DeviceDeduplicator.Merge([windows, other]), s => s.Key == windows.Key);
        // another source with a look-alike key does not hide it
        Assert.Contains(DeviceDeduplicator.Merge([windows, buds with { Source = "other" , Name = "X" }]), s => s.Key == windows.Key);
    }

    [Fact]
    public void TheBluetoothReaderListsConnectedDevicesWithOrWithoutALevel()
    {
        var board = new ConnectedBluetoothDevices(() => 5);
        var provider = new BluetoothPnpProvider(connectedDevices: board);
        provider.HandleSnapshot(new BluetoothSnapshot([
            new BluetoothNode(@"BTHENUM\DEV_AABBCCDDEEFF\1", "FreeBuds", "OK", 80, true),
            new BluetoothNode(@"BTHENUM\DEV_223344556677\1", "Speaker", "OK", null, true),
            new BluetoothNode(@"BTHENUM\{0000110B-0000-1000-8000-00805F9B34FB}_LOCALMFG&0002\7&1&0&223344556677_C00000000", "Speaker", "OK", null, true),
            new BluetoothNode(@"BTHLE\DEV_112233445566\1", "LE Mouse", "OK", 50, true),
            new BluetoothNode(@"BTHENUM\DEV_334455667788\1", "Away", "OK", 50, false)], []));
        var snapshot = board.Latest!;
        Assert.Equal((1L, 5.0), (snapshot.Version, snapshot.At));
        Assert.Equal(new[] { ("112233445566", "LE Mouse", false), ("223344556677", "Speaker", true), ("AABBCCDDEEFF", "FreeBuds", true) },
            snapshot.Devices.OrderBy(d => d.Address, StringComparer.Ordinal).Select(d => (d.Address, d.Name, d.Classic)));
        Assert.Equal("headset", snapshot.Devices.Single(d => d.Name == "Speaker").Kind);
        provider.HandleSnapshot(new BluetoothSnapshot([], []) { IsValid = false });
        Assert.Equal(1, board.Latest!.Version);                  // an invalid snapshot publishes nothing
    }

    [Fact]
    public void TheRegistryWiresTheReaderOffByDefault()
    {
        var providers = ProviderRegistry.Create(hid: NSubstitute.Substitute.For<IHidTransport>());
        Assert.Single(providers.OfType<HuaweiBudsProvider>());
        Assert.Contains(HuaweiBudsProvider.ProviderName, HaloBattery.Core.Config.ProviderPolicy.OptIn);
        Assert.Equal(1, HuaweiBudsProvider.Channel);
        Assert.Equal("HUAWEI FreeBuds (experimental)", new HaloBattery.Core.Localization.Localizer().Translate("provider.huawei_buds", "en"));
    }
}
