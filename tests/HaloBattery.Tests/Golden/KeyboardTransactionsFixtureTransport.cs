using System.Text;
using System.Text.Json;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers.Generic;
using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Core.Transport;

namespace HaloBattery.Tests.Golden;

public static partial class KeyboardTransactionsAdapters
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
        public Dictionary<ushort, Dictionary<string, object?>[]> Entries = new();
        public Queue<byte[]> Replies = new();
        public readonly HashSet<string> FailReadPaths = new(StringComparer.Ordinal);
        public int FeatureResult = 64;
        public bool FeatureError = false, OpenError = false, Silent = false;
        public int FlowOnline = 1, FlowLevel = 57, FlowCharge = 1, FlowMv = 3790;
        public byte[][] Noise = [];
        public object? OutputLength = null;
        public int Opens, FailedOpens, Closes;
        private (HidDeviceInfo Info, Dictionary<string, object?> Row)[] nativeRows = [];
        private void ObserveIdentityReturn(Dictionary<string, object?>[] rows)
        {
            var identity = rows.Select(e => e.Where(p => p.Key is not ("input_report_byte_length" or "output_report_byte_length")).ToDictionary(p => p.Key, p => p.Value)).ToArray();
            if (identity.Length > 0 && !Enumerations.Any(e => Canonical(JsonSerializer.SerializeToElement(e)) == Canonical(JsonSerializer.SerializeToElement(identity)))) Enumerations.Add(identity);
        }
        public void CaptureKeychronHelperReturns(KeychronProvider provider)
        {
            Assert.Equal("keychron", Module);
            // export_golden_vectors.py263-270 observes EVERY Python return of a
            // nonempty list of HID dictionaries, including Keychron._picks and the
            // list comprehensions of keychron.py poll: `mine` for each id in PIDS,
            // followed by _picks(mine) when `mine` is not empty.
            // Re-evaluate the actual pure production selector on the ORIGINAL
            // source lists, never on a golden enumeration/Expected output.
            foreach (ushort pid in KeychronProvider.Pids.Keys)
            {
                var mine = nativeRows.Where(p => p.Info.ProductId == pid).ToArray();
                if (mine.Length == 0) continue;
                ObserveIdentityReturn(mine.Select(p => p.Row).ToArray());
                var selected = provider.Picks(mine.Select(p => p.Info).ToArray());
                var rows = selected.Select(info => Assert.Single(mine, p => ReferenceEquals(p.Info, info)).Row).ToArray();
                ObserveIdentityReturn(rows);
            }
        }
        // keychron.py _special: its list comprehensions run before the PIDS loop, in this order.
        private void ObserveKeychronSpecial(Dictionary<string, object?>[] rows)
        {
            static int? Int(Dictionary<string, object?> e, string key) => e.GetValueOrDefault(key) is int value ? value : null;
            bool Raw(Dictionary<string, object?> e) => Int(e, "usage_page") == KeychronProvider.RawUsagePage && Int(e, "usage") == KeychronProvider.RawUsage;
            ObserveIdentityReturn(rows.Where(e => Int(e, "product_id") == KeychronProvider.FourK && Int(e, "usage_page") == 0xff0a && Int(e, "usage") == 1).ToArray());
            foreach (ushort pid in KeychronProvider.LegacyPids)
            {
                ObserveIdentityReturn(rows.Where(e => Int(e, "product_id") == pid && (Int(e, "usage_page") ?? 0) == 0x8c).ToArray());
                ObserveIdentityReturn(rows.Where(e => Int(e, "product_id") == pid && Raw(e)).ToArray());
            }
            ObserveIdentityReturn(rows.Where(e => Int(e, "product_id") == 0xd028 && Raw(e) && (e.GetValueOrDefault("product_string") as string ?? "").Contains("keychron", StringComparison.OrdinalIgnoreCase)).ToArray());
            foreach (ushort pid in KeychronProvider.KeyboardPids) ObserveIdentityReturn(rows.Where(e => Int(e, "product_id") == pid && Raw(e)).ToArray());
        }
        public HidReportLengths? Get(byte[] path)
        {
            var row = Assert.Single(Entries.Values.SelectMany(e => e), e => Bytes(JsonSerializer.SerializeToElement(e["path"])).AsSpan().SequenceEqual(path));
            if (Module == "cherry") return new((int)row["input_report_byte_length"]!, (int)row["output_report_byte_length"]!, 0);
            Assert.Equal("lofree", Module);
            // Source override supplies a Python-only invalid bool/float metadata
            // value in two subcases. Native caps are integers: mark incompatible.
            return OutputLength is null ? null : new(0, OutputLength is int length ? length : 0, 0);
        }
        public IReadOnlyList<HidDeviceInfo> Enumerate(ushort vendorId = 0, ushort productId = 0)
        {
            Assert.Equal(0, productId);
            var rows = Entries.GetValueOrDefault(vendorId) ?? [];
            ObserveIdentityReturn(rows);
            if (Module == "keychron") ObserveKeychronSpecial(rows);
            // export_golden_vectors.py records every returned list of HID dictionaries, list
            // comprehensions included: royuan.py poll builds `mine` for each id in PIDS.
            if (Module == "royuan")
                foreach (int pid in RoyuanProvider.ProductIds)
                    ObserveIdentityReturn(rows.Where(e => (int)e["product_id"]! == pid && (int)e["usage_page"]! == 0xffff && (int)e["usage"]! == 2).ToArray());
            // lofree.py _poll_flow `mine`, then _flow_pick `control` (only when `mine` is not
            // empty), and _aula_mice `cols`.
            if (Module == "lofree")
            {
                foreach (var (flowVid, flowPid) in LofreeProvider.FlowReceivers.Where(id => id.Vid == vendorId))
                {
                    var mine = rows.Where(e => Equals(e["product_id"], (int)flowPid)).ToArray(); ObserveIdentityReturn(mine);
                    if (mine.Length > 0)
                        ObserveIdentityReturn(mine.Where(e => Equals(e.GetValueOrDefault("vendor_id"), (int)flowVid) && Equals(e["product_id"], (int)flowPid)
                            && e.GetValueOrDefault("product_string") is string product && product.Trim().Equals(LofreeProvider.FlowProduct, StringComparison.OrdinalIgnoreCase)
                            && Equals(e["usage_page"], 0xff02) && Equals(e["usage"], 2)).ToArray());
                }
                if (vendorId == 0x320f)
                    ObserveIdentityReturn(rows.Where(e => e["product_id"] is int pid && LofreeProvider.AulaPids.ContainsKey((ushort)pid) && Equals(e["usage_page"], 0xff1c) && Equals(e["usage"], 0x92)).ToArray());
            }
            var items = rows.Select(e => { var item = Info(JsonSerializer.SerializeToElement(e)); return e.ContainsKey("vendor_id") ? item : item with { VendorId = vendorId }; }).ToArray();
            if (Module == "keychron") nativeRows = items.Select((info, ordinal) => (info, rows[ordinal])).ToArray();
            return items;
        }
        public IHidDevice OpenPath(byte[] path)
        {
            Assert.Contains(Entries.Values.SelectMany(e => e), e => Bytes(JsonSerializer.SerializeToElement(e["path"])).AsSpan().SequenceEqual(path));
            Assert.NotEqual("cherry", Module); string key = Encoding.ASCII.GetString(path);
            Steps.Add(new("open", path.ToArray(), null, null, null, OpenError ? "OSError" : null)); Opens++;
            if (OpenError) { FailedOpens++; throw new GoldenTransportException("OSError"); }
            return new Device(this, key);
        }
        private sealed class Device(Fixture owner, string path) : IHidDevice
        {
            private bool disposed;
            public int Write(ReadOnlySpan<byte> report)
            {
                ObjectDisposedException.ThrowIf(disposed, this); byte[] packet = report.ToArray();
                if (owner.Module == "keychron") CheckKeychron(packet);
                else
                {
                    Assert.Equal("lofree", owner.Module); Assert.Equal(17, packet.Length); Assert.Equal(8, packet[0]); Assert.Contains(packet[1], new byte[] { 3, 4 }); Assert.Equal(0x80, packet[5]);
                    Assert.All(packet[2..5], b => Assert.Equal(0, b)); Assert.All(packet[6..16], b => Assert.Equal(0, b)); Assert.Equal(0x55, packet.Sum(b => b) & 255);
                    if (!owner.Silent)
                    {
                        foreach (var noise in owner.Noise) owner.Replies.Enqueue(noise.ToArray());
                        owner.Replies.Enqueue(FlowReply(packet[1], packet[1] == 3 ? owner.FlowOnline : owner.FlowLevel, packet[1] == 3 ? 0 : owner.FlowCharge, packet[1] == 3 ? 0 : owner.FlowMv));
                    }
                }
                owner.Steps.Add(new("write", packet, null, null, packet.Length, null)); return packet.Length;
            }
            private static void CheckKeychron(byte[] packet) { Assert.Equal(64, packet.Length); Assert.Equal(new byte[] { 0xb3, 6 }, packet[..2]); Assert.All(packet[2..], b => Assert.Equal(0, b)); }
            public int SendFeatureReport(ReadOnlySpan<byte> report)
            {
                ObjectDisposedException.ThrowIf(disposed, this); byte[] packet = report.ToArray();
                if (owner.Module == "keychron") CheckKeychron(packet);
                else { Assert.Equal("royuan", owner.Module); Assert.Equal(65, packet.Length); Assert.Equal(0, packet[0]); Assert.Equal(0xf7, packet[1]); Assert.Equal(8, packet[8]); Assert.All(packet[2..8], b => Assert.Equal(0, b)); Assert.All(packet[9..], b => Assert.Equal(0, b)); }
                int result = owner.Module == "royuan" ? 65 : owner.FeatureResult;
                owner.Steps.Add(new("feature", packet, null, null, owner.FeatureError ? null : result, owner.FeatureError ? "OSError" : null));
                if (owner.FeatureError) throw new GoldenTransportException("OSError"); return result;
            }
            public byte[] Read(int length, int timeoutMilliseconds)
            {
                ObjectDisposedException.ThrowIf(disposed, this); Assert.Contains(owner.Module, new[] { "keychron", "lofree" });
                Assert.Equal(owner.Module == "keychron" ? 64 : 17, length); Assert.Contains(timeoutMilliseconds, owner.Module == "keychron" ? new[] { 500 } : new[] { 30, 250 });
                bool error = owner.FailReadPaths.Contains(path); byte[] result = !error && owner.Replies.TryDequeue(out var reply) ? reply : [];
                owner.Steps.Add(new("read", error ? null : result.ToArray(), length, timeoutMilliseconds, null, error ? "OSError" : null));
                if (error) throw new GoldenTransportException("OSError"); return result.ToArray();
            }
            public byte[] GetFeatureReport(byte reportId, int length)
            {
                ObjectDisposedException.ThrowIf(disposed, this); Assert.Equal("royuan", owner.Module); Assert.Equal(0, reportId); Assert.Equal(65, length);
                byte[] result = owner.Replies.TryDequeue(out var reply) ? reply : []; owner.Steps.Add(new("get-feature", result.ToArray(), length, reportId, null, null)); return result.ToArray();
            }
            public void Dispose() { Assert.False(disposed); disposed = true; owner.Closes++; owner.Steps.Add(new("close", null, null, null, null, null)); }
            public void SetNonBlocking(bool nonBlocking) => throw new InvalidOperationException("No source mode operation");
            public byte[]? GetReportDescriptor(int maximumLength = 4096) => throw new InvalidOperationException("No source descriptor read");
            public HidReportLengths? GetReportLengths() => throw new InvalidOperationException("Metadata supplied through injected caps");
        }
    }
    private static Dictionary<string, object?> Entry(int pid, string path, int iface, int page, int usage, int? vid = null, object? product = null, bool hasProduct = false)
    {
        var e = new Dictionary<string, object?> { ["product_id"] = pid, ["path"] = EncodedBytes(Encoding.ASCII.GetBytes(path)), ["interface_number"] = iface, ["usage_page"] = page, ["usage"] = usage };
        if (vid is int vendor) e["vendor_id"] = vendor; if (product is not null || hasProduct) e["product_string"] = product; return e;
    }
    private static Dictionary<string, object?>[] Nape() => [Entry(0xd026, "nape-mouse", 0, 1, 2), Entry(0xd026, "nape-vendor", 1, 0xffc1, 1), Entry(0xd026, "nape-via", 3, 0xff60, 0x61)];
    private static Dictionary<string, object?>[] KeychronPair(string a = "r1", string b = "r2") => [Entry(0xd028, a, 4, 0xffc1, 1), Entry(0xd028, b, 4, 0xffc1, 1)];
    private static Dictionary<string, object?>[] LinkKmOs() => new[] { ("km-if0", 0, 1, 2), ("km-if1-a", 1, 1, 4), ("km-if1-b", 1, 0x8c, 1), ("km-if2-a", 2, 12, 1), ("km-if2-b", 2, 1, 0x80), ("km-if2-c", 2, 1, 6), ("km-if4-a", 4, 1, 6), ("km-if4-b", 4, 1, 6) }.Select(x => Entry(0xd026, x.Item1, x.Item2, x.Item3, x.Item4)).ToArray();
    private static byte[] KeychronReply(int level, bool charging = false) { var r = new byte[64]; r[0] = 0xb4; r[1] = 6; r[20] = checked((byte)(level | (charging ? 0x80 : 0))); return r; }
    private static Dictionary<string, object?> RoyuanEntry(int pid = 0x4011, int page = 0xffff, int usage = 2, int iface = 2, string path = "royuan") => Entry(pid, path, iface, page, usage, 0x3151, "2.4G Wireless Keyboard");
    private static byte[] RoyuanReply(int level = 96, bool online = true) { var r = new byte[65]; r[1] = 1; r[2] = checked((byte)level); r[4] = online ? (byte)0 : (byte)1; r[6] = 1; r[7] = 1; return r; }
    private static Dictionary<string, object?>[] FlowEntries(int vid = 0x05ac, int pid = 0x024f) => new[] { (0, 1, 6), (1, 1, 2), (1, 0xff02, 2), (1, 0xff04, 2), (1, 1, 6), (1, 12, 1), (1, 1, 0x80) }.Select((x, n) => Entry(pid, $"{vid:x4}-{pid:x4}-{n}-{x.Item2:x4}-{x.Item3:x4}", x.Item1, x.Item2, x.Item3, vid, "2.4G Wireless Receiver")).ToArray();
    private static byte[] FlowReply(int command, int value = 0, int charging = 0, int mv = 0, int status = 0, bool breakChecksum = false)
    { var r = new byte[17]; r[0] = 8; r[1] = checked((byte)command); r[2] = checked((byte)status); r[6] = checked((byte)value); r[7] = checked((byte)charging); r[8] = checked((byte)(mv >> 8)); r[9] = (byte)(mv & 255); r[16] = (byte)((0x55 - r[..16].Sum(b => b)) & 255); if (breakChecksum) r[16] ^= 255; return r; }
    private static Dictionary<string, object?>[] HyzenEntries(int pid = 0x0025) => new[] { (0, 1, 6), (1, 1, 6), (1, 12, 1), (1, 0xff1c, 0x92), (1, 1, 2), (1, 1, 0x80), (2, 12, 1) }.Select((x, n) => Entry(pid, $"{pid:x4}-{x.Item1}-{x.Item2:x4}-{n}", x.Item1, x.Item2, x.Item3, product: "HYZEN67@Lofree")).ToArray();
}
