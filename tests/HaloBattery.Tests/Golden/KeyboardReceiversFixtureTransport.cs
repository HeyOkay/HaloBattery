using System.Text;
using System.Text.Json;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers.Generic;
using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Core.Transport;

namespace HaloBattery.Tests.Golden;

public static partial class KeyboardReceiversAdapters
{
    private sealed record WireStep(string Operation, byte[]? Data, int? Length, int? Timeout, int? Result, string? Error);
    private sealed class SourceClock : IClock
    {
        public double Now = 1000;
        public bool Tick = false;
        public double UnixSeconds => Now;
        public double Monotonic() { if (Tick) Now += .1; return Now; }
        public ValueTask DelayAsync(TimeSpan delay, CancellationToken token = default) { token.ThrowIfCancellationRequested(); return ValueTask.CompletedTask; }
    }
    private sealed class Activity : IKeyboardActivityGate
    {
        public bool Started = true, IsActive = true;
        public event Action? Wake { add { } remove { } }
        public List<byte[]> Paths = [];
        public List<double> Holds = [];
        public void Configure(IEnumerable<byte[]> paths) => Paths = paths.Select(p => p.ToArray()).ToList();
        public bool Start(CancellationToken token = default) { token.ThrowIfCancellationRequested(); return Started; }
        public bool Active() => IsActive;
        public void Hold(double seconds) => Holds.Add(seconds);
        public void Close() { }
        public void Dispose() { }
    }
    private sealed class Listener : IKeyboardActivityListener
    {
        public bool Start(Action<int, string> observe, CancellationToken token = default) { token.ThrowIfCancellationRequested(); return true; }
        public void Close() { }
        public void Dispose() { }
    }
    private sealed class Fixture(string module) : IHidTransport, IGenericHidReportCaps
    {
        public string Module { get; } = module;
        public readonly SourceClock Clock = new();
        public readonly List<WireStep> Steps = [];
        public readonly List<Dictionary<string, object?>[]> Enumerations = [];
        public readonly List<Helper> Helpers = [];
        public Dictionary<string, object?>[] Entries = [];
        public Queue<byte[]> Replies = new();
        public Dictionary<string, int?> AulaLevels = new(StringComparer.Ordinal);
        public bool HiddenNegativeWrite = false, Silent = false, MockWire = false, MissingNative = false;
        public string? Error = null;
        public int Level = 59, Charge = 0;
        public byte[][] Noise = [];
        public int Opens, FailedOpens, Closes, Writes;
        private (HidDeviceInfo Info, Dictionary<string, object?> Row)[] nativeRows = [];
        public HidReportLengths? Get(byte[] path) { Assert.Equal("aula_f108", Module); return new(33, 33, 0); }
        private void ObserveIdentityReturn(Dictionary<string, object?>[] rows)
        {
            if (rows.Length > 0 && !Enumerations.Any(old => Canonical(JsonSerializer.SerializeToElement(old)) == Canonical(JsonSerializer.SerializeToElement(rows)))) Enumerations.Add(rows);
        }
        public IReadOnlyList<HidDeviceInfo> Enumerate(ushort vendorId = 0, ushort productId = 0)
        {
            Assert.Equal(0, productId); Assert.Equal(Module == "aula_f108" ? 0x05ac : Module == "attackshark_x66" ? 0x0c45 : 0x320f, vendorId);
            if (MissingNative) throw new DllNotFoundException("Source missing hid module");
            ObserveIdentityReturn(Entries);
            nativeRows = Entries.Select(e => { var info = VendorWaveOneAdapters.Info(JsonSerializer.SerializeToElement(e)); if (!e.ContainsKey("vendor_id")) info = info with { VendorId = vendorId }; return (Info: info, Row: e); }).ToArray();
            return nativeRows.Select(e => e.Info).ToArray();
        }
        public void Found(ushort pid, IReadOnlyList<string> products, ushort page, ushort usage, IReadOnlyList<HidDeviceInfo> selected)
        {
            var rows = selected.Select(info => Assert.Single(nativeRows, r => ReferenceEquals(r.Info, info)).Row).ToArray();
            object product = page == 0xff1c && pid == 0x5088 ? new Dictionary<string, string> { [AtkProduct] = "ATK V75X", [VgnProduct] = "VGN N75 PRO" } : Assert.Single(products);
            var inputs = JsonSerializer.SerializeToElement(new Dictionary<string, object?> { ["pid"] = (int)pid, ["product"] = product, ["usage"] = Tuple((int)page, (int)usage) });
            Helpers.Add(new("AtkKeyboardProvider.poll.<locals>.found", inputs, JsonSerializer.SerializeToElement(rows), JsonSerializer.SerializeToElement(rows.Length == 0 ? Array.Empty<Dictionary<string, object?>[]>() : new[] { rows })));
            // Generic exporter captures list-of-HID-dictionaries returns both in
            // helper context and its parent poll, not merely native enumeration.
            ObserveIdentityReturn(rows);
        }
        public void CaptureX66Pick()
        {
            var selected = AttackSharkX66Provider.Pick(nativeRows.Select(p => p.Info).ToArray());
            ObserveIdentityReturn(selected.Select(info => Assert.Single(nativeRows, r => ReferenceEquals(r.Info, info)).Row).ToArray());
        }
        public IHidDevice OpenPath(byte[] path)
        {
            string key = Encoding.UTF8.GetString(path);
            Assert.Contains(Entries, e => Bytes(JsonSerializer.SerializeToElement(e["path"])).AsSpan().SequenceEqual(path));
            Opens++; Steps.Add(new("open", path.ToArray(), null, null, null, Error == "open" ? "OSError" : null));
            if (Error == "open") { FailedOpens++; throw new GoldenTransportException("OSError"); }
            return new Device(this, key);
        }
        private sealed class Device(Fixture owner, string path) : IHidDevice
        {
            private bool disposed;
            public int Write(ReadOnlySpan<byte> report)
            {
                ObjectDisposedException.ThrowIf(disposed, this); byte[] packet = report.ToArray(); owner.Writes++;
                if (owner.Module == "atk_keyboard")
                {
                    Assert.Equal(32, packet.Length); Assert.Equal(4, packet[0]); Assert.Equal(0x1a, packet[3]); Assert.NotEqual(0, packet[1] | (packet[2] << 8)); Assert.All(packet[4..], b => Assert.Equal(0, b));
                    if (owner.Error != "write")
                    {
                        foreach (var noise in owner.Noise) owner.Replies.Enqueue(noise.ToArray());
                        if (!owner.Silent) { var response = AtkReply(owner.Level, owner.Charge); response[1] = packet[1]; response[2] = packet[2]; owner.Replies.Enqueue(response); }
                    }
                }
                else
                {
                    Assert.Equal(33, packet.Length); Assert.Equal(new byte[] { 0, 0x20, 1 }, packet[..3]); Assert.All(packet[3..32], b => Assert.Equal(0, b)); Assert.Equal(0x21, packet[32]);
                    if (owner.Module == "aula_f108" && owner.AulaLevels.TryGetValue(path, out var level) && level is int value) owner.Replies.Enqueue(SonixReply(value));
                }
                // X66 source lambda replaces named write(), omitted by exporter.
                if (owner.HiddenNegativeWrite) return -1;
                int sent = owner.Module == "atk_keyboard" && !owner.MockWire ? 64 : packet.Length;
                owner.Steps.Add(new("write", packet, null, null, owner.Error == "write" ? null : sent, owner.Error == "write" ? "OSError" : null));
                if (owner.Error == "write") throw new GoldenTransportException("OSError"); return sent;
            }
            public byte[] Read(int length, int timeoutMilliseconds)
            {
                ObjectDisposedException.ThrowIf(disposed, this); Assert.Equal(owner.Module == "atk_keyboard" ? 64 : 33, length); Assert.Equal(owner.Module == "atk_keyboard" ? 100 : owner.Module == "aula_f108" ? 150 : 300, timeoutMilliseconds);
                var result = owner.Replies.TryDequeue(out var reply) ? reply : []; bool error = owner.Error == "read";
                owner.Steps.Add(new("read", error ? null : result.ToArray(), length, timeoutMilliseconds, null, error ? "OSError" : null)); if (error) throw new GoldenTransportException("OSError"); return result.ToArray();
            }
            public void Dispose() { Assert.False(disposed); disposed = true; owner.Closes++; owner.Steps.Add(new("close", null, null, null, null, null)); }
            public HidReportLengths? GetReportLengths() => new(33, 33, 0);
            public int SendFeatureReport(ReadOnlySpan<byte> report) => throw new InvalidOperationException("Output only");
            public byte[] GetFeatureReport(byte reportId, int length) => throw new InvalidOperationException("No feature reads");
            public void SetNonBlocking(bool nonBlocking) => throw new InvalidOperationException("No source mode operation");
            public byte[]? GetReportDescriptor(int maximumLength = 4096) => throw new InvalidOperationException("No source descriptor read");
        }
    }
    private const string AtkProduct = "ATK V75X 2.4G Dongle", VgnProduct = "VGN N75 PRO 2.4G Dongle";
    private static Dictionary<string, object?> AtkEntry(int pid = 0x5088, object? product = null, int page = 0xff1c, int usage = 0x92, string path = "v75x-config", int vid = 0x320f, bool pending = false, bool nullProduct = false)
    {
        var r = new Dictionary<string, object?> { ["vendor_id"] = vid, ["product_id"] = pid, ["product_string"] = nullProduct ? null : product ?? (pending ? VgnProduct : AtkProduct), ["usage_page"] = page, ["usage"] = usage, ["path"] = EncodedBytes(Encoding.UTF8.GetBytes(path)) }; if (pending) r["interface_number"] = 1; return r;
    }
    private static Dictionary<string, object?> AulaEntry(string path = "f108", bool serial = false) { var r = new Dictionary<string, object?> { ["vendor_id"] = 0x05ac, ["product_id"] = 0x024f, ["interface_number"] = 3, ["usage_page"] = 0xff60, ["usage"] = 0x61, ["product_string"] = "F108Pro Dongle", ["path"] = EncodedBytes(Encoding.UTF8.GetBytes(path)) }; if (serial) r["serial_number"] = ""; return r; }
    private static Dictionary<string, object?> X66Entry(string product = "X66 2.4G") => new() { ["path"] = EncodedBytes("ff60"u8.ToArray()), ["interface_number"] = 3, ["usage_page"] = 0xff60, ["usage"] = 0x61, ["product_id"] = 0xfefe, ["product_string"] = product };
    private static byte[] SonixReply(int level) { var r = new byte[33]; r[1] = 0x20; r[2] = 1; r[4] = checked((byte)level); r[32] = (byte)(r[..32].Sum(b => b) & 255); return r; }
    private static byte[] X66Reply(int level = 64) { var r = new byte[33]; r[0] = 0x20; r[1] = 1; r[3] = checked((byte)level); r[32] = (byte)(r[..32].Sum(b => b) & 255); return r; }
    private static byte[] AtkReply(int level = 59, int state = 0) { var r = new byte[64]; r[0] = 4; r[1] = 1; r[2] = 0x6a; r[3] = 0x1a; r[8] = checked((byte)level); r[9] = checked((byte)state); return r; }
}
