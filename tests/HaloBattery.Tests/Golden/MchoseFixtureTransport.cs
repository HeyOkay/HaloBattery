using System.Text;
using System.Text.Json;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Core.Transport;

namespace HaloBattery.Tests.Golden;

public static partial class MchoseAdapters
{
    private sealed record WireStep(HidReplayOperation Operation)
    {
        public byte[]? Request { get; init; }
        public byte[]? Response { get; init; }
        public JsonElement? Result { get; init; }
        public int? Length { get; init; }
        public int? TimeoutMilliseconds { get; init; }
        public byte? ReportId { get; init; }
        public bool? NonBlocking { get; init; }
        public Exception? Failure { get; init; }
    }
    private sealed class Puck(string kind, IEnumerable<byte[]> replies)
    {
        public string Kind = kind;
        public Queue<byte[]> Replies = new(replies);
        public byte[]? Fixed;
        public bool Answer = true, Charging, Refuse, OpenError, ReadError;
        public int Level = 58, Writes, Reads;
        public string WriteMode = "ok";
        public JsonElement? WriteOutcome;
    }
    private sealed class Fixture(string name) : IHidTransport, HaloBattery.Core.Providers.Generic.IGenericHidReportCaps
    {
        public string Name = name;
        public SourceClock Clock = new();
        public Dictionary<string, object?>[] Entries = [];
        public MchoseReaderOverrides? ReaderOverrides;
        public List<WireStep> Steps = [];
        public List<JsonElement> Enumerations = [];
        public int Opens, FailedOpens, Closes;
        // test_device_pr352_mchose_kb.py setUp: output_length = REPORT_SIZE (the G75 Pro's 20 bytes)
        public int? KbOutputLength = 20;
        public HidReportLengths? Get(byte[] path) { Assert.Equal("mchose_kb", Name); return KbOutputLength is int length ? new(0, length, 0) : null; }
        public Puck Add(string path, string kind, params byte[][] replies) { var puck = new Puck(kind, replies); pucks[path] = puck; return puck; }
        public Puck At(string path) => pucks[path];
        private readonly Dictionary<string, Puck> pucks = new(StringComparer.Ordinal);
        public IReadOnlyList<HidDeviceInfo> Enumerate(ushort vendorId = 0, ushort productId = 0)
        {
            Assert.Equal(0, productId);
            // Deliberate addition (BatteryTray port): MchoseProvider also enumerates A8A4 (the cables of the
            // 2255 family and of the AJAZZ T520 Max) after the four Python vendors. Frozen mchose fixtures
            // contain no A8A4 entries, so it returns empty and leaves recorded enumerations unchanged.
            if (Name == "mchose") Assert.Contains(vendorId, new ushort[] { 0x5253, 0x3837, 0xa8a5, 0x2023, 0xa8a4 });
            else if (Name == "mchose_kb") Assert.Contains(vendorId, new ushort[] { 0x3554, 0x41e4 });
            // Deliberate addition (#326): MchoseV9Provider also polls wired USB 0D8C:0343 before 291D:385D.
            // Frozen mchose_v9 fixtures only contain 291D entries, so 0D8C returns empty and leaves
            // recorded enumerations unchanged.
            else Assert.Contains(vendorId, new ushort[] { 0x0d8c, 0x291d });
            var entries = Entries.Where(entry => (int)entry["vendor_id"]! == vendorId).ToArray();
            if (entries.Length != 0)
            {
                var value = JsonSerializer.SerializeToElement(entries);
                if (!Enumerations.Any(old => JsonElement.DeepEquals(old, value))) Enumerations.Add(value);
            }
            // The 1.18 oracle recorded a synthetic FF00 placeholder. Preserve that input
            // in the enumeration transcript above. Replay its battery exchange only on
            // the actual FF90 control page from #326. MchoseV9Tests rejects FF00 itself.
            return entries.Select(entry =>
            {
                var info = VendorWaveOneAdapters.Info(JsonSerializer.SerializeToElement(entry));
                return Name == "mchose_v9" && info is { VendorId: 0x291d, ProductId: 0x385d, UsagePage: 0xff00, Usage: 1 }
                    ? info with { UsagePage = 0xff90 } : info;
            }).ToArray();
        }
        public IHidDevice OpenPath(byte[] path)
        {
            string key = Encoding.ASCII.GetString(path);
            bool found = pucks.TryGetValue(key, out var puck);
            var failure = !found || puck!.OpenError ? new GoldenTransportException("OSError") : null;
            Opens++; Steps.Add(new(HidReplayOperation.OpenPath) { Request = path.ToArray(), Failure = failure });
            if (failure is not null) { FailedOpens++; throw failure; }
            return new Device(this, puck!);
        }
        public void OverrideRead(byte[] path, object? result = null, bool error = false)
        { Steps.Add(new(HidReplayOperation.Read) { Request = path.ToArray(), Result = error ? null : JsonSerializer.SerializeToElement(result), Failure = error ? new GoldenTransportException("OSError") : null }); }
        private sealed class Device(Fixture owner, Puck puck) : IHidDevice
        {
            private bool disposed;
            public int SendFeatureReport(ReadOnlySpan<byte> report)
            {
                ObjectDisposedException.ThrowIf(disposed, this); puck.Writes++;
                var packet = report.ToArray();
                if (puck.Kind == "a5") Assert.Equal(Pad([0, 0, 0, 2, 2, 0, 0x83], 65), packet);
                else
                {
                    Assert.Equal("status", puck.Kind); Assert.Contains(packet[0], new byte[] { 0x11, 0x12 }); Assert.Equal(packet[0] == 0x11 ? 21 : 65, packet.Length);
                    Assert.Equal(new byte[] { packet[0], 0xf9 }.Concat(Enumerable.Repeat((byte)255, packet.Length - 2)).ToArray(), packet);
                }
                owner.Steps.Add(new(HidReplayOperation.SendFeatureReport) { Request = packet, Result = JsonSerializer.SerializeToElement(packet.Length) }); return packet.Length;
            }
            public byte[] GetFeatureReport(byte reportId, int length)
            {
                ObjectDisposedException.ThrowIf(disposed, this); puck.Reads++;
                byte[] response;
                if (puck.Kind == "a5") { Assert.Equal((0, 65), ((int)reportId, length)); response = puck.Answer ? new byte[] { 0 }.Concat(A5Reply(puck.Level, puck.Charging)).ToArray() : new byte[length]; }
                else { Assert.Equal("status", puck.Kind); Assert.Contains(reportId, new byte[] { 0x11, 0x12 }); Assert.Equal(reportId == 0x11 ? 21 : 65, length); response = puck.Fixed ?? []; }
                owner.Steps.Add(new(HidReplayOperation.GetFeatureReport) { ReportId = reportId, Length = length, Response = response }); return response.ToArray();
            }
            public int Write(ReadOnlySpan<byte> report)
            {
                ObjectDisposedException.ThrowIf(disposed, this); puck.Writes++; var packet = report.ToArray();
                if (puck.Kind == "headset")
                {
                    Assert.Equal(64, packet.Length); Assert.True(packet.SequenceEqual(Pad([0x55, 0x65, 1], 64)) || packet.SequenceEqual(Pad([0x55, 0xaa, 1, 0, 1, 0, 1, 0xb, 0], 64)), "Unsourced headset frame.");
                }
                else if (puck.Kind == "v9") Assert.Equal(Pad([0x55, 0x65, 1], 64), packet);
                else { Assert.Equal("kb", puck.Kind); Assert.Equal(Convert.FromHexString("134a01000000000000000000000000000000005e"), packet); }
                string? failureType = puck.Refuse || puck.WriteMode == "raise" ? "OSError" : puck.WriteMode == "valueerror" ? "ValueError" : null;
                var failure = failureType is null ? null : new GoldenTransportException(failureType);
                var outcome = puck.WriteOutcome ?? JsonSerializer.SerializeToElement(puck.WriteMode == "-1" ? -1 : packet.Length);
                owner.Steps.Add(new(HidReplayOperation.Write) { Request = packet, Result = failure is null ? outcome : null, Failure = failure });
                if (failure is not null) { if (failureType == "ValueError") throw new ArgumentException("Source ValueError"); throw failure; }
                return SourceInteger(outcome, out int sent) ? sent : int.MinValue;
            }
            public byte[] Read(int length, int timeoutMilliseconds)
            {
                ObjectDisposedException.ThrowIf(disposed, this); puck.Reads++;
                Assert.NotEqual("kb", puck.Kind); // Frozen keyboard polls are guarded before any read.
                Assert.Equal(64, length); Assert.Equal(puck.Kind == "headset" ? 400 : 500, timeoutMilliseconds);
                var failure = puck.ReadError ? new GoldenTransportException("OSError") : null;
                if (failure is not null) { owner.Steps.Add(new(HidReplayOperation.Read) { Length = length, TimeoutMilliseconds = timeoutMilliseconds, Failure = failure }); throw failure; }
                var response = puck.Fixed ?? (puck.Replies.TryDequeue(out var reply) ? reply : []);
                owner.Steps.Add(new(HidReplayOperation.Read) { Length = length, TimeoutMilliseconds = timeoutMilliseconds, Response = response }); return response.ToArray();
            }
            public void SetNonBlocking(bool nonBlocking) { Assert.Equal("kb", puck.Kind); Assert.True(nonBlocking); owner.Steps.Add(new(HidReplayOperation.SetNonBlocking) { NonBlocking = nonBlocking }); }
            public void Dispose() { Assert.False(disposed); disposed = true; owner.Closes++; owner.Steps.Add(new(HidReplayOperation.Close)); }
            public byte[]? GetReportDescriptor(int maximumLength = 4096) => throw new InvalidOperationException("No source descriptor read.");
            public HidReportLengths? GetReportLengths() => throw new InvalidOperationException("No source report caps query.");
        }
    }
    private static byte[] Pad(byte[] bytes, int length) { var result = new byte[length]; bytes.CopyTo(result, 0); return result; }
    /// <summary>
    /// export_golden_vectors.py records every returned nonempty list of HID dictionaries, list
    /// comprehensions included. mchose.py poll builds `cols` for each (vid, pid) group after
    /// all four enumerations, then narrows it with one more comprehension per family; the
    /// observations are added in that order (first occurrence wins, as in the exporter).
    /// </summary>
    private static void ObserveMchoseSelections(Fixture fixture)
    {
        static int Int(Dictionary<string, object?> e, string key) => e.GetValueOrDefault(key) is int value ? value : 0;
        void Observe(IEnumerable<Dictionary<string, object?>> rows)
        {
            var list = rows.ToArray(); if (list.Length == 0) return;
            var value = JsonSerializer.SerializeToElement(list);
            if (!fixture.Enumerations.Any(old => JsonElement.DeepEquals(old, value))) fixture.Enumerations.Add(value);
        }
        var infos = MchoseProvider.VendorIds.SelectMany(vid => fixture.Entries.Where(e => Int(e, "vendor_id") == vid)).ToArray();
        foreach (var group in infos.GroupBy(e => (Vid: Int(e, "vendor_id"), Pid: Int(e, "product_id"))))
        {
            var (vid, pid) = group.Key;
            // mchose.py NEW_MOUSE_TARGETS, MC_TARGETS (1018, K87 V3 1015), HEADSET_PIDS (with R9 6013), A5_PIDS
            bool newMouse = pid is 0x100b or 0x100a or 0x4018, mc = pid is 0x1018 or 0x1015, headset = pid is 0x6008 or 0x600a or 0x6045 or 0x6013;
            if (vid == 0x3837 && pid == 0x6044 || vid == 0x3837 && !newMouse && !mc && !headset || vid == 0xa8a5 && pid != 0x2255
                || vid == 0x2023 && pid is not (0xf013 or 0xf015 or 0xf017 or 0xf018 or 0xf019)) continue;
            var cols = group.Where(e => Int(e, "usage_page") >= 0xff00).ToArray(); Observe(cols);
            if (vid == 0xa8a5) Observe(cols.Where(e => Int(e, "usage_page") == 0xff01));
            else if (vid == 0x2023) Observe(cols.Where(e => Int(e, "usage_page") == 0xffff));
            else if (pid == 0x6045) Observe(cols.Where(e => Int(e, "usage_page") == 0xff90 && Int(e, "usage") == 1));
            else if (pid == 0x6013) Observe(cols.Where(e => Int(e, "usage_page") == 0xff07 && Int(e, "usage") == 0x0222));
            else if (headset) { }
            else if (vid == 0x3837) Observe(cols.Where(e => Int(e, "interface_number") == 2 && Int(e, "usage_page") == (pid == 0x1015 ? 0xff80 : 0xff01) && Int(e, "usage") == 1));
        }
    }
    private static Dictionary<string, object?> Entry(int vid, int pid, string path, int iface, int page, int usage, string product) => new()
    { ["vendor_id"] = vid, ["product_id"] = pid, ["path"] = EncodedBytes(Encoding.ASCII.GetBytes(path)), ["interface_number"] = iface, ["usage_page"] = page, ["usage"] = usage, ["product_string"] = product };
    private static string PathOf(Dictionary<string, object?> entry) => Encoding.ASCII.GetString(Bytes(JsonSerializer.SerializeToElement(entry["path"])));
    private static Dictionary<string, object?>[] A5Entries(int pid = 0xf013) => new[] { (0, 1, 2), (1, 0xffa0, 1), (1, 0xffff, 1), (1, 1, 6), (1, 12, 1), (1, 1, 0x80), (2, 0xffff, 0) }
        .Select(s => Entry(0x2023, pid, $"a5-{s.Item1}-{s.Item2:x4}-{s.Item3:x2}", s.Item1, s.Item2, s.Item3, "MCHOSE A5 2.4G")).ToArray();
    private static byte[] A5Reply(int level = 58, bool charging = false) => Pad([0xa1, 0, 0, 0, 0, 0x83, charging ? (byte)1 : (byte)0, checked((byte)level)], 64);
    private static Dictionary<string, object?> Descriptor(int pid, string path, int iface = 2, int page = 0xff01, int usage = 1, int vid = 0x3837) => Entry(vid, pid, path, iface, page, usage, "MCHOSE test device");
    private static Dictionary<string, object?>[] HeadsetEntries(bool dongle = true)
    {
        var entries = new[] { 0xff90, 0xff82, 0xff21, 0xff22, 0xb, 0xc }.Select(page => Entry(0x3837, 0x600a, $"head-0-{page:x4}", 0, page, 1, "MCHOSE V9 Turbo+")).ToList();
        if (dongle) entries.Add(Entry(0x3837, 0x6008, "dongle-0-ff00", 0, 0xff00, 1, "V9 Turbo")); return entries.ToArray();
    }
    private static Dictionary<string, object?>[] X9Entries(bool cable = false) => (cable ? new[] { 0xff22, 0xc, 0xb, 0xff90, 0xff82 } : [0xff21, 0xff22, 0xc, 0xb, 0xff90, 0xff82])
        .Select(page => Entry(0x3837, cable ? 0x6044 : 0x6045, $"{(cable ? "x9c" : "x9")}-{page:x4}", 0, page, 1, cable ? "MCHOSE X9 HEADSET" : "MCHOSE X9")).ToArray();
    private static byte[] AudioReply(int level = 100, bool charging = false, int sleep = 1) => Pad([0x55, 0xaa, 1, 0, 3, 0, 1, 0xb, checked((byte)sleep), (byte)(level | (charging ? 0x80 : 0)), 0], 64);
    private static byte[] Status55Reply(int level = 100, int state = 2) => Pad([0x55, 0x65, checked((byte)level), checked((byte)state)], 64);
    private static Dictionary<string, object?>[] KeyboardEntries(int vid = 0x41e4, int pid = 0x2001) => new[] { (0, 1, 6), (1, 1, 6), (1, 0xff02, 2), (1, 12, 1), (1, 0xff04, 2) }
        .Select(s => Entry(vid, pid, $"kb-{s.Item1}-{s.Item2:x4}-{s.Item3:x2}", s.Item1, s.Item2, s.Item3, "MCHOSE 2.4G Wireless")).ToArray();
    private static Dictionary<string, object?> V9Entry(string path = "v9", int page = 0xff00, int pid = 0x385d, string product = "") => Entry(0x291d, pid, path, 0, page, 1, product);
    private static byte[] V9Reply(int status = 0) => Pad([0x55, 0x65, 46, checked((byte)status)], 64);
}
