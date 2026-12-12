using System.Text;
using System.Text.Json;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers.Generic;
using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Core.Transport;

namespace HaloBattery.Tests.Golden;

public static partial class VendorReceiverSelectorsAdapters
{
    private sealed record WireStep(string Operation, byte[]? Data, int? Length, int? Timeout, int? Result, string? Error);
    private sealed class SourceClock : IClock
    {
        public double Now = 1000;
        public double UnixSeconds => Now;
        public ValueTask DelayAsync(TimeSpan delay, CancellationToken token = default) { token.ThrowIfCancellationRequested(); return ValueTask.CompletedTask; }
    }
    private static HidDeviceInfo Info(JsonElement value) => VendorWaveOneAdapters.Info(value);
    private sealed class Fixture(string module) : IHidTransport, IGenericHidReportCaps
    {
        public string Module { get; } = module;
        public readonly SourceClock Clock = new();
        public readonly List<WireStep> Steps = [];
        public readonly List<Dictionary<string, object?>[]> Enumerations = [];
        public Dictionary<string, object?>[] Entries = [];
        public Dictionary<string, Queue<byte[]>> Queues = new(StringComparer.Ordinal);
        public Dictionary<int, Queue<byte[]>> RequestReplies = new();
        public HashSet<string> ReadErrors = new(StringComparer.Ordinal);
        public int Requests, FeatureCount, Opens, Closes;
        private (HidDeviceInfo Info, Dictionary<string, object?> Row)[] nativeRows = [];
        public HidReportLengths? Get(byte[] path) => throw new InvalidOperationException("Immutable DAREU/iRocks source makes no native caps query.");
        private void ObserveIdentityReturn(Dictionary<string, object?>[] rows)
        {
            var identity = rows.Select(e => e.Where(p => IdentityFields.Contains(p.Key)).ToDictionary(p => p.Key, p => p.Value)).ToArray();
            if (identity.Length > 0 && !Enumerations.Any(e => Canonical(JsonSerializer.SerializeToElement(e)) == Canonical(JsonSerializer.SerializeToElement(identity)))) Enumerations.Add(identity);
        }
        public IReadOnlyList<HidDeviceInfo> Enumerate(ushort vendorId = 0, ushort productId = 0)
        {
            Assert.Equal(0, productId); Assert.Equal(Module switch { "dareu" => 0x260d, "irocks" => 0x14a5, "inphic" => 0x1d57, _ => 0x24ae }, vendorId); ObserveIdentityReturn(Entries);
            nativeRows = Entries.Select(e => { var info = Info(JsonSerializer.SerializeToElement(e)); if (!e.ContainsKey("vendor_id")) info = info with { VendorId = vendorId }; return (Info: info, Row: e); }).ToArray(); return nativeRows.Select(e => e.Info).ToArray();
        }
        public void CaptureCandidateReturns(InphicSnapshot? inphicBefore = null)
        {
            if (Module is not ("inphic" or "rapoo")) return;
            var pids = Module == "inphic" ? new[] { 0xfa65, 0xfa60, 0xfa41 } : new[] { 0x1413, 0x4613, 0x1924, 0x4824, 0x14a9, 0x185a, 0x418a };
            foreach (int pid in pids)
            {
                if (Module == "rapoo" && pid is 0x185a or 0x418a)
                {
                    // rapoo.py vt9pro_candidates (#109) returns its own descriptor list.
                    ObserveIdentityReturn(RapooProvider.Vt9ProCandidates(nativeRows.Select(p => p.Info).ToArray(), (ushort)pid)
                        .Select(info => Assert.Single(nativeRows, p => ReferenceEquals(p.Info, info)).Row).ToArray());
                    continue;
                }
                var mine = nativeRows.Where(p => p.Info.ProductId == pid).ToArray();
                if (mine.Length == 0) continue;
                // export_golden_vectors.py records every descriptor-list return; on the exporter's
                // Python 3.11 poll's `mine = [d for d in infos ...]` comprehension is one.
                ObserveIdentityReturn(mine.Select(p => p.Row).ToArray());
                var candidates = Module == "inphic" ? InphicProvider.Candidates(mine.Select(p => p.Info).ToArray()) : RapooProvider.Candidates(mine.Select(p => p.Info).ToArray());
                ObserveIdentityReturn(candidates.Select(info => Assert.Single(mine, p => ReferenceEquals(p.Info, info)).Row).ToArray());
                // inphic.py _poll_pid back-off branch (no collection learned, sweep not due):
                // `budget = [d for d in order if (usage_page, usage) == STATUS_USAGE][:1]`
                // is a comprehension frame too; its full list is the recorded return.
                if (Module == "inphic" && inphicBefore is not null && !inphicBefore.Chosen.ContainsKey((ushort)pid)
                    && Clock.Now - inphicBefore.Swept.GetValueOrDefault((ushort)pid) < 60)
                    ObserveIdentityReturn(candidates.Where(info => info.UsagePage == 0x000a && info.Usage == 0)
                        .Select(info => Assert.Single(mine, p => ReferenceEquals(p.Info, info)).Row).ToArray());
            }
        }
        public IHidDevice OpenPath(byte[] path)
        { Assert.Contains(Entries, e => Bytes(JsonSerializer.SerializeToElement(e["path"])).AsSpan().SequenceEqual(path)); Opens++; Steps.Add(new("open", path.ToArray(), null, null, null, null)); return new Device(this, Encoding.ASCII.GetString(path)); }
        private sealed class Device(Fixture owner, string path) : IHidDevice
        {
            private bool disposed;
            public int SendFeatureReport(ReadOnlySpan<byte> report)
            {
                ObjectDisposedException.ThrowIf(disposed, this); Assert.Contains(owner.Module, new[] { "dareu", "irocks" }); var packet = report.ToArray(); Assert.Equal(17, packet.Length); Assert.Equal(8, packet[0]); Assert.Contains(packet[1], owner.Module == "dareu" ? new byte[] { 4 } : new byte[] { 3, 4 }); Assert.All(packet[2..16], b => Assert.Equal(0, b)); Assert.Equal(0x55, packet.Sum(b => b) & 255);
                Assert.Equal(owner.Module == "dareu" ? "col7" : "command", path); owner.FeatureCount++; owner.Requests++; owner.Steps.Add(new("feature", packet, null, null, 17, null)); return 17;
            }
            public byte[] Read(int length, int timeoutMilliseconds)
            {
                ObjectDisposedException.ThrowIf(disposed, this);
                int expected = owner.Module is "dareu" or "irocks" ? 17 : owner.Module == "inphic" ? 100 : 64; Assert.Equal(expected, length);
                Assert.Contains(timeoutMilliseconds, owner.Module is "dareu" or "irocks" ? new[] { 30, 250, 500 } : new[] { 250 });
                Queue<byte[]>? queue;
                if (owner.Module == "dareu") { Assert.Equal("col4", path); queue = owner.FeatureCount == 0 ? null : owner.Queues.GetValueOrDefault(path); }
                else if (owner.Module == "irocks") { Assert.Equal("replies", path); queue = owner.RequestReplies.GetValueOrDefault(owner.Requests); }
                else queue = owner.Queues.GetValueOrDefault(path);
                bool error = owner.ReadErrors.Contains(path); var frame = !error && queue is not null && queue.TryDequeue(out var reply) ? reply : [];
                owner.Steps.Add(new("read", error ? null : frame.ToArray(), length, timeoutMilliseconds, null, error ? "OSError" : null)); if (error) throw new GoldenTransportException("OSError"); return frame.ToArray();
            }
            public void Dispose() { Assert.False(disposed); disposed = true; owner.Closes++; owner.Steps.Add(new("close", null, null, null, null, null)); }
            public int Write(ReadOnlySpan<byte> report) => throw new InvalidOperationException("No source output write");
            public byte[] GetFeatureReport(byte reportId, int length) => throw new InvalidOperationException("No source feature read");
            public void SetNonBlocking(bool nonBlocking) => throw new InvalidOperationException("No source mode operation");
            public byte[]? GetReportDescriptor(int maximumLength = 4096) => throw new InvalidOperationException("No source descriptor read");
            public HidReportLengths? GetReportLengths() => throw new InvalidOperationException("No source report caps query");
        }
    }
    private static Dictionary<string, object?> Entry(int pid, string path, int page, int usage, int? iface = null, string? product = null, int? vid = null)
    { var e = new Dictionary<string, object?> { ["product_id"] = pid, ["path"] = EncodedBytes(Encoding.ASCII.GetBytes(path)), ["usage_page"] = page, ["usage"] = usage }; if (iface is int i) e["interface_number"] = i; if (product is not null) e["product_string"] = product; if (vid is int v) e["vendor_id"] = v; return e; }
    private static Dictionary<string, object?>[] DareuEntries(int pid = 0x1074) => new[] { (1, 2), (0xff03, 0), (12, 1), (1, 0x80), (0xff01, 0), (0xff04, 2), (1, 6), (0xff02, 2) }.Select((x, n) => Entry(pid, $"col{n}", x.Item1, x.Item2)).ToArray();
    private static Dictionary<string, object?>[] IRocksEntries(int pid = 0xc009) => [Entry(pid, "replies", 0xff01, 0, 1, "Compx Wireless Mouse"), Entry(pid, "command", 0xff02, 2, 1, "Compx Wireless Mouse")];
    private static Dictionary<string, object?>[] InphicEntries(int pid = 0xfa65, string prefix = "kp") => new[] { (0, 1, 6), (1, 1, 2), (2, 1, 0x80), (2, 12, 1), (2, 10, 0), (2, 0xff00, 1), (3, 1, 6) }.Select(x => Entry(pid, $"{prefix}-{x.Item1}-{x.Item2:x4}-{x.Item3:x2}", x.Item2, x.Item3, x.Item1, pid == 0xfa65 ? "Inphic KP 8K" : "2.4G Wireless Device")).ToArray();
    private static Dictionary<string, object?>[] RapooEntries(int pid = 0x1413, string prefix = "recv", bool keyboard = false)
    {
        var shape = keyboard ? new[] { (0, 1, 6), (1, 1, 2), (2, 0xff00, 15), (2, 12, 1), (2, 1, 0x80), (2, 0xff00, 2), (2, 0xff00, 14) } : new[] { (0, 1, 2), (1, 1, 6), (1, 12, 1), (1, 1, 0x80), (1, 0xff00, 14), (1, 0xff00, 15), (1, 0xff00, 18), (1, 0xff00, 16), (1, 0xff00, 17), (1, 0xff00, 2), (2, 0xff00, 1) };
        return shape.Select((x, n) => Entry(pid, $"{prefix}-{x.Item1}-{x.Item2:x4}-{n}", x.Item2, x.Item3, x.Item1, keyboard ? "Rapoo Gaming Keyboard" : "Rapoo Gaming Device")).ToArray();
    }
    // test_device_pr212_dareu.reply() keeps the two-byte level/charge
    // layout for EVERY command, including the unrelated command0A event.
    // iRocks command03 has a distinct one-byte online layout below.
    private static byte[] DareuReply(int level = 0, int charging = 0, int command = 4, int status = 0, bool badChecksum = false)
    { var r = new byte[17]; r[0] = 9; r[1] = (byte)command; r[2] = (byte)status; r[5] = 2; r[6] = (byte)level; r[7] = (byte)charging; r[16] = (byte)((0x55 - r[..16].Sum(b => b)) & 255); if (badChecksum) r[16] ^= 255; return r; }
    private static byte[] CompxReply(int command = 4, int level = 0, int flag = 0, int status = 0, bool online = false, bool badChecksum = false)
    { var r = new byte[17]; r[0] = 9; r[1] = (byte)command; r[2] = (byte)status; r[5] = command == 4 ? (byte)2 : (byte)1; r[6] = command == 4 ? (byte)level : online ? (byte)1 : (byte)0; r[7] = (byte)flag; r[16] = (byte)((0x55 - r[..16].Sum(b => b)) & 255); if (badChecksum) r[16] ^= 255; return r; }
    private static byte[] InphicFrame(int model = 0x95, int sub = 1, int level = 75, bool shortFrame = false)
    { var r = new byte[shortFrame ? 5 : 100]; r[0] = 3; r[1] = (byte)model; r[2] = 0x40; r[3] = (byte)sub; r[4] = (byte)level; return r; }
    private static byte[] RapooFrame(bool keyboard = false, int state = 1, int level = 100)
    { var r = keyboard ? Convert.FromHexString("BD0100070046000154ADCF7D") : Convert.FromHexString("070201D007D007016400010101"); r[7] = (byte)state; r[8] = (byte)level; return r; }
    private static string PathOf(Dictionary<string, object?> e) => Encoding.ASCII.GetString(Bytes(JsonSerializer.SerializeToElement(e["path"])));
    private static string UsagePath(IEnumerable<Dictionary<string, object?>> rows, int page, int usage) => PathOf(Assert.Single(rows, e => (int)e["usage_page"]! == page && (int)e["usage"]! == usage));
}
