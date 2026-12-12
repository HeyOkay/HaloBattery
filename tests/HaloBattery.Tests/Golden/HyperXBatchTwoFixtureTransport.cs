using System.Text;
using System.Text.Json;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Transport;
using HaloBattery.Core.Providers.Vendors;

namespace HaloBattery.Tests.Golden;

public static partial class HyperXBatchTwoAdapters
{
    private sealed record WireStep(string Operation, byte[]? Data, int? Length, int? Timeout, int? Result, string? Error);
    private sealed class SourceClock : IClock
    {
        public double Now = 1000;
        public double UnixSeconds => Now;
        public ValueTask DelayAsync(TimeSpan delay, CancellationToken token = default) { token.ThrowIfCancellationRequested(); Now += delay.TotalSeconds; return ValueTask.CompletedTask; }
    }
    private enum Dialect { Hp, Kingston, Cloud3, Cloud3S, Core }
    private sealed class Dongle
    {
        public string WriteMode = "ok", FeatureMode = "ok", ErrorText = "WriteFile: (0x00000001) Incorrect function.";
        public int? Level = 80;
        public int Charge = 1;
        public bool PrepareFails, HiddenNegativeWrite, OpenFails;
        public bool Silent = false;
        public string Takes = "ff13:0001", AnswersOn = "ff13:0001";
        public Queue<byte[]> Pending = new();
        public Dictionary<string, Queue<byte[]>> Inbox = new(StringComparer.Ordinal);
        public int Writes, Reads, Prepares, Errors;
    }
    private sealed class Fixture(Dialect dialect) : IHidTransport, IHyperXSessionFactory
    {
        public readonly SourceClock Clock = new();
        public Dialect Kind { get; } = dialect;
        public readonly List<WireStep> Steps = [];
        public readonly List<Dictionary<string, object?>[]> Enumerations = [];
        public Dictionary<ushort, Dictionary<string, object?>[]> Entries = new();
        public Dongle Default = new();
        public Dictionary<string, Dongle> ByPath = new(StringComparer.Ordinal);
        public int Opens, Closes, FailedOpens;
        public IReadOnlyList<HidDeviceInfo> Enumerate(ushort vendorId = 0, ushort productId = 0)
        {
            Assert.Equal(0, productId); Assert.Contains(vendorId, new ushort[] { 0x03f0, 0x0951 });
            var rows = Entries.GetValueOrDefault(vendorId) ?? [];
            if (rows.Length > 0 && !Enumerations.Any(e => Canonical(JsonSerializer.SerializeToElement(e)) == Canonical(JsonSerializer.SerializeToElement(rows)))) Enumerations.Add(rows);
            return rows.Select(e => VendorWaveOneAdapters.Info(JsonSerializer.SerializeToElement(e)) with { VendorId = vendorId }).ToArray();
        }
        public IHidDevice OpenPath(byte[] path) => throw new InvalidOperationException("All HyperX source fakes use their explicit local session factory.");
        public IHyperXSession Open(byte[] path)
        {
            string key = Encoding.ASCII.GetString(path);
            Assert.Contains(Entries.Values.SelectMany(e => e), e => Bytes(JsonSerializer.SerializeToElement(e["path"])).AsSpan().SequenceEqual(path));
            var dongle = ByPath.GetValueOrDefault(key) ?? Default;
            Steps.Add(new("open", path.ToArray(), null, null, null, dongle.OpenFails ? "OSError" : null));
            Opens++; if (dongle.OpenFails) { FailedOpens++; throw new GoldenTransportException("OSError"); }
            return new Session(this, dongle, key);
        }
        private sealed class Session(Fixture owner, Dongle dongle, string path) : IHyperXSession
        {
            private bool disposed;
            public int Write(ReadOnlySpan<byte> report)
            {
                ObjectDisposedException.ThrowIf(disposed, this); byte[] packet = report.ToArray(); dongle.Writes++;
                switch (owner.Kind)
                {
                    case Dialect.Hp:
                        Assert.Equal(52, packet.Length); Assert.Equal(new byte[] { 6, 255, 187 }, packet[..3]); Assert.Contains(packet[3], new byte[] { 2, 3 }); Assert.All(packet[4..], b => Assert.Equal(0, b)); break;
                    case Dialect.Kingston:
                        Assert.Equal(62, packet.Length); Assert.Equal(Convert.FromHexString("060002009A0000684A8E0A000000BB"), packet[..15]); Assert.Contains(packet[15], new byte[] { 2, 3 }); Assert.All(packet[16..], b => Assert.Equal(0, b)); break;
                    case Dialect.Cloud3:
                        Assert.Equal(62, packet.Length); Assert.Equal(0x66, packet[0]); Assert.Contains(packet[1], new byte[] { 0x89, 0x8a }); Assert.All(packet[2..], b => Assert.Equal(0, b)); break;
                    case Dialect.Cloud3S:
                        Assert.Equal(64, packet.Length); Assert.Equal(new byte[] { 12, 2, 3, 1, 0 }, packet[..5]); Assert.Contains(packet[5], new byte[] { 6, 0x48 }); Assert.All(packet[6..], b => Assert.Equal(0, b)); break;
                    default: throw new InvalidOperationException("Core uses feature only");
                }
                // Source tests replace write with a lambda. Exporter's named-method
                // profiler omits those calls; still execute and assert the wire above.
                if (dongle.HiddenNegativeWrite) return -1;
                string mode = owner.Kind == Dialect.Cloud3S ? (path == dongle.Takes ? "ok" : "-1") : dongle.WriteMode;
                return Send(packet, mode, "write");
            }
            private int Send(byte[] packet, string mode, string operation)
            {
                owner.Steps.Add(new(operation, packet, null, null, mode == "raise" ? null : mode == "-1" ? -1 : packet.Length, mode == "raise" ? "OSError" : null));
                if (mode == "raise") throw new IOException(dongle.ErrorText);
                if (mode == "-1") return -1;
                if (owner.Kind == Dialect.Cloud3)
                {
                    var reply = new byte[62]; reply[0] = 0x66; reply[1] = packet[1];
                    if (packet[1] == 0x89) { reply[2] = 1; reply[4] = checked((byte)dongle.Level!.Value); } else reply[2] = checked((byte)dongle.Charge);
                    dongle.Pending.Enqueue(reply);
                }
                else if (owner.Kind == Dialect.Cloud3S && !dongle.Silent)
                {
                    var reply = new byte[64]; reply[0] = 12; reply[1] = 2; reply[2] = 3; reply[3] = 1; reply[5] = packet[5]; reply[6] = packet[5] == 6 ? checked((byte)(dongle.Level ?? 255)) : checked((byte)dongle.Charge);
                    if (!dongle.Inbox.TryGetValue(dongle.AnswersOn, out var inbox)) dongle.Inbox[dongle.AnswersOn] = inbox = new(); inbox.Enqueue(reply);
                }
                return packet.Length;
            }
            public int SendFeatureReport(ReadOnlySpan<byte> report)
            {
                ObjectDisposedException.ThrowIf(disposed, this); Assert.Equal(Dialect.Cloud3, owner.Kind); byte[] packet = report.ToArray();
                Assert.Equal(62, packet.Length); Assert.Equal(0x66, packet[0]); Assert.Contains(packet[1], new byte[] { 0x89, 0x8a }); Assert.All(packet[2..], b => Assert.Equal(0, b));
                return Send(packet, dongle.FeatureMode, "feature");
            }
            public byte[] Read(int length, int timeoutMilliseconds)
            {
                ObjectDisposedException.ThrowIf(disposed, this); dongle.Reads++; Assert.Equal(owner.Kind == Dialect.Hp ? 20 : 64, length);
                Assert.Equal(owner.Kind is Dialect.Hp or Dialect.Kingston ? 1000 : owner.Kind == Dialect.Cloud3 ? 200 : 0, timeoutMilliseconds);
                var queue = owner.Kind == Dialect.Cloud3S ? dongle.Inbox.GetValueOrDefault(path) : dongle.Pending;
                byte[] reply = queue is not null && queue.TryDequeue(out var frame) ? frame : [];
                owner.Steps.Add(new("read", reply.ToArray(), length, owner.Kind == Dialect.Cloud3S ? null : timeoutMilliseconds, null, null)); return reply.ToArray();
            }
            public byte[] GetInputReport(byte reportId, int length)
            {
                ObjectDisposedException.ThrowIf(disposed, this); Assert.Equal(Dialect.Kingston, owner.Kind); Assert.Equal(6, reportId); Assert.Equal(62, length); dongle.Prepares++;
                if (dongle.PrepareFails) throw new IOException("prepare read refused");
                var reply = new byte[62]; reply[0] = 6; return reply;
            }
            public string Error() { ObjectDisposedException.ThrowIf(disposed, this); Assert.Equal(Dialect.Cloud3, owner.Kind); dongle.Errors++; return dongle.ErrorText; }
            public void SetNonBlocking(bool nonBlocking) { ObjectDisposedException.ThrowIf(disposed, this); Assert.Equal(Dialect.Cloud3S, owner.Kind); Assert.True(nonBlocking); owner.Steps.Add(new("nonblocking", null, null, null, 1, null)); }
            public byte[] GetFeatureReport(byte reportId, int length) => throw new InvalidOperationException("No source feature read in golden poll contexts.");
            public void Dispose() { Assert.False(disposed); disposed = true; owner.Closes++; owner.Steps.Add(new("close", null, null, null, null, null)); }
        }
    }
    private static Dictionary<string, object?> Entry(int pid, string path, int page, int usage, string? product = null, string? serial = null)
    {
        var entry = new Dictionary<string, object?> { ["product_id"] = pid, ["path"] = EncodedBytes(Encoding.ASCII.GetBytes(path)), ["interface_number"] = 3, ["usage_page"] = page, ["usage"] = usage };
        if (product is not null) entry["product_string"] = product; if (serial is not null) entry["serial_number"] = serial; return entry;
    }
    private static Dictionary<string, object?>[] KingstonEntries(int pid = 0x1718, bool vendor = true) => new[] { (0xff13, 1), (12, 1), (12, 1) }.Select((x, n) => Entry(pid, $"kx-{n}", vendor ? x.Item1 : 12, x.Item2, "HyperX Cloud II Wireless", "s")).ToArray();
    private static Dictionary<string, object?>[] Cloud3SEntries(int pid = 0x02cc) => new[] { (12, 1), (0xff13, 1), (11, 5), (0xffc0, 0x202), (0x1c0, 1), (0x170f, 0x202) }.Select(x => Entry(pid, $"{x.Item1:x4}:{x.Item2:x4}", x.Item1, x.Item2, "HyperX Cloud III S Wireless")).ToArray();
    private static byte[] KingstonReply(int command, int level = 0, int charging = 0)
    { var reply = new byte[64]; reply[0] = 11; reply[2] = 187; reply[3] = checked((byte)command); reply[4] = checked((byte)charging); reply[7] = checked((byte)level); return reply; }
    private const string Cloud3Path = @"\\?\hid#vid_03f0&pid_05b7&mi_03&col01#8&1234abcd&0&0000#{4d1e55b2-f16f-11cf-88cb-001111000030}";
    private const string CorePath = @"\\?\hid#vid_0951&pid_173f&mi_03&col03#8&1234abcd&0&0002#{4d1e55b2-f16f-11cf-88cb-001111000030}";
    private static Dictionary<string, object?>[] Cloud2CoreEntries(int pid = 0x0995, string tag = "") => [Entry(pid, Cloud3Path.Replace("05b7", "0995", StringComparison.Ordinal) + tag, 12, 1), Entry(pid, Cloud3Path.Replace("05b7", "0995", StringComparison.Ordinal).Replace("col01", "col02", StringComparison.Ordinal) + tag, 0xff13, 1)];
    private static Dictionary<string, object?>[] AlternateEntries() => new[] { ("consumer", 12, 1), ("telephony", 11, 5), ("vendor", 0xff13, 1) }.Select(x => Entry(0x0fcc, Cloud3Path.Replace("05b7", "0fcc", StringComparison.Ordinal) + x.Item1, x.Item2, x.Item3)).ToArray();
}
