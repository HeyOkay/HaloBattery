using System.Text;
using System.Text.Json;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers.Generic;
using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Core.Providers.Vendors.Pulsar;
using HaloBattery.Core.Providers.Vendors.Shared;
using HaloBattery.Core.Transport;

namespace HaloBattery.Tests.Golden;

public static partial class PulsarAdapters
{
    private sealed record WireStep(string Operation, byte[]? Data, int? Length, int? Timeout, JsonElement? Result, string? Error);
    private sealed class SourceClock : IClock
    {
        public double Now = 1000;
        public double UnixSeconds => Now;
        public ValueTask DelayAsync(TimeSpan delay, CancellationToken token = default) { token.ThrowIfCancellationRequested(); return ValueTask.CompletedTask; }
    }
    private sealed class NoMetadata : IGenericHidReportCaps
    {
        public int Queries;
        public Action<byte[]>? Observe;
        public HidReportLengths? Get(byte[] path) { Queries++; Observe?.Invoke(path.ToArray()); return null; }
    }
    private static string CapsKey(GoldenObservation r) => r.Test + "|" + StateKey(r.Callable, r.Inputs, r.Expected.GetProperty("return"));
    private static IEnumerable<string> ReplayCaps(IReadOnlyList<GoldenObservation> records)
    {
        var actual = new HashSet<string>(StringComparer.Ordinal); string context = "";
        var caps = new NoMetadata { Observe = path => actual.Add(context + "|" + StateKey("_query_output_length", JsonSerializer.SerializeToElement(new { path = EncodedBytes(path) }), JsonSerializer.SerializeToElement<int?>(null))) };
        var protocol = new CompXProtocol(caps);
        // unittest executes these named source methods alphabetically; its module
        // cache survives each consumer test. Reconstruct only the direct helper
        // calls on their full source input, never unported consumer providers.
        foreach (var call in records.Where(r => r.Callable == "output_length").OrderBy(r => r.Test, StringComparer.Ordinal))
        {
            context = call.Test; byte[] path = Bytes(call.Inputs.GetProperty("path")); int? length = protocol.OutputLength(path);
            actual.Add(context + "|" + StateKey(call.Callable, call.Inputs, JsonSerializer.SerializeToElement(length)));
            int before = caps.Queries; Assert.Equal(length, protocol.OutputLength(path)); Assert.Equal(before, caps.Queries); // cached None is cached too
        }
        // one Windows lookup per distinct collection path (the module cache outlives each test)
        int paths = records.Where(r => r.Callable == "output_length").Select(r => Convert.ToHexString(Bytes(r.Inputs.GetProperty("path")))).Distinct(StringComparer.Ordinal).Count();
        Assert.Equal(paths, caps.Queries); Assert.Equal(paths, protocol.SnapshotCaps().Count); Assert.All(protocol.SnapshotCaps().Values, Assert.Null);
        return actual; // compared with CapsKey of every record by GoldenGroups
    }
    private sealed class Collection(Dictionary<string, object?> info, IEnumerable<byte[]> replies)
    {
        public readonly Dictionary<string, object?> Info = info;
        public readonly Queue<byte[]> Replies = new(replies);
        public bool Asked;
    }
    private sealed class Bus
    {
        public readonly int Vid;
        public readonly List<Collection> Collections;
        public Bus(int vid, int pid, IEnumerable<byte[]> replies)
        {
            Vid = vid; Collections = Shape.Select((shape, i) => new Collection(new Dictionary<string, object?>
            {
                ["path"] = EncodedBytes(Encoding.ASCII.GetBytes($@"\\?\hid#vid_{vid:x4}&pid_{pid:x4}#col{i:00}")),
                ["interface_number"] = shape.Interface, ["usage_page"] = shape.Page, ["usage"] = shape.Usage,
                ["product_id"] = pid, ["vendor_id"] = vid
            }, shape.Page == 0xff02 && shape.Usage == 2 ? replies : [])).ToList();
        }
    }
    private sealed class Fixture : IHidTransport
    {
        public readonly SourceClock Clock = new();
        public readonly List<WireStep> Steps = [];
        public readonly List<JsonElement> Enumerations = [];
        public readonly List<Bus> Buses = [];
        public int Opens, Closes;
        /// <summary>me5_session's patched time.monotonic() and me5_awake_seconds(); null = the clock.</summary>
        public double? Mono, Awake;
        // The ids these scenarios plug in, all read through PulsarProvider._pick.
        private static readonly HashSet<int> PickedPids = [0xf58a, 0xf58c, 0x1273, 0xf5bc, 0xfb2d];
        public IReadOnlyList<HidDeviceInfo> Enumerate(ushort vendorId = 0, ushort productId = 0)
        {
            Assert.Equal(0, productId); var buses = Buses.Where(b => b.Vid == vendorId).ToArray();
            Assert.True(vendorId != 0x3710 || buses.Length == 0, "Sonix/B4 comprehensions are not reconstructed here");
            // The exporter (Python 3.11) records every call that returns HID dicts, list
            // comprehensions included: FakeBus.enumerate per bus, use_buses' union, then in
            // poll() each id's `mine` and _pick's `control`, cable ids first (#694 order).
            foreach (var bus in buses) Observe(bus.Collections.Select(c => c.Info));
            var rows = buses.SelectMany(b => b.Collections).Select(c => c.Info).ToArray(); Observe(rows);
            var pids = PulsarProvider.Pids.TryGetValue(vendorId, out var table) ? table.Keys.ToList() : new List<ushort>();
            pids.AddRange(BitMouseProtocol.Pids.Keys.Where(id => id.Vid == vendorId).Select(id => id.Pid));
            foreach (ushort pid in pids.OrderBy(p => !PulsarProvider.ReceiverOf.ContainsKey($"pulsar:{vendorId:x4}{p:x4}")))
            {
                var mine = rows.Where(r => (int)r["product_id"]! == pid).ToArray(); if (mine.Length == 0) continue;
                Assert.Contains((int)pid, PickedPids); Observe(mine);
                Observe(mine.Where(r => (int)r["usage_page"]! == 0xff02 && (int)r["usage"]! == 2));
            }
            return rows.Select(row => VendorWaveOneAdapters.Info(JsonSerializer.SerializeToElement(row))).ToArray();
        }
        private void Observe(IEnumerable<Dictionary<string, object?>> list)
        {
            var rows = list.ToArray(); if (rows.Length == 0) return;
            var raw = JsonSerializer.SerializeToElement(rows); if (!Enumerations.Any(old => JsonElement.DeepEquals(old, raw))) Enumerations.Add(raw);
        }
        public IHidDevice OpenPath(byte[] path)
        {
            string key = Encoding.ASCII.GetString(path);
            var collection = Assert.Single(Buses.SelectMany(bus => bus.Collections), c => Encoding.ASCII.GetString(Bytes(JsonSerializer.SerializeToElement(c.Info["path"]))) == key);
            Assert.Equal((0xff02, 2), ((int)collection.Info["usage_page"]!, (int)collection.Info["usage"]!));
            Opens++; Steps.Add(new("open", path.ToArray(), null, null, null, null)); return new Device(this, collection);
        }
        private sealed class Device(Fixture owner, Collection collection) : IHidDevice
        {
            private bool disposed;
            public int Write(ReadOnlySpan<byte> report)
            {
                ObjectDisposedException.ThrowIf(disposed, this); byte[] packet = report.ToArray(); Assert.Equal(Convert.FromHexString("0804000000000000000000000000000049"), packet);
                collection.Asked = true; owner.Steps.Add(new("write", packet, null, null, JsonSerializer.SerializeToElement<object?>(null), null));
                return 0; // Python's fake returns None; production ignores the native integer return.
            }
            public byte[] Read(int length, int timeoutMilliseconds)
            {
                ObjectDisposedException.ThrowIf(disposed, this); Assert.Equal(17, length); Assert.Contains(timeoutMilliseconds, new[] { 30, 250 });
                byte[] frame = collection.Asked && collection.Replies.TryDequeue(out var reply) ? reply : [];
                owner.Steps.Add(new("read", frame.ToArray(), length, timeoutMilliseconds, null, null)); return frame.ToArray();
            }
            public void Dispose() { Assert.False(disposed); disposed = true; owner.Closes++; owner.Steps.Add(new("close", null, null, null, null, null)); }
            public int SendFeatureReport(ReadOnlySpan<byte> report) => throw new InvalidOperationException("No source feature request in these contexts.");
            public byte[] GetFeatureReport(byte reportId, int length) => throw new InvalidOperationException("No source feature response in these contexts.");
            public void SetNonBlocking(bool nonBlocking) => throw new InvalidOperationException("No source nonblocking-mode call.");
            public byte[]? GetReportDescriptor(int maximumLength = 4096) => throw new InvalidOperationException("No source descriptor read.");
            public HidReportLengths? GetReportLengths() => throw new InvalidOperationException("Caps use the read-only metadata source.");
        }
    }
    private static readonly (int Interface, int Page, int Usage)[] Shape = [(0, 1, 6), (1, 0xff05, 0), (1, 0xff03, 0), (1, 12, 1), (1, 1, 0x80), (1, 0xff02, 2), (1, 0xff04, 2), (2, 1, 2)];
    private static byte[] Reply(int level = 64, int power = 0, int mv = 0)
    {
        byte[] frame = new byte[17]; frame[0] = 8; frame[1] = 4; frame[6] = checked((byte)level); frame[7] = checked((byte)power); frame[8] = (byte)(mv >> 8); frame[9] = (byte)(mv & 255);
        int sum = 0; foreach (byte value in frame[..16]) sum += value; frame[16] = (byte)((0x55 - sum) & 255); return frame;
    }
    private static readonly byte[] CableReply = Convert.FromHexString("08040000000228010ec700000000000049");
}
