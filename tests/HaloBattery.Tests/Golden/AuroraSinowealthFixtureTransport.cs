using System.Text.Json;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers.Generic;
using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Core.Transport;

namespace HaloBattery.Tests.Golden;

public static partial class AuroraSinowealthAdapters
{
    private sealed record WireStep(string Operation, string? Data, int? Length, int? Timeout, object? Result, string? Error);
    private sealed record Snapshot(IReadOnlyList<WireStep> Steps, JsonElement Outcome, JsonElement Enumerations, string Tag = "");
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
            owner.MetadataCalls++;
            if (owner.Module == "glorious" && owner.CapturePick)
            {
                var entry = Assert.Single(owner.Entries, e => Bytes(e.GetProperty("path")).AsSpan().SequenceEqual(path)); int pid = entry.GetProperty("product_id").GetInt32();
                // The frozen exporter records the source pick(infos) helper's
                // argument as an enumeration snapshot. The C# metadata lookup
                // does NOT perform another HID enumeration.
                if (owner.PickCaptured.Add(pid))
                {
                    var rows = owner.Entries.Where(e => e.GetProperty("product_id").GetInt32() == pid).ToArray();
                    if (!owner.Enumerations.Any(prior => JsonElement.DeepEquals(JsonSerializer.SerializeToElement(prior), JsonSerializer.SerializeToElement(rows)))) owner.Enumerations.Add(rows);
                    // glorious.py poll: `wired` (the model's cable ids) is the next returned list
                    if (GloriousProvider.Models.TryGetValue((ushort)pid, out var model))
                        AddDistinct(owner.Enumerations, owner.Entries.Where(e => model.Wired.ContainsKey((ushort)e.GetProperty("product_id").GetInt32())).ToArray());
                }
            }
            else if (owner.Module is "io_aurora" or "lamzu_sw") Assert.Contains(owner.OpenedPaths, p => p.AsSpan().SequenceEqual(path));
            return owner.Caps;
        }
    }
    private sealed class Fixture(string module) : IHidTransport
    {
        public string Module => module;
        public SourceCaps Metadata => new(this);
        public readonly SourceClock Clock = new();
        public JsonElement[] Entries = [];
        public readonly List<WireStep> Steps = [];
        public readonly List<JsonElement[]> Enumerations = [];
        public readonly List<byte[]> OpenedPaths = [];
        public readonly HashSet<int> PickCaptured = [];
        public bool CapturePick = true, CapsEnabled, FreshRepliesPerOpen;
        public HidReportLengths? Caps = new(17, 17, 17);
        public JsonElement? SentOverride;
        public string? Fail, RefusePath;
        public Queue<JsonElement> Replies = new();
        public Dictionary<string, Queue<JsonElement>> Before = new(StringComparer.Ordinal), After = new(StringComparer.Ordinal);
        public JsonElement Feature = Json("[]");
        public int Opens, Closes, MetadataCalls;
        public IReadOnlyList<HidDeviceInfo> Enumerate(ushort vendorId = 0, ushort productId = 0)
        {
            Assert.Equal(0, productId); Assert.Equal(module == "lamzu" ? 0x373e : module == "lamzu_sw" ? 0x37b0 : module == "io_aurora" ? 0x3554 : 0x258a, vendorId);
            if (Entries.Length > 0) Enumerations.Add(Entries.ToArray()); return Entries.Select(RawInfo).ToArray();
        }
        public IHidDevice OpenPath(byte[] path)
        {
            Steps.Add(new("open", Convert.ToHexString(path), null, null, null, Fail == "open" ? "OSError" : null));
            if (Fail == "open") throw new GoldenTransportException("OSError");
            Assert.Contains(Entries, e => Bytes(e.GetProperty("path")).AsSpan().SequenceEqual(path));
            Opens++; OpenedPaths.Add(path.ToArray()); return new Device(this, path);
        }
        private sealed class Device(Fixture owner, byte[] path) : IHidDevice
        {
            private bool written, disposed;
            private readonly Queue<JsonElement>? local = owner.FreshRepliesPerOpen ? new(owner.Replies) : null;
            private string PathKey => Convert.ToHexString(path);
            private void Check() => ObjectDisposedException.ThrowIf(disposed, this);
            public int Write(ReadOnlySpan<byte> report)
            {
                Check(); Assert.Equal("io_aurora", owner.Module); Assert.Equal(IoQuery, report.ToArray());
                if (owner.Fail == "write") { owner.Steps.Add(new("write", Convert.ToHexString(report), null, null, null, "OSError")); throw new GoldenTransportException("OSError"); }
                written = true; var raw = owner.SentOverride ?? Json("17"); owner.Steps.Add(new("write", Convert.ToHexString(report), null, null, raw, null));
                return raw.ValueKind == JsonValueKind.Number && raw.TryGetInt32(out int n) ? n : -1;
            }
            public int SendFeatureReport(ReadOnlySpan<byte> report)
            {
                Check(); Assert.Equal(AuroraQuery, report.ToArray());
                bool refused = owner.Fail == "send" || (owner.RefusePath is not null && System.Text.Encoding.UTF8.GetString(path) == owner.RefusePath);
                if (refused) { owner.Steps.Add(new("feature", Convert.ToHexString(report), null, null, null, "OSError")); throw new GoldenTransportException("OSError"); }
                var raw = owner.SentOverride ?? Json("65"); owner.Steps.Add(new("feature", Convert.ToHexString(report), null, null, raw, null));
                return raw.ValueKind == JsonValueKind.Number && raw.TryGetInt32(out int n) ? n : -1;
            }
            public byte[] Read(int length, int timeoutMilliseconds)
            {
                Check(); Assert.Equal("io_aurora", owner.Module); Assert.Equal(17, length); Assert.Equal(written ? 250 : 30, timeoutMilliseconds);
                if (owner.Fail == "read") { owner.Steps.Add(new("read", null, length, timeoutMilliseconds, null, "OSError")); throw new GoldenTransportException("OSError"); }
                var queues = written ? owner.After : owner.Before; JsonElement r = queues.TryGetValue(PathKey, out var q) && q.TryDequeue(out var value) ? value : Json("[]");
                owner.Steps.Add(new("read", DataKey(r), length, timeoutMilliseconds, null, null));
                byte[] bytes = Bytes(r);
                if (r.ValueKind == JsonValueKind.Array && r.GetArrayLength() > 0 && bytes.Length == 0)
                {
                    // A truthy nonbyte list cannot cross IHidDevice. Keep it
                    // nonempty but guaranteed invalid (FF is not report8), so
                    // production rejects it and performs ALL source retries.
                    // Float formatting in source hexdump raises TypeError before
                    // parsing/retry. Recreate that source-input error boundary
                    // AFTER recording the successful raw source read.
                    if (r.EnumerateArray().Any(v => v.ValueKind == JsonValueKind.Number && !v.TryGetInt32(out _))) throw new GoldenTransportException("TypeError");
                    return [0xff];
                }
                return bytes;
            }
            public byte[] GetFeatureReport(byte id, int length)
            {
                Check(); Assert.Equal(owner.Module == "io_aurora" ? 8 : 0, id);
                Assert.Equal(owner.Module == "io_aurora" ? (owner.CapsEnabled ? owner.Caps!.Feature : 17) : 65, length);
                if (owner.Fail == "get") { owner.Steps.Add(new("get-feature", null, length, id, null, "OSError")); throw new GoldenTransportException("OSError"); }
                JsonElement r = owner.Module == "io_aurora" ? owner.Feature : (local ?? owner.Replies).TryDequeue(out var value) ? value : Json("[]");
                owner.Steps.Add(new("get-feature", DataKey(r), length, id, null, null)); return Bytes(r);
            }
            public void Dispose() { Assert.False(disposed); disposed = true; owner.Closes++; owner.Steps.Add(new("close", null, null, null, null, null)); }
            public HidReportLengths? GetReportLengths() { Check(); owner.MetadataCalls++; return owner.CapsEnabled ? owner.Caps : null; }
            public byte[]? GetReportDescriptor(int maximumLength = 4096) => throw new InvalidOperationException("No source descriptor call");
            public void SetNonBlocking(bool value) => throw new InvalidOperationException("No source mode operation");
        }
        public void SetAfter(string path, params JsonElement[] packets) => After[Convert.ToHexString(System.Text.Encoding.UTF8.GetBytes(path))] = new(packets);
        public void SetBefore(string path, params JsonElement[] packets) => Before[Convert.ToHexString(System.Text.Encoding.UTF8.GetBytes(path))] = new(packets);
        public void ResetTrace() { Steps.Clear(); Enumerations.Clear(); OpenedPaths.Clear(); PickCaptured.Clear(); Clock.Sleeps.Clear(); MetadataCalls = 0; }
    }
    private static JsonElement EnumerationSnapshot(Fixture f) => JsonSerializer.SerializeToElement(f.Enumerations);
    private static async Task<Snapshot> Poll(Fixture f, IDeviceProvider provider)
    {
        f.ResetTrace(); var result = await provider.PollAsync(); Assert.Equal(f.Opens, f.Closes);
        if (f.Module == "io_aurora") ObserveIoControls(f, result);
        return new(f.Steps.ToArray(), JsonSerializer.SerializeToElement(new Dictionary<string, object?> { ["return"] = result.Select(VendorWaveOneAdapters.Status).ToArray() }), EnumerationSnapshot(f));
    }
    // io_aurora.py candidate(): its `control` list comprehension is a returned list of HID
    // dicts, which the exporter records (deduplicated). poll() asks for the cable first and
    // for the receiver only when the cable gave no reading.
    private static JsonElement[] IoControl(JsonElement[] entries, ushort? pid) =>
        entries.Where(e => RawInfo(e) is var d && IoAuroraProvider.IsAurora(d, pid) && d.Path.Length != 0 && d.InterfaceNumber == 1 && d.UsagePage == 0xff02 && d.Usage == 2).ToArray();
    private static void AddDistinct(List<JsonElement[]> enumerations, JsonElement[] rows)
    {
        if (rows.Length != 0 && !enumerations.Any(prior => JsonElement.DeepEquals(JsonSerializer.SerializeToElement(prior), JsonSerializer.SerializeToElement(rows)))) enumerations.Add(rows);
    }
    private static void ObserveIoControls(Fixture f, IReadOnlyList<DeviceStatus> result)
    {
        if (!f.Entries.Any(e => IoAuroraProvider.IsAurora(RawInfo(e)))) return;
        var cable = IoControl(f.Entries, IoAuroraProvider.WiredProductId); AddDistinct(f.Enumerations, cable);
        bool cableRead = cable.Length == 1 && result is [{ Online: true }] && f.OpenedPaths.Count > 0 && f.OpenedPaths[^1].AsSpan().SequenceEqual(Bytes(cable[0].GetProperty("path")));
        if (!cableRead) AddDistinct(f.Enumerations, IoControl(f.Entries, IoAuroraProvider.ProductId));
    }
    private static readonly byte[] AuroraQuery = Convert.FromHexString("00000002020083").Concat(new byte[58]).ToArray();
    private static readonly byte[] IoQuery = Convert.FromHexString("0804000000000000000000000000000049");
    private static byte[] GloriousReply(int level = 75, int charging = 0, int status = 0xa1)
    { var r = new byte[65]; r[1] = (byte)status; r[6] = 0x83; r[7] = (byte)charging; r[8] = (byte)level; return r; }
    private static byte[] IoReply(int level = 42, int power = 0)
    { var r = new byte[17]; r[0] = 8; r[1] = 4; r[6] = (byte)level; r[7] = (byte)power; r[16] = (byte)((0x55 - r.Sum(b => b)) & 255); return r; }
}
