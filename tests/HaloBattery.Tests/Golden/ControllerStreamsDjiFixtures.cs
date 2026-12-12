using System.Text.Json;
using HaloBattery.Core.Providers.Vendors;

namespace HaloBattery.Tests.Golden;

public static partial class ControllerStreamsAdapters
{
    private const string DjiHidPath = @"\\?\hid#vid_2ca3&pid_4011&mi_03&col01#8&1a2b3c4d&0&0000#{4d1e55b2-f16f-11cf-88cb-001111000030}";
    private static readonly byte[] DjiStatusFrame = Convert.FromHexString("557604a65a020000005b03036600030000000020002100000000000000000000000000000000000000000000030000001e00000002010000001a982404010078000000000000000000000000000000000000000002020000001a9824044100780000000000000000000000000000000000000000c3f2");
    private static readonly byte[] DjiOffFrame = Convert.FromHexString("555604675a020000005b03034600030000000020003100000000000000000000000000000000000000000000010000001e00000002010000001a9824040100780000000000000000000000000000000000000000755c");
    private static readonly byte[] DjiIdentityFrame = Convert.FromHexString("55b604125a020000005b0303a60001000000001200110302385043545036463031354d37415504000000000664636165396606000000000c444a49204d6963204d696e690101000000120011030242334d5450364a3031343838395804010000000630393935393906010000000e444a49204d6963204d696e6920320102000000120011030242334d5450364a3031345237584804020000000666653037333906020000000e444a49204d6963204d696e69203267d9");
    private static async Task DisposeSourceProvider(object provider)
    { if (provider is IAsyncDisposable asyncDisposable) await asyncDisposable.DisposeAsync(); else if (provider is IDisposable disposable) disposable.Dispose(); }
    private static async Task<IReadOnlyList<Snapshot>> RunDjiSourceAsync(string sourceTest)
    {
        string test = sourceTest.Split('.').Last(); var f = new Fixture("dji"); using var usb = new DjiSourceUsb();
        var provider = new DjiProvider(f, f.Clock, usb, f); var result = new List<Snapshot>();
        void Presence()
        {
            f.Steps.Clear(); f.Enumerations.Clear(); bool present = provider.ReceiverPresent();
            result.Add(new("receiver_present", f.Steps.ToArray(), JsonSerializer.SerializeToElement(present), JsonSerializer.SerializeToElement(f.Enumerations), true));
        }
        try
        {
            switch (test)
            {
                case "test_the_receiver_is_found_by_its_hid_path": f.PresencePaths = new HashSet<string> { DjiHidPath, @"\\?\hid#vid_046d&pid_c547&mi_02#x#{4d1e55b2}" }; Presence(); break;
                case "test_nothing_plugged_in": Presence(); break;
                case "test_another_dji_product_or_another_vendor_is_not_the_receiver": f.PresencePaths = new HashSet<string> { DjiHidPath.Replace("pid_4011", "pid_1020", StringComparison.Ordinal) }; Presence(); f.PresencePaths = new HashSet<string> { DjiHidPath.Replace("vid_2ca3", "vid_046d", StringComparison.Ordinal) }; Presence(); break;
                case "test_without_the_windows_list_hidapi_is_asked": f.PresencePaths = null; f.Entries = [JsonSerializer.SerializeToElement(new { product_id = 0x4011 })]; Presence(); f.Entries = [JsonSerializer.SerializeToElement(new { product_id = 0x1020 })]; Presence(); Assert.Equal(2, f.EnumerateCalls); break;
                case "test_a_failing_listing_means_not_present": f.PresenceError = true; Presence(); break;
                case "test_no_receiver_no_reader": for (int i = 0; i < 3; i++) result.Add(await Poll(f, provider)); Assert.Equal(3, f.PresenceCalls); break;
                case "test_without_pyusb_nothing_is_started": usb.Available = false; f.PresencePaths = new HashSet<string> { DjiHidPath }; result.Add(await Poll(f, provider)); Assert.Equal(0, f.PresenceCalls); break;
                default: throw new InvalidDataException(sourceTest);
            }
            Assert.Equal(0, usb.OpenAttempts); Assert.Equal(0, f.Opens); return result;
        }
        finally { await DisposeSourceProvider(provider); }
    }
    public static async Task ReplayAdditionalDjiSourceAsync(string name)
    {
        var f = new Fixture("dji"); using var usb = new DjiSourceUsb(); var cache = new DjiReceiverCache(f.Clock);
        var provider = new DjiProvider(f, f.Clock, usb, f, start: false, cache: cache);
        void Tx(string slot, string serial, int gauge, bool charging = false, double seenAgo = 0, bool gone = false)
        {
            var before = cache.SnapshotState(); var state = before.State.ToDictionary(p => p.Key, p => p.Value);
            var info = before.Info.ToDictionary(p => p.Key, p => p.Value);
            state[slot] = new(int.Parse(slot[^1..], System.Globalization.CultureInfo.InvariantCulture), gauge, charging, "00", Seen: f.Clock.Now - seenAgo, Gone: gone ? f.Clock.Now : null);
            info[slot] = new Dictionary<string, string> { ["serial"] = serial, ["product"] = "DJI Mic Mini 2", ["firmware"] = "2.3.17.0" };
            cache.RestoreState(before with { State = state, Info = info });
        }
        async Task<HaloBattery.Core.Abstractions.DeviceStatus[]> Read() => (await provider.PollAsync()).ToArray();
        try
        {
            switch (name)
            {
                case "test_keys_and_names_come_from_the_identity":
                    Tx("tx1", "B3MTP6J014889X", 3); var status = Assert.Single(await Read());
                    Assert.Equal("dji:B3MTP6J014889X", status.Key); Assert.Equal("DJI Mic Mini 2 TX1", status.Name);
                    Assert.Equal(75, status.Level); Assert.Equal("about 75% (gauge 3 of 7)", status.Approx); Assert.Equal("dji", status.Source); break;
                case "test_charging_is_reported_per_transmitter":
                    Tx("tx1", "B3MTP6J014889X", 1, charging: true); Tx("tx2", "B3MTP6J014R7XH", 4);
                    var both = await Read(); Assert.Equal(2, both.Length); Assert.True(both[0].Charging); Assert.False(both[1].Charging); break;
                case "test_a_switched_off_transmitter_leaves_the_tray":
                    Tx("tx1", "B3MTP6J014889X", 2); Tx("tx2", "B3MTP6J014R7XH", 2, gone: true); Assert.Equal("dji:B3MTP6J014889X", Assert.Single(await Read()).Key); break;
                case "test_a_dropout_shorter_than_the_grace_keeps_the_icon":
                case "test_the_grace_drops_the_transmitter_after_three_misses":
                    cache.Absorb(DjiIdentityFrame); cache.Absorb(DjiStatusFrame);
                    for (int i = 0; i < (name == "test_a_dropout_shorter_than_the_grace_keeps_the_icon" ? 1 : 3); i++) cache.Absorb(DjiOffFrame);
                    Assert.Equal(name == "test_a_dropout_shorter_than_the_grace_keeps_the_icon" ? 2 : 1, (await Read()).Length); break;
                case "test_the_bitmask_is_read_from_the_frame":
                    cache.Absorb(DjiStatusFrame); Assert.Equal(3, cache.SnapshotState().Bitmask); cache.Absorb(DjiOffFrame); Assert.Equal(1, cache.SnapshotState().Bitmask); break;
                case "test_a_stale_transmitter_is_dropped": Tx("tx1", "B3MTP6J014889X", 2, seenAgo: 9); Assert.Empty(await Read()); break;
                case "test_an_unknown_gauge_is_reported_as_unknown_not_as_full": Tx("tx1", "B3MTP6J014889X", 0); var unknown = Assert.Single(await Read()); Assert.Null(unknown.Level); Assert.Empty(unknown.Approx); break;
                case "test_a_gauge_change_moves_the_level": Tx("tx1", "B3MTP6J014889X", 1); int? first = Assert.Single(await Read()).Level; Tx("tx1", "B3MTP6J014889X", 6); Assert.True(first > Assert.Single(await Read()).Level); break;
                case "test_the_first_status_push_settles":
                    cache.Absorb(DjiIdentityFrame); Assert.False(cache.IsSettled); cache.Absorb(DjiStatusFrame); Assert.True(cache.IsSettled); break;
                case "test_status_state_is_visible_before_signalling_the_waiting_poll":
                    int calls = 0; cache.Settled += () => { calls++; var observed = cache.SnapshotState(); Assert.Equal(new[] { "tx1", "tx2" }, observed.State.Keys.Order(StringComparer.Ordinal)); Assert.Equal(3, observed.Bitmask); };
                    cache.Absorb(DjiStatusFrame); Assert.Equal(1, calls); break;
                default: throw new InvalidDataException(name);
            }
            Assert.Equal(0, usb.OpenAttempts); Assert.Equal(0, f.PresenceCalls);
        }
        finally { await DisposeSourceProvider(provider); }
    }
    public static async Task ReplayDjiBulkLifecycleAsync(string scenario)
    {
        var f = new Fixture("dji") { PresencePaths = new HashSet<string> { DjiHidPath } }; using var usb = new DjiSourceUsb();
        var cache = new DjiReceiverCache(f.Clock);
        if (scenario == "fragmented_push") usb.Send([0, 0x55, 1, .. DjiIdentityFrame[..40]], [.. DjiIdentityFrame[40..], .. DjiStatusFrame[..51]], DjiStatusFrame[51..]);
        else if (scenario == "failed_open") usb.OpenFailure = new IOException("cannot open interface 6");
        else if (scenario == "failed_read") usb.ReadFailure = new IOException("receiver disconnected");
        else Assert.Equal("cancel_wait", scenario);
        var provider = new DjiProvider(f, f.Clock, usb, f, cache: cache, firstPushWait: TimeSpan.FromSeconds(5));
        try
        {
            if (scenario == "cancel_wait")
            {
                using var cancel = new CancellationTokenSource(); var pending = provider.PollAsync(cancel.Token);
                await usb.ReadEntered.Task.WaitAsync(TimeSpan.FromSeconds(5)); cancel.Cancel();
                await Assert.ThrowsAnyAsync<OperationCanceledException>(async () => await pending);
                Assert.Empty(cache.SnapshotState().State); Assert.Empty(cache.SnapshotState().Counts);
            }
            else
            {
                var readings = await provider.PollAsync().WaitAsync(TimeSpan.FromSeconds(5));
                if (scenario == "fragmented_push")
                {
                    Assert.Equal(new[] { "dji:B3MTP6J014889X", "dji:B3MTP6J014R7XH" }, readings.Select(s => s.Key).Order(StringComparer.Ordinal));
                    Assert.Equal(1, cache.SnapshotState().Counts["identity"]); Assert.Equal(1, cache.SnapshotState().Counts["status"]); Assert.True(usb.Reads >= 3);
                }
                else { Assert.Empty(readings); Assert.Contains(scenario == "failed_open" ? "cannot open interface 6" : "receiver disconnected", cache.SnapshotState().Error, StringComparison.Ordinal); }
            }
            Assert.Equal(1, usb.OpenAttempts); Assert.Equal(usb.Opens, usb.Releases); Assert.False(provider.Started); Assert.False(cache.SnapshotState().Opened); Assert.Equal(0, f.Opens);
        }
        finally { await DisposeSourceProvider(provider); }
    }
    // USB session contract only exposes passive bulkIN; no write/control/OUT
    // operation can be synthesized. Open represents the sourceIF6 claim lease;
    // nativeMI06/FF/F0/EP86 metadata selection is verified independently by the
    // provider-local native adapter unit tests, never guessed in this fixture.
    private sealed class DjiSourceUsb : IDjiUsbSessionFactory, IDisposable
    {
        private readonly object sync = new();
        private readonly Queue<byte[]> chunks = new();
        private readonly AutoResetEvent wake = new(false);
        private TaskCompletionSource idle = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public bool Available { get; set; } = true;
        public int OpenAttempts, Opens, Releases, Reads;
        public Exception? OpenFailure, ReadFailure;
        public TaskCompletionSource ReadEntered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public IDjiUsbSession Open()
        {
            Interlocked.Increment(ref OpenAttempts); if (OpenFailure is { } error) throw error;
            Assert.True(Available); Interlocked.Increment(ref Opens); return new Session(this);
        }
        public void Send(params byte[][] data) { lock (sync) { idle = new(TaskCreationOptions.RunContinuationsAsynchronously); foreach (var chunk in data) chunks.Enqueue(chunk.ToArray()); } wake.Set(); }
        public async Task SettleAsync() { Task wait; lock (sync) wait = idle.Task; await wait.WaitAsync(TimeSpan.FromSeconds(5)); }
        private sealed class Session(DjiSourceUsb owner) : IDjiUsbSession
        {
            private bool disposed;
            public byte[] Read(byte endpoint, int length, int timeoutMilliseconds)
            {
                ObjectDisposedException.ThrowIf(disposed, this); Assert.Equal(0x86, endpoint); Assert.Equal(4096, length); Assert.Equal(1000, timeoutMilliseconds); Interlocked.Increment(ref owner.Reads); owner.ReadEntered.TrySetResult();
                lock (owner.sync) { if (owner.ReadFailure is { } error) throw error; if (owner.chunks.TryDequeue(out var chunk)) return chunk; owner.idle.TrySetResult(); }
                owner.wake.WaitOne(20); lock (owner.sync) return owner.chunks.TryDequeue(out var chunk) ? chunk : [];
            }
            public void Dispose() { Assert.False(disposed); disposed = true; Interlocked.Increment(ref owner.Releases); }
        }
        public void Dispose() { Assert.Equal(Opens, Releases); wake.Dispose(); }
    }
}
