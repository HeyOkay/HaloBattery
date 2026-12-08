using System.Text;
using System.Text.Json;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Transport;

namespace HaloBattery.Tests.Golden;

public static partial class ControllerStreamsAdapters
{
    private sealed record WireStep(string Operation, byte[]? Data, int? Length, int? Timeout, object? Result, string? Error);
    private sealed class SourceClock : IClock
    {
        public double Now = 1000;
        public Queue<double>? MonotonicValues;
        public readonly List<double> Sleeps = [];
        public double UnixSeconds => Now;
        public double Monotonic() => MonotonicValues is null ? Now : MonotonicValues.Count != 0 ? MonotonicValues.Dequeue() : throw new InvalidDataException("Extra unsourced monotonic call");
        public ValueTask DelayAsync(TimeSpan delay, CancellationToken token = default) { token.ThrowIfCancellationRequested(); Sleeps.Add(delay.TotalSeconds); Now += delay.TotalSeconds; return ValueTask.CompletedTask; }
    }
    private sealed class Pad
    {
        public int Percent = 73;
        public bool Charging, Fail;
        public byte[] Serial = "controller0001"u8.ToArray();
    }
    private sealed class Puck(IEnumerable<object?>? frames = null)
    {
        public Queue<object?> Frames = new(frames ?? []);
        public byte[]? Endless;
        public bool OpenError, NonblockingError;
        public double OpenDelay;
        public int Reads;
        public double? FirstReadAt;
        public bool Closed;
        public Pad? Pad;
    }
    private sealed class Fixture(string module) : IHidTransport, IHidPresenceSource
    {
        public readonly SourceClock Clock = new();
        public JsonElement[] Entries = [];
        public readonly List<WireStep> Steps = [];
        public readonly List<JsonElement[]> Enumerations = [];
        public Dictionary<string, Puck> Devices = new(StringComparer.Ordinal);
        public IReadOnlySet<string>? PresencePaths = new HashSet<string>();
        public bool PresenceError, AdvanceFrames;
        public int Opens, Closes, PresenceCalls, EnumerateCalls;
        public IReadOnlySet<string>? InterfacePaths() { PresenceCalls++; if (PresenceError) throw new IOException("boom"); return PresencePaths; }
        public IReadOnlyList<HidDeviceInfo> Enumerate(ushort vendorId = 0, ushort productId = 0)
        {
            Assert.Equal(0, productId); Assert.Equal(module == "dji" ? 0x2ca3 : module == "shield" ? 0x0955 : 0x28de, vendorId); EnumerateCalls++;
            if (Entries.Length > 0) Enumerations.Add(Entries.Select(Identity).ToArray());
            return Entries.Select(e =>
            {
                int N(string key, int fallback = 0) => e.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out int n) ? n : fallback;
                string? T(string key) => e.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
                return new HidDeviceInfo(e.TryGetProperty("path", out var path) ? Bytes(path) : [], (ushort)N("vendor_id", vendorId), (ushort)N("product_id"), T("serial_number"), 0, null, T("product_string"), (ushort)N("usage_page"), (ushort)N("usage"), N("interface_number", -1)) { BusTypePresent = e.TryGetProperty("bus_type", out _), BusType = e.TryGetProperty("bus_type", out var bus) && bus.TryGetInt32(out int type) ? type : null };
            }).ToArray();
        }
        public IHidDevice OpenPath(byte[] path)
        {
            Assert.NotEqual("dji", module); var key = Convert.ToHexString(path); Devices.TryGetValue(key, out var source);
            if (source is not null) Clock.Now += source.OpenDelay;
            bool fail = source is null || source.OpenError;
            Steps.Add(new("open", path.ToArray(), null, null, null, fail ? "OSError" : null));
            if (fail) throw new GoldenTransportException("OSError");
            Opens++; source!.Closed = false; return new Device(this, module, source);
        }
        private sealed class Device(Fixture owner, string module, Puck source) : IHidDevice
        {
            private bool disposed;
            public int Write(ReadOnlySpan<byte> report)
            {
                Assert.Equal("shield", module); ObjectDisposedException.ThrowIf(disposed, this); byte[] data = report.ToArray();
                Assert.Equal(33, data.Length); Assert.Equal(4, data[0]); Assert.Equal(0, data[2]); Assert.All(data[3..], b => Assert.Equal(0, b)); Assert.Contains(data[1], new byte[] { 7, 58, 16 });
                bool fail = source.Pad!.Fail; owner.Steps.Add(new("write", data, null, null, fail ? null : 33, fail ? "OSError" : null)); if (fail) throw new GoldenTransportException("OSError");
                byte[] reply;
                if (data[1] == 7) reply = ShieldBattery(source.Pad.Percent);
                else if (data[1] == 16) reply = new byte[] { 3, 16, 0, 0, 2 }.Concat(source.Pad.Serial).Concat(new byte[46]).ToArray();
                else reply = new byte[] { 3, 58, 0, source.Pad.Charging ? (byte)1 : (byte)0, 2, source.Pad.Charging ? (byte)2 : (byte)1 }.Concat(new byte[59]).ToArray();
                source.Frames.Enqueue(new byte[] { 1 }.Concat(new byte[64]).ToArray()); source.Frames.Enqueue(reply); return 33;
            }
            public void SetNonBlocking(bool enabled)
            {
                Assert.Equal("steam", module); Assert.True(enabled); ObjectDisposedException.ThrowIf(disposed, this);
                owner.Steps.Add(new("nonblocking", null, null, null, 1, source.NonblockingError ? "OSError" : null)); if (source.NonblockingError) throw new GoldenTransportException("OSError");
            }
            public byte[] Read(int length, int timeoutMilliseconds)
            {
                ObjectDisposedException.ThrowIf(disposed, this); Assert.Equal(module == "steam" ? 64 : 65, length);
                if (module == "steam") Assert.Equal(0, timeoutMilliseconds); else Assert.InRange(timeoutMilliseconds, 1, 1000);
                source.Reads++; source.FirstReadAt ??= owner.Clock.Now; var raw = source.Frames.TryDequeue(out var next) ? next : source.Endless;
                if (raw is Exception) { owner.Steps.Add(new("read", null, length, module == "steam" ? null : timeoutMilliseconds, null, "OSError")); throw new GoldenTransportException("OSError"); }
                byte[] data = raw is byte[] bytes ? bytes.ToArray() : [];
                if (data.Length > 0 && owner.AdvanceFrames) owner.Clock.Now += .004;
                owner.Steps.Add(new("read", data.ToArray(), length, module == "steam" ? null : timeoutMilliseconds, null, null)); return data;
            }
            public void Dispose() { Assert.False(disposed); disposed = true; source.Closed = true; owner.Closes++; owner.Steps.Add(new("close", null, null, null, null, null)); }
            public int SendFeatureReport(ReadOnlySpan<byte> report) => throw new InvalidOperationException("No source feature write");
            public byte[] GetFeatureReport(byte id, int n) => throw new InvalidOperationException("No source feature read");
            public byte[]? GetReportDescriptor(int length = 4096) => throw new InvalidOperationException("No source descriptor read");
            public HidReportLengths? GetReportLengths() => throw new InvalidOperationException("No source caps query");
        }
    }
    private static readonly HashSet<string> IdentityFields = new(StringComparer.Ordinal) { "vendor_id", "product_id", "usage_page", "usage", "interface_number", "path", "serial_number", "manufacturer_string", "product_string" };
    private static JsonElement Identity(JsonElement entry) => JsonSerializer.SerializeToElement(entry.EnumerateObject().Where(p => IdentityFields.Contains(p.Name)).ToDictionary(p => p.Name, p => p.Value.Clone()));
    private static JsonElement Entry(int pid, byte[] path, int? iface = null, int? page = null, int? usage = null, string? product = null, string? serial = null, int? vid = null)
    {
        var e = new Dictionary<string, object?> { ["product_id"] = pid, ["path"] = EncodedBytes(path) }; if (iface is int i) e["interface_number"] = i; if (page is int p) e["usage_page"] = p; if (usage is int u) e["usage"] = u; if (product is not null) e["product_string"] = product; if (serial is not null) e["serial_number"] = serial; if (vid is int v) e["vendor_id"] = v; return JsonSerializer.SerializeToElement(e);
    }
    private static JsonElement Change(JsonElement entry, string name, object? value) { var fields = entry.EnumerateObject().ToDictionary(p => p.Name, p => p.Value.Clone()); fields[name] = JsonSerializer.SerializeToElement(value); return JsonSerializer.SerializeToElement(fields); }
    private static byte[] ClassicPath(int pid, int iface) => Encoding.ASCII.GetBytes($@"\\?\hid#vid_28de&pid_{pid:x4}&mi_{iface:x2}#7&8f0a1b2c&0&0000#{{4d1e55b2-f16f-11cf-88cb-001111000030}}");
    private static JsonElement ClassicEntry(int pid = 0x1304, int iface = 2, int page = 0xff00, int usage = 1) => Entry(pid, ClassicPath(pid, iface), iface, page, usage, "Steam Controller Puck", "3d78b3a8716f4e02");
    private static JsonElement RecoveryEntry(string instance, int pid = 0x1304, int iface = 2, int page = 0xff00, int usage = 1, int vid = 0x28de) => Entry(pid, Encoding.ASCII.GetBytes($@"\\?\hid#vid_{vid:x4}&pid_{pid:x4}&mi_{iface:x2}#{instance}&0000#{{4d1e55b2-f16f-11cf-88cb-001111000030}}"), iface, page, usage, serial: "duplicate-placeholder", vid: vid);
    private static byte[] SteamBattery(int charge, int level, int pad = 46) => new byte[] { 0x43, (byte)charge, (byte)level }.Concat(new byte[pad]).ToArray();
    private static byte[] SteamWireless(int state) => new byte[] { 0x79, (byte)state }.Concat(new byte[60]).ToArray();
    private static byte[] SteamState() => new byte[] { 0x42 }.Concat(new byte[63]).ToArray();
    private static byte[] ShieldBattery(int level = 73) { var r = new byte[65]; r[0] = 3; r[1] = 7; r[14] = (byte)level; return r; }
    private static JsonElement ShieldInfo(string serial = "one", string path = "vid&00020955_pid&7214") => Entry(0x7214, Encoding.ASCII.GetBytes(path + "#" + serial), serial: serial);
    private static string PathHex(JsonElement entry) => Convert.ToHexString(Bytes(entry.GetProperty("path")));
}
