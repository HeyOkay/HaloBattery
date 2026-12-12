using System.Text;
using System.Text.Json;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers.Generic;
using HaloBattery.Core.Transport;

namespace HaloBattery.Tests.Golden;

public static partial class AudioTransportDialectsAdapters
{
    private sealed record WireStep(string Operation, byte[]? Data, int? Length, int? Timeout, object? Result, string? Error);
    private sealed class SourceClock : IClock
    {
        public double Now;
        public bool AdvanceSleeps;
        public Action<double>? DelayObserved;
        public readonly List<double> Sleeps = [];
        public double UnixSeconds => Now;
        public void Advance(int milliseconds) => Now = Math.Round(Now + milliseconds / 1000d, 6, MidpointRounding.ToEven);
        public ValueTask DelayAsync(TimeSpan delay, CancellationToken token = default)
        { token.ThrowIfCancellationRequested(); Sleeps.Add(delay.TotalSeconds); DelayObserved?.Invoke(delay.TotalSeconds); if (AdvanceSleeps) Now += delay.TotalSeconds; return ValueTask.CompletedTask; }
    }
    private sealed class Fixture(string module) : IHidTransport, IGenericHidReportCaps
    {
        public readonly SourceClock Clock = new();
        public JsonElement[] Entries = [];
        public readonly List<WireStep> Steps = [];
        public readonly List<JsonElement[]> Enumerations = [];
        public readonly List<byte[]> OpenedPaths = [];
        public Dictionary<string, byte[][]> Answers = new(StringComparer.Ordinal);
        public HidReportLengths? Caps = new(64, 64, 0);
        public JsonElement? SentOverride;
        public bool Drain, ReadError, OpenError, WriteError;
        public int Opens, Closes, MetadataCalls;
        public bool PlanAcks = true;
        public int PlanLevel = 7, PlanCount = 11, PlanCharging;
        public IReadOnlyList<HidDeviceInfo> Enumerate(ushort vendorId = 0, ushort productId = 0)
        {
            Assert.Equal(0, productId); Assert.Equal(module == "plantronics" ? 0x047f : module == "skullcandy" ? 0x34f0 : 0x054c, vendorId);
            if (Entries.Length > 0) Enumerations.Add(Entries.Select(Identity).ToArray());
            return Entries.Select(RawInfo).ToArray();
        }
        public HidReportLengths? Get(byte[] path) { Assert.Equal("sony_h9ii", module); MetadataCalls++; Assert.Contains(OpenedPaths, p => p.AsSpan().SequenceEqual(path)); return Caps; }
        public IHidDevice OpenPath(byte[] path)
        {
            Steps.Add(new("open", path.ToArray(), null, null, null, OpenError ? "OSError" : null));
            if (OpenError) throw new GoldenTransportException("OSError");
            Assert.Contains(Entries, e => Bytes(e.GetProperty("path")).AsSpan().SequenceEqual(path)); Opens++; OpenedPaths.Add(path.ToArray()); return new Device(this, module, path);
        }
        private sealed class Device(Fixture owner, string module, byte[] path) : IHidDevice
        {
            private bool written, disposed;
            private readonly Queue<byte[]> replies = new(owner.Answers.GetValueOrDefault(Convert.ToHexString(path)) ?? []);
            public int Write(ReadOnlySpan<byte> report)
            {
                ObjectDisposedException.ThrowIf(disposed, this); byte[] data = report.ToArray();
                if (owner.WriteError) { owner.Steps.Add(new("write", data, null, null, null, "OSError")); throw new GoldenTransportException("OSError"); }
                object rawResult; int nativeResult;
                if (module == "sony_h9ii")
                {
                    Assert.Equal(H9Query, data); var raw = owner.SentOverride ?? JsonSerializer.SerializeToElement(owner.Caps?.Output ?? 64); rawResult = raw;
                    // IHidDevice has an int native result. Python fixture-only
                    // null/bool/string/float results are unavailable failures.
                    // Log literal source values independently for assertion,
                    // never derive a response or execution choice from oracle.
                    nativeResult = raw.ValueKind == JsonValueKind.Number && raw.TryGetInt32(out int n) ? n : -1;
                }
                else
                {
                    nativeResult = data.Length; rawResult = nativeResult;
                    if (module == "sony_inzone") Assert.Equal(H5Query, data);
                    else
                    {
                        if (data.AsSpan().SequenceEqual(new byte[] { 6, 1 })) { owner.Steps.Add(new("write", data, null, null, rawResult, null)); written = true; return nativeResult; }
                        Assert.Equal(64, data.Length); Assert.Equal(new byte[] { 7, 1, 1, 0x10 }, data[..4]); Assert.All(data[11..], b => Assert.Equal(0, b));
                        int op = data[8], address = data[5], group = data[9], item = data[10];
                        if (op == 1)
                        {
                            Assert.Equal(7, data[4]); Assert.Equal(1, group); Assert.Equal(2, item); Assert.Contains(address, new[] { 0, 0x20 });
                            if (owner.PlanAcks) { replies.Enqueue(new byte[] { 7, 2, 0, 1, 0x10, 0 }.Concat(new byte[58]).ToArray()); replies.Enqueue(PlanReply(8, 1, 2, address == 0 ? 0 : 2)); }
                        }
                        else { Assert.Equal(2, op); Assert.Equal(6, data[4]); Assert.Equal(0x20, address); Assert.Equal(0xa, group); Assert.Equal(0x1a, item); replies.Enqueue(PlanReply(3, 0xa, 0x1a, 2, owner.PlanLevel, owner.PlanCount, owner.PlanCharging, 0, 200, 1)); }
                    }
                }
                written = true; owner.Steps.Add(new("write", data, null, null, rawResult, null)); return nativeResult;
            }
            public byte[] Read(int length, int timeoutMilliseconds)
            {
                ObjectDisposedException.ThrowIf(disposed, this); Assert.Equal(64, length);
                if (module == "sony_h9ii") Assert.InRange(timeoutMilliseconds, 1, 25); else Assert.Equal(module == "plantronics" ? 1000 : 250, timeoutMilliseconds);
                if (owner.ReadError) { owner.Steps.Add(new("read", null, length, timeoutMilliseconds, null, "OSError")); throw new GoldenTransportException("OSError"); }
                byte[] r;
                if (module == "sony_h9ii" && !written) { owner.Clock.Advance(timeoutMilliseconds); r = owner.Drain ? H9Status() : []; }
                else if (replies.TryDequeue(out var value)) r = value;
                else { if (module == "sony_h9ii") owner.Clock.Advance(timeoutMilliseconds); r = []; }
                owner.Steps.Add(new("read", r.ToArray(), length, timeoutMilliseconds, null, null)); return r.ToArray();
            }
            public void Dispose() { Assert.False(disposed); disposed = true; owner.Closes++; owner.Steps.Add(new("close", null, null, null, null, null)); }
            public int SendFeatureReport(ReadOnlySpan<byte> report) => throw new InvalidOperationException("No source feature write");
            public byte[] GetFeatureReport(byte id, int length) => throw new InvalidOperationException("No source feature read");
            public void SetNonBlocking(bool value) => throw new InvalidOperationException("No source mode operation");
            public byte[]? GetReportDescriptor(int length = 4096) => throw new InvalidOperationException("No source descriptor call");
            public HidReportLengths? GetReportLengths() => throw new InvalidOperationException("Use supplied readonly source caps");
        }
    }
    private static readonly HashSet<string> IdentityFields = new(StringComparer.Ordinal) { "vendor_id", "product_id", "usage_page", "usage", "interface_number", "path", "serial_number", "manufacturer_string", "product_string" };
    private static JsonElement Identity(JsonElement entry) => Json("{" + string.Join(",", entry.EnumerateObject().Where(p => IdentityFields.Contains(p.Name)).Select(p => JsonSerializer.Serialize(p.Name) + ":" + p.Value.GetRawText())) + "}");
    private static HidDeviceInfo RawInfo(JsonElement value)
    {
        int Number(string name, int unavailable = 0) => value.TryGetProperty(name, out var item) && item.ValueKind == JsonValueKind.Number && item.TryGetInt32(out int n) ? n : unavailable;
        string? Text(string name) => value.TryGetProperty(name, out var item) && item.ValueKind == JsonValueKind.String ? item.GetString() : null;
        return new(Bytes(value.GetProperty("path")), (ushort)Number("vendor_id"), (ushort)Number("product_id"), Text("serial_number"), 0, null, Text("product_string"), (ushort)Number("usage_page"), (ushort)Number("usage"), Number("interface_number", -1));
    }
    private static JsonElement Entry(int pid, object? path, int page, int usage, int? iface = null, string? product = null, string? serial = null, int? vid = null)
    {
        var e = new Dictionary<string, object?> { ["product_id"] = pid, ["path"] = path, ["usage_page"] = page, ["usage"] = usage };
        if (iface is int i) e["interface_number"] = i; if (product is not null) e["product_string"] = product; if (serial is not null) e["serial_number"] = serial; if (vid is int v) e["vendor_id"] = v; return JsonSerializer.SerializeToElement(e);
    }
    private static JsonElement H9Entry(string path = "receiver") => Entry(0x0fa8, EncodedBytes(Encoding.UTF8.GetBytes(path)), 0xff04, 1, 5, serial: "same", vid: 0x054c);
    private static JsonElement Change(JsonElement entry, string field, JsonElement value) => Json("{" + string.Join(",", entry.EnumerateObject().Select(p => JsonSerializer.Serialize(p.Name) + ":" + (p.Name == field ? value : p.Value).GetRawText())) + "}");
    private static JsonElement EnumerationSnapshot(Fixture f) => Json("[" + string.Join(",", f.Enumerations.Select(rows => "[" + string.Join(",", rows.Select(e => e.GetRawText())) + "]")) + "]");
    private static JsonElement Json(string source) { using var document = JsonDocument.Parse(source); return document.RootElement.Clone(); }
    private static readonly byte[] H9Query = Convert.FromHexString("020C0100FC0896C34106010100A2").Concat(new byte[50]).ToArray();
    private static readonly byte[] H5Query = Convert.FromHexString("020C0100FC0896C34104010201A2").Concat(new byte[50]).ToArray();
    private static byte[] H9Status(int level = 60, int charge = 0)
    { var r = Convert.FromHexString("02000000000096C3410600000000003C").Concat(new byte[48]).ToArray(); r[14] = (byte)charge; r[15] = (byte)level; return r; }
    private static byte[] H5Reply(int level = 50, int status = 0, int tid = 0x0102)
    { var f = Convert.FromHexString("04FF0B0096C31404").Concat(new byte[] { 0x10, (byte)tid, (byte)(tid >> 8), (byte)status, (byte)level, 0 }).ToArray(); f[13] = (byte)(f[4..13].Sum(b => b) & 255); return new byte[] { 2, 14 }.Concat(f).Concat(new byte[48]).ToArray(); }
    private static byte[] PlanReply(int op, int group, int item, int address, params int[] payload)
    { var r = new byte[64]; new byte[] { 7, 1, 1, 0x10, 0xb, (byte)address, 0, 0, (byte)op, (byte)group, (byte)item }.CopyTo(r, 0); for (int i = 0; i < payload.Length; i++) r[11 + i] = (byte)payload[i]; return r; }
}
