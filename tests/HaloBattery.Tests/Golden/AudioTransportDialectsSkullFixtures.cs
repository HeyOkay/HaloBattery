using HaloBattery.Core.Providers.Vendors;

namespace HaloBattery.Tests.Golden;

public static partial class AudioTransportDialectsAdapters
{
    private static readonly byte[] SkullCapture = Convert.FromHexString("071080055B0300D60C00055D0500D60C00004600000000FF00000000000100" + new string('0', 60));
    private static byte[] SkullStale() { var r = SkullCapture.ToArray(); r[18] = 65; return r; }
    public static async Task ReplayUnexportedSkullSourceAsync(string test)
    {
        async Task<(int? Level, SkullSourceDevice Device, SkullcandyProvider Provider)> Read(SkullSourceDevice device)
        {
            var f = new Fixture("skullcandy"); var provider = new SkullcandyProvider(f, f.Clock, device, monotonicSeconds: () => 0d);
            var level = await provider.ReadAsync("known-ff13-collection"u8.ToArray()); Assert.True(device.Closed); Assert.Equal(1, device.Opens);
            Assert.All(f.Clock.Sleeps, seconds => Assert.Equal(.06, seconds));
            if (device.Writes.Count != 0) Assert.Equal(Convert.FromHexString("060780055A0300D60C00").Concat(new byte[52]).ToArray(), Assert.Single(device.Writes));
            return (level, device, provider);
        }
        switch (test)
        {
            case "test_unchanged_snapshot_with_no_new_interrupt_is_not_a_fresh_reading":
                var unchanged = await Read(new()); Assert.Null(unchanged.Level); Assert.Equal(12, unchanged.Device.PostReads); Assert.Equal(13, unchanged.Device.ControlReads); Assert.Contains(unchanged.Provider.Diagnostics, line => line.Contains("refused as stale", StringComparison.Ordinal)); break;
            case "test_identical_battery_bytes_from_a_new_interrupt_remain_valid":
                var identical = await Read(new() { Post = new(new object?[] { SkullStale() }) }); Assert.Equal(65, identical.Level); Assert.Equal(1, identical.Device.PostReads); Assert.Equal(1, identical.Device.ControlReads); break;
            case "test_changed_known_snapshot_preserves_get_report_compatibility":
                var changed = await Read(new() { Snapshot = SkullCapture }); Assert.Equal(70, changed.Level); Assert.Equal(2, changed.Device.ControlReads); break;
            case "test_failed_prequery_snapshot_does_not_authorize_unproven_get_report":
                var failed = await Read(new() { Before = new IOException("no baseline"), Snapshot = SkullCapture }); Assert.Null(failed.Level); Assert.Equal(1, failed.Device.ControlReads); Assert.Equal(12, failed.Device.PostReads); break;
            case "test_prequery_interrupt_backlog_cannot_be_reused_as_the_response":
                var backlog = await Read(new() { Pre = new(new object?[] { SkullStale() }) }); Assert.Null(backlog.Level); Assert.Equal(2, backlog.Device.PreReads); break;
            case "test_continuous_prequery_stream_is_bounded_and_defers_query":
                var stream = await Read(new() { Stream = true }); Assert.Null(stream.Level); Assert.Equal(16, stream.Device.PreReads); Assert.Empty(stream.Device.Writes); Assert.Equal(1, stream.Device.ControlReads); break;
            case "test_bad_write_never_takes_a_stale_or_even_available_input":
                foreach (var value in new object?[] { -1, 0, 61, null, new IOException("device gone") })
                { var badWrite = await Read(new() { WriteResult = value, Snapshot = SkullCapture, Post = new(new object?[] { SkullCapture }) }); Assert.Null(badWrite.Level); Assert.Equal(0, badWrite.Device.PostReads); Assert.Equal(1, badWrite.Device.ControlReads); }
                break;
            case "test_read_disappearance_does_not_escape_or_keep_device_open":
                var gone = await Read(new() { Post = new(new object?[] { new IOException("IRQ gone") }), Snapshot = new IOException("GET gone") }); Assert.Null(gone.Level); Assert.Equal(1, gone.Device.PostReads); Assert.Equal(2, gone.Device.ControlReads); break;
            case "test_zero_and_hundred_are_accepted_only_from_fresh_valid_reports":
                foreach (int value in new[] { 0, 100 }) { var raw = SkullCapture.ToArray(); raw[18] = (byte)value; Assert.Equal(value, (await Read(new() { Post = new(new object?[] { raw }) })).Level); }
                break;
            case "test_wrong_recipient_role_status_and_garbage_are_not_levels":
                var reports = new List<byte[]> { Array.Empty<byte>(), Array.Empty<byte>(), Array.Empty<byte>(), "random bytes"u8.ToArray() };
                foreach (var (index, value) in new[] { (2, 0), (17, 1), (16, 1), (18, 255), (1, 255) }) { var raw = SkullCapture.ToArray(); raw[index] = (byte)value; reports.Add(raw); }
                foreach (var report in reports) Assert.Null((await Read(new() { Post = new(new object?[] { report }) })).Level);
                break;
            default: throw new InvalidDataException(test);
        }
    }
    // Exact independent tests/test_skullcandy_freshness.Device behavior. Raw
    // Python invalid object reports are unavailable native byte reads; they do
    // not become a level. The real provider executes every control/IRQ query.
    private sealed class SkullSourceDevice : ISkullcandySessionFactory, ISkullcandySession
    {
        public object Before = SkullStale(), Snapshot = SkullStale();
        public Queue<object?> Pre = new(), Post = new();
        public object? WriteResult = 62;
        public bool Stream, Closed;
        public int PreReads, PostReads, ControlReads, Opens;
        public readonly List<byte[]> Writes = [];
        public ISkullcandySession Open(byte[] path) { Assert.Equal("known-ff13-collection"u8.ToArray(), path); Opens++; Assert.Equal(1, Opens); return this; }
        public int Write(ReadOnlySpan<byte> report)
        {
            Assert.False(Closed); Assert.True(PreReads > 0); Writes.Add(report.ToArray());
            if (WriteResult is Exception error) throw error; return WriteResult is int count ? count : -1;
        }
        public byte[] GetInputReport(byte reportId, int length)
        {
            Assert.False(Closed); Assert.Equal(7, reportId); Assert.Equal(62, length); ControlReads++;
            var value = Writes.Count == 0 ? Before : Snapshot; if (value is Exception error) throw error; return ((byte[])value).ToArray();
        }
        public byte[] Read(int length, int timeoutMilliseconds)
        {
            Assert.False(Closed); Assert.Equal(62, length); Assert.Equal(1, timeoutMilliseconds); bool post = Writes.Count != 0; if (post) PostReads++; else PreReads++;
            if (Stream && !post) return SkullStale(); var q = post ? Post : Pre; var value = q.TryDequeue(out var result) ? result : null;
            if (value is Exception error) throw error; return value is byte[] data ? data.ToArray() : [];
        }
        public void Dispose() { Assert.False(Closed); Closed = true; }
    }
}
