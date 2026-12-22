using System.Text;
using System.Text.Json;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers.Generic;
using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Core.Transport;

namespace HaloBattery.Tests.Golden;

public static partial class AudioLinkStatesAdapters
{
    private sealed record WireStep(string Operation, byte[]? Data, int? Length, int? Timeout, int? Result, string? Error);
    private sealed class SourceClock : IClock
    {
        public double Now = 1000;
        public double UnixSeconds => Now;
        public readonly List<double> Sleeps = [];
        public ValueTask DelayAsync(TimeSpan delay, CancellationToken token = default) { token.ThrowIfCancellationRequested(); Sleeps.Add(delay.TotalSeconds); return ValueTask.CompletedTask; }
    }
    private sealed class Fixture(string module) : IHidTransport, ITurtleBeachSessionFactory, IGenericHidReportCaps
    {
        public readonly SourceClock Clock = new();
        public Dictionary<string, object?>[] Entries = [];
        public readonly List<WireStep> Steps = [];
        public readonly List<Dictionary<string, object?>[]> Enumerations = [];
        public Queue<byte[]> Replies = new(), Noise = new();
        public readonly List<byte[]> Written = [];
        public bool Stuck = true;
        public string Test = "";
        public int Level = 80, Opens, Closes, ControlReads;
        public Queue<byte[]> ExpectedAudezeWrites = new();
        public IReadOnlyList<HidDeviceInfo> Enumerate(ushort vendorId = 0, ushort productId = 0)
        {
            Assert.Equal(0, productId); Assert.Equal(module switch { "audeze" => 0x3329, "fractal" => 0x36bc, _ => 0x0b0e }, vendorId);
            var identity = Entries.Select(e => e.Where(x => IdentityFields.Contains(x.Key)).ToDictionary(x => x.Key, x => x.Value)).ToArray();
            if (identity.Length != 0) Enumerations.Add(identity);
            return Entries.Select(e => { var info = VendorWaveOneAdapters.Info(JsonSerializer.SerializeToElement(e)); return e.ContainsKey("vendor_id") ? info : info with { VendorId = vendorId }; }).ToArray();
        }
        private void Open(byte[] path)
        {
            Assert.Contains(Entries, e => Bytes(JsonSerializer.SerializeToElement(e["path"])).AsSpan().SequenceEqual(path));
            Opens++; Steps.Add(new("open", path.ToArray(), null, null, null, null));
        }
        public IHidDevice OpenPath(byte[] path) { Assert.NotEqual("audeze", module); Open(path); return new Device(this, module); }
        ITurtleBeachSession ITurtleBeachSessionFactory.Open(byte[] path) { Assert.Equal("audeze", module); Open(path); return new AudezeSession(this); }
        public HidReportLengths? Get(byte[] path)
        {
            Assert.Equal("fractal", module);
            var row = Assert.Single(Entries, e => Bytes(JsonSerializer.SerializeToElement(e["path"])).AsSpan().SequenceEqual(path));
            return new((int)row["input_report_byte_length"]!, (int)row["output_report_byte_length"]!, 0);
        }
        private sealed class AudezeSession(Fixture owner) : ITurtleBeachSession
        {
            private byte[]? pending;
            private bool disposed;
            public int Write(ReadOnlySpan<byte> report)
            {
                ObjectDisposedException.ThrowIf(disposed, this); Assert.NotEmpty(owner.ExpectedAudezeWrites);
                Assert.Equal(owner.ExpectedAudezeWrites.Dequeue(), report.ToArray());
                pending = report.ToArray(); owner.Written.Add(pending); owner.Steps.Add(new("write", pending.ToArray(), null, null, 62, null)); return 62;
            }
            public byte[] GetInputReport(byte reportId, int length)
            {
                ObjectDisposedException.ThrowIf(disposed, this); Assert.Equal(7, reportId); Assert.Equal(62, length); owner.ControlReads++;
                if (pending is null) return [];
                var sent = pending; pending = null;
                // Immutable FakeDongle.get_input_report(): consume last written
                // request once; extra control reads are empty. These GET calls
                // are validated here even though frozen exporter omits them.
                if (owner.Stuck) { var echo = new byte[62]; echo[0] = 7; echo[2] = sent[2]; return echo; }
                // Deliberate difference: C# honours the fragment length; Python read leftovers. Python's
                // FakeDongle answered `07 05 5d 07 00 d6 0c 00 00 <level>`, whose len 5 covers only
                // `07 00 d6 0c 00`, so C# finds no level in it. The named tests get the real framing of the
                // same level (`07 09 80 05 5d 05 00 d6 0c 00 00 <level>`); the recorded writes and
                // statuses stay as they are.
                var battery = new byte[62];
                (FramedLevelTests.Contains(owner.Test) ? new byte[] {7, 9, 0x80, 5, 0x5d, 5, 0, 0xd6, 0x0c, 0, 0, (byte)owner.Level} : new byte[] {7, 5, 0x5d, 7, 0, 0xd6, 0x0c, 0, 0, (byte)owner.Level}).CopyTo(battery, 0); return battery;
            }
            public void Dispose() { Assert.False(disposed); disposed = true; owner.Closes++; owner.Steps.Add(new("close", null, null, null, null, null)); }
        }
        private sealed class Device(Fixture owner, string module) : IHidDevice
        {
            private bool disposed;
            public int Write(ReadOnlySpan<byte> report)
            {
                ObjectDisposedException.ThrowIf(disposed, this); var data = report.ToArray(); Assert.Equal(64, data.Length);
                if (module == "jabra") { Assert.Equal(5, data[0]); Assert.Equal(4, data[1]); Assert.Equal(0, data[2]); Assert.Equal(0x46, data[4]); Assert.True(data[5] == 0x12 && data[6] == 2 || data[5] == 2 && data[6] == 0); Assert.All(data[7..], b => Assert.Equal(0, b)); }
                else { Assert.Equal(2, data[0]); Assert.Contains(data[1], new byte[] { 0x11, 0xf1 }); Assert.Equal(0x21, data[2]); Assert.All(data[3..], b => Assert.Equal(0, b)); }
                owner.Written.Add(data); owner.Steps.Add(new("write", data, null, null, 64, null)); return 64;
            }
            public byte[] Read(int length, int timeoutMilliseconds)
            {
                ObjectDisposedException.ThrowIf(disposed, this); Assert.Equal(64, length); Assert.Equal(module == "jabra" ? 300 : 250, timeoutMilliseconds);
                var r = owner.Noise.TryDequeue(out var noise) ? noise : owner.Written.Count != 0 && owner.Replies.TryDequeue(out var next) ? next : [];
                owner.Steps.Add(new("read", r.ToArray(), length, timeoutMilliseconds, null, null)); return r.ToArray();
            }
            public void Dispose() { Assert.False(disposed); disposed = true; owner.Closes++; owner.Steps.Add(new("close", null, null, null, null, null)); }
            public int SendFeatureReport(ReadOnlySpan<byte> r) => throw new InvalidOperationException("No source feature write");
            public byte[] GetFeatureReport(byte id, int n) => throw new InvalidOperationException("No source feature read");
            public void SetNonBlocking(bool value) => throw new InvalidOperationException("No source nonblocking call");
            public byte[]? GetReportDescriptor(int length = 4096) => throw new InvalidOperationException("No source descriptor call");
            public HidReportLengths? GetReportLengths() => throw new InvalidOperationException("Use supplied source metadata");
        }
    }
    private static readonly HashSet<string> FramedLevelTests = new(StringComparer.Ordinal)
    {
        "test_replug_brings_the_level_back_under_the_same_key", "test_zero_right_after_power_on_is_not_a_reading",
        "test_zero_after_the_grace_period_is_believed", "test_switching_off_and_on_starts_a_new_grace_period", "test_a_real_level_is_shown_at_once"
    };
    private static readonly HashSet<string> IdentityFields = new(StringComparer.Ordinal) { "vendor_id", "product_id", "usage_page", "usage", "interface_number", "path", "serial_number", "manufacturer_string", "product_string" };
    private static Dictionary<string, object?> Entry(int pid, string path, int page, int usage, int? iface = null, string? product = null, string? serial = null, int? vid = null)
    {
        var e = new Dictionary<string, object?> { ["product_id"] = pid, ["path"] = EncodedBytes(Encoding.ASCII.GetBytes(path)), ["usage_page"] = page, ["usage"] = usage };
        if (iface is int i) e["interface_number"] = i; if (product is not null) e["product_string"] = product; if (serial is not null) e["serial_number"] = serial; if (vid is int v) e["vendor_id"] = v; return e;
    }
    private static Dictionary<string, object?>[] AudezeEntries(string product = "Audeze Maxwell HID", int pid = 0x4b18) => [Entry(pid, @"\\?\hid#vid_3329&pid_4b18&mi_00&col02#x", 0xff13, 1, 0, product, "0000000000000000")];
    private static Dictionary<string, object?>[] JabraEntries(int pid = 0x24c7) => new[] { (0xb, 5), (0xff00, 1), (12, 1) }.Select((x, n) => Entry(pid, $"jabra-{x.Item1:x4}-{n}", x.Item1, x.Item2, 3, "Jabra Link 380")).ToArray();
    private static Dictionary<string, object?>[] FractalEntries(int pid = 1)
    { var e = Entry(pid, $"fractal-{pid:x4}", 0xff00, 1, product: "Fractal Scape", vid: 0x36bc); e["input_report_byte_length"] = 64; e["output_report_byte_length"] = 64; return [e]; }
    private static byte[] Frame(string hex) { var value = Convert.FromHexString(hex.Replace(" ", "")); var r = new byte[64]; value.CopyTo(r, 0); return r; }
    private static byte[] Battery(int sequence, int flags, int level) => Frame($"05 00 04 {sequence:x2} ca 12 02 {flags:x2} {level:x2} 0e 8f");
    private static byte[] Nak(int sequence) => Frame($"05 00 04 {sequence:x2} c7 fe 05");
    private static byte[] JabraName(int sequence, string text)
    { var bytes = Encoding.UTF8.GetBytes(text); var r = new byte[64]; new byte[] { 5, 0, 4, (byte)sequence, (byte)(0xc0 | (7 + bytes.Length)), 2, 0, (byte)bytes.Length }.CopyTo(r, 0); bytes.CopyTo(r, 8); return r; }
    // Literal immutable Audeze INIT+STATUS source table, independent of production.
    private static readonly byte[][] AudezeRequests = new[]
    {
        "06 08 80 05 5a 04 00 01 09 20", "06 08 80 05 5a 04 00 01 09 25", "06 07 80 05 5a 03 00 07 1c", "06 08 80 05 5a 04 00 01 09 28",
        "06 08 80 05 5a 04 00 83 2c 01", "06 08 80 05 5a 04 00 83 2c 07", "06 07 00 05 5a 03 00 07 1c", "06 08 80 05 5a 04 00 01 09 2d",
        "06 08 80 05 5a 04 00 01 09 2c", "06 08 80 05 5a 04 00 01 09", "06 08 80 05 5a 04 00 83 2c 0b", "06 08 80 05 5a 04 00 01 09 24",
        "06 08 80 05 5a 04 00 01 09 2f", "06 07 80 05 5a 03 00 d6 0c", "06 08 80 05 5a 04 00 01 09 22", "06 08 80 05 5a 04 00 01 09",
        "06 08 80 05 5a 04 00 83 2c 0b", "06 08 80 05 5a 04 00 01 09 24", "06 08 80 05 5a 04 00 01 09 2c", "06 08 80 05 5a 04 00 83 2c 07"
    }.Select(hex => { var r = new byte[62]; Convert.FromHexString(hex.Replace(" ", "")).CopyTo(r, 0); return r; }).ToArray();
}
