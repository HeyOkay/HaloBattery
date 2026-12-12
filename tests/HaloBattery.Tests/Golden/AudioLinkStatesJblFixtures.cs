using System.Threading.Channels;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Core.Transport;

namespace HaloBattery.Tests.Golden;

public static partial class AudioLinkStatesAdapters
{
    public static async Task ReplayUnexportedJblSourceAsync(string test)
    {
        using var f = new JblFixture();
        if (test == "test_probe_listens_on_its_first_poll")
        {
            await using var probe = new JblProvider(f, listenFirst: 5);
            var producer = Task.Run(async () => { await f.SettleAsync(); f.Send([8, 88]); });
            var row = Assert.Single(await probe.PollAsync()); await producer; Assert.Equal(88, row.Level); Assert.True(row.Online); Assert.Equal(f.Opened, f.Closed); return;
        }
        using var cancellation = new CancellationTokenSource(); var updates = Channel.CreateUnbounded<BackgroundDeviceUpdate>(); var workers = new List<JblReader>();
        // Real worker, no injected readings. No automatic wake callback: the
        // Python reader only buffers; each named source poll explicitly takes.
        await using var provider = new JblProvider(f, readerFactory: path => { var reader = new JblReader(f, path); workers.Add(reader); return reader; }, watchInterval: TimeSpan.FromHours(1));
        if (test == "test_open_failure_is_reported") { f.OpenError = new IOException("open failed"); f.OpenGate = new(false); }
        var watch = provider.WatchAsync(update => Assert.True(updates.Writer.TryWrite(update)), cancellation.Token);
        bool first = true;
        async Task<IReadOnlyList<DeviceStatus>> Poll()
        {
            if (!first) provider.RequestBackgroundRefresh(); first = false;
            return (await updates.Reader.ReadAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(5))).Statuses;
        }
        try
        {
            Assert.Empty(await Poll());
            if (test == "test_open_failure_is_reported")
            {
                f.OpenGate!.Set(); await workers[0].Completion.WaitAsync(TimeSpan.FromSeconds(5)); await Poll(); Assert.Contains("  open: open failed", provider.Diagnostics); return;
            }
            await f.SettleAsync();
            switch (test)
            {
                case "test_poll_does_not_wait_for_the_headset": Assert.Empty(await Poll()); Assert.Equal(1, f.Opened); Assert.Equal(0, f.Closed); break;
                case "test_level_heard_between_polls": f.Send([8, 95]); await f.SettleAsync(); var heard = Assert.Single(await Poll()); Assert.Equal(95, heard.Level); Assert.True(heard.Online); break;
                case "test_quiet_headset_keeps_the_last_level_greyed": f.Send([8, 30]); await f.SettleAsync(); await Poll(); await f.SettleAsync(); var grey = Assert.Single(await Poll()); Assert.Equal(30, grey.Level); Assert.False(grey.Online); break;
                case "test_the_collection_stays_open_between_polls":
                    foreach (int level in new[] { 40, 41, 42 }) { if (level != 40) await Poll(); f.Send([8, (byte)level]); await f.SettleAsync(); }
                    Assert.Equal(42, Assert.Single(await Poll()).Level); Assert.Equal(1, f.Opened); Assert.Equal(0, f.Closed); break;
                case "test_newest_level_wins": f.Send([0x2f, 1], [8, 60], [8, 59]); await f.SettleAsync(); var newest = Assert.Single(await Poll()); Assert.Equal(59, newest.Level); Assert.True(newest.Online); Assert.Contains("  (mute report, not a level)", provider.Diagnostics); break;
                case "test_power_report_explains_silence": f.Send([9, 0]); await f.SettleAsync(); Assert.Empty(await Poll()); Assert.Contains("  (power report: headset OFF, not a level)", provider.Diagnostics); Assert.Contains("  nothing heard yet and no earlier level (the headset was last seen switched off)", provider.Diagnostics); break;
                case "test_receiver_unplugged_and_back":
                    f.FailRead(new IOException("read error")); f.Send([8, 1]); await workers[0].Completion.WaitAsync(TimeSpan.FromSeconds(5)); Assert.Equal(1, f.Closed);
                    f.FailRead(null); f.ClearReports(); await Poll(); Assert.Contains("  read error: read error", provider.Diagnostics); f.Send([8, 70]); await f.SettleAsync(); var back = Assert.Single(await Poll()); Assert.Equal(70, back.Level); Assert.True(back.Online); Assert.Equal(2, f.Opened); break;
                case "test_reader_stops_when_the_receiver_is_gone": f.SetPresent(false); Assert.Empty(await Poll()); await workers[0].Completion.WaitAsync(TimeSpan.FromSeconds(5)); Assert.Equal(1, f.Closed); Assert.Empty(provider.SnapshotState().Readers); break;
                default: throw new InvalidDataException(test);
            }
        }
        finally
        {
            f.OpenGate?.Set(); cancellation.Cancel(); try { await watch.WaitAsync(TimeSpan.FromSeconds(5)); } catch (OperationCanceledException) { }
            Assert.All(workers, worker => Assert.True(worker.Completion.IsCompleted)); Assert.Equal(f.Opened, f.Closed); f.OpenGate?.Dispose();
        }
    }

    // test_jbl.FakeReceiver: independent queued reports and an idle barrier.
    // It never accepts a request, feature operation or output. The real provider
    // background reader consumes this queue; no cached reading is injected.
    private sealed class JblFixture : IHidTransport, IDisposable
    {
        private readonly object sync = new();
        private readonly Queue<byte[]> reports = new();
        private readonly AutoResetEvent wake = new(false);
        private TaskCompletionSource idle = NewSignal();
        private bool present = true;
        private int opened, closed;
        private Exception? readError;
        public Exception? OpenError { get; set; }
        public ManualResetEventSlim? OpenGate { get; set; }
        public void ClearReports() { lock (sync) reports.Clear(); }
        public int Opened => Volatile.Read(ref opened);
        public int Closed => Volatile.Read(ref closed);
        public void SetPresent(bool value) { lock (sync) present = value; }
        private static TaskCompletionSource NewSignal() => new(TaskCreationOptions.RunContinuationsAsynchronously);
        public void Send(params byte[][] data)
        {
            lock (sync) { idle = NewSignal(); foreach (var r in data) reports.Enqueue(r.ToArray()); }
            wake.Set();
        }
        public async Task SettleAsync()
        { Task wait; lock (sync) wait = idle.Task; await wait.WaitAsync(TimeSpan.FromSeconds(5)); }
        public void FailRead(Exception? error) { lock (sync) readError = error; wake.Set(); }
        public IReadOnlyList<HidDeviceInfo> Enumerate(ushort vendorId = 0, ushort productId = 0)
        {
            Assert.Equal(0x0ecb, vendorId); Assert.Equal(0, productId); lock (sync) return present ? new[] { new HidDeviceInfo(@"\\?\hid#vid_0ecb&pid_2088&mi_05#x"u8.ToArray(), 0x0ecb, 0x2088, null, 0, null, null, 0xff13, 1, 5) } : [];
        }
        public IHidDevice OpenPath(byte[] path)
        { Assert.Equal(@"\\?\hid#vid_0ecb&pid_2088&mi_05#x"u8.ToArray(), path); if (OpenGate is not null) Assert.True(OpenGate.Wait(TimeSpan.FromSeconds(5))); if (OpenError is { } error) throw error; Interlocked.Increment(ref opened); return new Device(this); }
        private sealed class Device(JblFixture owner) : IHidDevice
        {
            private bool disposed;
            public byte[] Read(int length, int timeoutMilliseconds)
            {
                ObjectDisposedException.ThrowIf(disposed, this); Assert.Equal(64, length); Assert.Equal(250, timeoutMilliseconds);
                lock (owner.sync)
                {
                    if (owner.readError is { } error) throw error;
                    if (owner.reports.TryDequeue(out var r)) return r;
                    owner.idle.TrySetResult();
                }
                owner.wake.WaitOne(20);
                lock (owner.sync) return owner.reports.TryDequeue(out var r) ? r : [];
            }
            public void Dispose() { Assert.False(disposed); disposed = true; Interlocked.Increment(ref owner.closed); }
            public int Write(ReadOnlySpan<byte> report) => throw new InvalidOperationException("JBL source is passive");
            public int SendFeatureReport(ReadOnlySpan<byte> report) => throw new InvalidOperationException("JBL source is passive");
            public byte[] GetFeatureReport(byte id, int length) => throw new InvalidOperationException("JBL source is passive");
            public void SetNonBlocking(bool value) => throw new InvalidOperationException("No source nonblocking call");
            public byte[]? GetReportDescriptor(int length = 4096) => throw new InvalidOperationException("No source descriptor call");
            public HidReportLengths? GetReportLengths() => throw new InvalidOperationException("No source caps call");
        }
        public void Dispose() => wake.Dispose();
    }
}
