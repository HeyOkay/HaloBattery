using System.Text;
using System.Text.Json;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers.Generic;
using HaloBattery.Core.Transport;

namespace HaloBattery.Tests.Golden;

public static partial class MouseActivityAdapters
{
    private sealed record WireStep(string Operation, string? Data, int? Length, int? Timeout, object? Result, string? Error);
    private sealed record Snapshot(IReadOnlyList<WireStep> Steps, IReadOnlyList<DeviceStatus> Statuses, JsonElement Enumerations);
    private sealed class SourceClock : IClock
    {
        public double Now = 1000;
        public double UnixSeconds => Now;
        public readonly List<double> Sleeps = [];
        public ValueTask DelayAsync(TimeSpan delay, CancellationToken token = default)
        { token.ThrowIfCancellationRequested(); Sleeps.Add(delay.TotalSeconds); return ValueTask.CompletedTask; }
    }
    private sealed class SourceCaps(Fixture owner) : IGenericHidReportCaps
    {
        public HidReportLengths? Get(byte[] path)
        {
            Assert.Equal("atk_nearlink", owner.Module); owner.MetadataCalls++;
            Assert.Contains(owner.Entries, e => PathBytes(e.GetProperty("path")).AsSpan().SequenceEqual(path));
            // _output_length is patched to unknown in the four named source
            // state tests. No caps command or descriptor data handle is opened.
            return null;
        }
    }
    private sealed class Fixture(string module) : IHidTransport
    {
        public string Module => module;
        public readonly SourceClock Clock = new();
        public SourceCaps Metadata => new(this);
        public JsonElement[] Entries = [];
        public readonly List<WireStep> Steps = [];
        public readonly List<JsonElement[]> Enumerations = [];
        public readonly List<byte[]> OpenedPaths = [];
        public readonly HashSet<string> SourceSentPaths = new(StringComparer.Ordinal);
        public Queue<byte[]> Replies = new();
        public bool OpenError, WriteError;
        public int ExpectedRequestCode = 1, Opens, Closes, MetadataCalls;
        public IReadOnlyList<HidDeviceInfo> Enumerate(ushort vendorId = 0, ushort productId = 0)
        {
            Assert.Equal(0, productId); Assert.Equal(module == "atk_nearlink" ? 0x373b : module == "akko_s9" ? 0x36eb : 0x1915, vendorId);
            AddEnumeration(Entries);
            if (module == "atk_nearlink")
                // export_golden_vectors.py records every descriptor-list return; on the exporter's
                // Python 3.11 the list comprehensions in atk_nearlink.py poll (`mine`) and _pick
                // (`preferred`, the PIDS usage page with usage 1) are frames of their own.
                foreach (var (pid, page) in new[] { (0x108c, 0xffb3), (0x108b, 0xffb2) })
                {
                    var mine = Entries.Where(e => e.GetProperty("product_id").GetInt32() == pid).ToArray(); AddEnumeration(mine);
                    if (mine.Length != 0) AddEnumeration(mine.Where(e => e.GetProperty("usage_page").GetInt32() == page && e.GetProperty("usage").GetInt32() == 1).ToArray());
                }
            // akko_s9.py poll: the `mine` (1087) and `cable` (0087) list comprehensions are returns too
            if (module == "akko_s9") foreach (int pid in new[] { 0x1087, 0x0087 }) AddEnumeration(Entries.Where(e => e.GetProperty("product_id").GetInt32() == pid).ToArray());
            return Entries.Select(RawInfo).ToArray();
        }
        public void AddEnumeration(JsonElement[] entries)
        {
            // export_golden_vectors.py262-269: descriptor-list RETURNS are
            // recorded once by structural equality, including helper returns.
            if (entries.Length > 0 && !Enumerations.Any(previous => JsonElement.DeepEquals(JsonSerializer.SerializeToElement(previous), JsonSerializer.SerializeToElement(entries)))) Enumerations.Add(entries.ToArray());
        }
        public IHidDevice OpenPath(byte[] path)
        {
            Steps.Add(new("open", Convert.ToHexString(path), null, null, null, OpenError ? "OSError" : null));
            if (OpenError) throw new GoldenTransportException("OSError");
            Assert.Contains(Entries, e => PathBytes(e.GetProperty("path")).AsSpan().SequenceEqual(path)); Opens++; OpenedPaths.Add(path.ToArray()); return new Device(this, path);
        }
        private sealed class Device(Fixture owner, byte[] path) : IHidDevice
        {
            private bool disposed;
            private void Check() => ObjectDisposedException.ThrowIf(disposed, this);
            public int Write(ReadOnlySpan<byte> report)
            {
                Check(); byte[] packet = report.ToArray(); Assert.Equal(64, packet.Length);
                var entry = Assert.Single(owner.Entries, e => PathBytes(e.GetProperty("path")).AsSpan().SequenceEqual(path));
                if (owner.Module == "atk_nearlink")
                {
                    int pid = entry.GetProperty("product_id").GetInt32(), rid = pid == 0x108c ? 5 : 4;
                    Assert.Equal(NearlinkRequest(owner.ExpectedRequestCode++, rid), packet);
                }
                else if (owner.Module == "akko_s9") Assert.Equal(packet[1] == 0x10 ? LinkRequest : BatteryRequest, packet);
                else Assert.Equal(DarmoRequest(entry.GetProperty("product_id").GetInt32() == 0x0723), packet);
                if (owner.WriteError) { owner.Steps.Add(new("write", Convert.ToHexString(packet), null, null, null, "OSError")); throw new GoldenTransportException("OSError"); }
                owner.SourceSentPaths.Add(Convert.ToHexString(path));
                // Nearlink FakeDevice.write has no return statement. Its source
                // caller ignores None. Native IHidDevice returns an integer;
                // retain the literal source None only in comparison evidence.
                object? sourceResult = owner.Module == "atk_nearlink" ? null : packet.Length;
                owner.Steps.Add(new("write", Convert.ToHexString(packet), null, null, sourceResult, null)); return packet.Length;
            }
            public byte[] Read(int length, int timeoutMilliseconds)
            {
                Check(); Assert.Equal(64, length);
                Assert.Contains(timeoutMilliseconds, owner.Module == "atk_nearlink" ? new[] { 30,250 } : owner.Module == "akko_s9" ? new[] { 400 } : new[] { 500 });
                byte[] result;
                if (owner.Module == "atk_nearlink" && !owner.SourceSentPaths.Contains(Convert.ToHexString(path))) result = [];
                else result = owner.Replies.TryDequeue(out var reply) ? reply : [];
                owner.Steps.Add(new("read", Convert.ToHexString(result), length, timeoutMilliseconds, null, null)); return result.ToArray();
            }
            public void Dispose() { Assert.False(disposed); disposed = true; owner.Closes++; owner.Steps.Add(new("close", null, null, null, null, null)); }
            public int SendFeatureReport(ReadOnlySpan<byte> report) => throw new InvalidOperationException("No source feature write");
            public byte[] GetFeatureReport(byte reportId, int length) => throw new InvalidOperationException("No source feature read");
            public HidReportLengths? GetReportLengths() => throw new InvalidOperationException("No source opened-handle metadata call");
            public byte[]? GetReportDescriptor(int maximumLength = 4096) => throw new InvalidOperationException("No source descriptor call");
            public void SetNonBlocking(bool value) => throw new InvalidOperationException("No source mode operation");
        }
        public void ResetTrace() { Steps.Clear(); Enumerations.Clear(); OpenedPaths.Clear(); Clock.Sleeps.Clear(); MetadataCalls = 0; }
    }
    private static async Task<Snapshot> Poll(Fixture f, IDeviceProvider provider)
    {
        f.ResetTrace(); var result = await provider.PollAsync(); Assert.Equal(f.Opens, f.Closes);
        return new(f.Steps.ToArray(), result.ToArray(), JsonSerializer.SerializeToElement(f.Enumerations));
    }
    private static JsonElement Entry(int pid, string path, int page, int usage, int iface, string? product = null, int? vid = null)
    {
        var e = new Dictionary<string, object?> { ["product_id"] = pid, ["path"] = EncodedBytes(Encoding.UTF8.GetBytes(path)), ["usage_page"] = page, ["usage"] = usage, ["interface_number"] = iface };
        if (product is not null) e["product_string"] = product; if (vid is int v) e["vendor_id"] = v; return JsonSerializer.SerializeToElement(e);
    }
    private static byte[] NearlinkRequest(int code, int rid)
    { var r = new byte[64]; r[0] = (byte)rid; r[1] = (byte)code; r[2] = (byte)(code >> 8); r[3] = 0x1a; return r; }
    private static byte[] NearlinkReply(int level = 91, int power = 0, int command = 0x1a, int rid = 5, int code = 1)
    { var r = NearlinkRequest(code,rid); r[3] = (byte)command; r[8] = (byte)level; r[9] = (byte)power; return r; }
    private static readonly byte[] LinkRequest = Convert.FromHexString("02100100").Concat(new byte[58]).Concat(new byte[] {0x4b,0x43}).ToArray();
    private static readonly byte[] BatteryRequest = Convert.FromHexString("02120100").Concat(new byte[58]).Concat(new byte[] {0x71,0x12}).ToArray();
    private static byte[] AkkoReply(int command, int value, int flag = 0)
    {
        var r = new byte[64]; r[0] = 2; r[1] = (byte)command; r[2] = 1; r[3] = (byte)flag; r[4] = (byte)value;
        // Independent source fixture checksum, never call production to build
        // an input or inspect an oracle to choose its bytes.
        int crc = 0xffff; foreach (byte b in r[..62]) { crc ^= b; for (int bit = 0; bit < 8; bit++) crc = (crc & 1) != 0 ? (crc >> 1) ^ 0x8005 : crc >> 1; }
        r[62] = (byte)(crc >> 8); r[63] = (byte)crc; return r;
    }
    private static byte[] DarmoRequest(bool wireless)
    { var r = new byte[64]; r[0] = wireless ? (byte)0x41 : (byte)1; r[2] = 129; r[3] = 1; r[63] = wireless ? (byte)0xde : (byte)0x1e; return r; }
    private static byte[] DarmoReply(int level = 67, bool v2 = false, int state = 0)
    { var r = new byte[64]; r[0] = 0x41; r[3] = 1; r[5] = (byte)state; if (v2) { r[6] = 0x15; r[7] = 0x19; r[11] = (byte)level; } else r[6] = (byte)level; return r; }
}
