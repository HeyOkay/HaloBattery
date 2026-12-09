using System.Text.Json;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers.Generic;
using HaloBattery.Core.Transport;

namespace HaloBattery.Tests.Golden;

// Python-shaped fakes for the source tests: entries are the tests' literal info dicts,
// replies their literal queues. Transcripts and expected values are never read here.
public static partial class SmallVendorReadersAdapters
{
    /// <summary>One transport event, in the shape both the recording and the fake produce.</summary>
    private sealed record WireStep(string Op, string? Data, int? Length, int? Arg, JsonElement? Result, string? Error);

    private static readonly string[] IdentityFields =
        ["vendor_id", "product_id", "usage_page", "usage", "interface_number", "path", "serial_number", "manufacturer_string", "product_string"];

    private sealed class SourceClock : IClock
    {
        public double Now = 1000;
        public double UnixSeconds => Now;
        public ValueTask DelayAsync(TimeSpan delay, CancellationToken token = default)
        { token.ThrowIfCancellationRequested(); Now += Math.Max(0, delay.TotalSeconds); return ValueTask.CompletedTask; }
    }

    /// <summary>A Python FakeHid: one shared device object behind hid.device(), as mock.patch(return_value=fake).</summary>
    private sealed class PyFake : IHidTransport, IGenericHidReportCaps, IStandardHidBatteryReader
    {
        public readonly SourceClock Clock = new();
        public readonly List<WireStep> Steps = [];
        public readonly List<JsonElement> Enumerations = [];
        public Dictionary<string, object?>[] Entries = [];
        // hidlist.enumerate replacement; null returns Entries unchanged (mock return_value).
        public Func<ushort, Dictionary<string, object?>[]>? Enumerator;
        public Queue<byte[]> Replies = new();
        public Queue<byte[]> Features = new();
        public byte[] Feature = [];
        public bool FeatureQueue;
        // test_bh_batch2/3 FakeHid.read: nothing before the first write.
        public bool ReadNeedsWrite;
        public bool Written;
        // FakeHid write_result / written: null = len(data); PythonNone = the fake returns None.
        public int? WriteResult;
        public bool WriteReturnsNone;
        public string? OpenError, ReadError;
        // A method the source test replaced with mock.Mock(side_effect=...): the exporter
        // traces FakeDevice methods only, so the call raises without a transcript event.
        public string? UntracedSendFeatureError;
        // Waizowl FakeReceiver: a write queues the next reply for its command byte.
        public Dictionary<byte, Queue<byte[]>>? ByCommand;
        public bool HidpAvailable = true;
        public Func<byte[], int, StandardBattery?>? HidpRead;
        public int Opens, FailedOpens, Closes;
        public bool HidDeviceMock;

        public HidReportLengths? Get(byte[] path)
        {
            var entry = Entries.FirstOrDefault(e => e.TryGetValue("path", out var p) && p is byte[] b && b.AsSpan().SequenceEqual(path));
            if (entry is null) return null;
            int? Length(string key) => entry.TryGetValue(key, out var value) && value is int n ? n : null;
            var input = Length("input_report_byte_length"); var output = Length("output_report_byte_length"); var feature = Length("feature_report_byte_length");
            if (input is null && output is null && feature is null) return null;
            return new(input ?? 0, output ?? 0, feature ?? 0);
        }

        public IReadOnlyList<HidDeviceInfo> Enumerate(ushort vendorId = 0, ushort productId = 0)
        {
            Assert.Equal(0, productId);
            var entries = Enumerator?.Invoke(vendorId) ?? Entries;
            // The exporter records every non-empty returned list of info dicts once per context.
            if (entries.Length > 0)
            {
                var projection = Identity(entries);
                if (!Enumerations.Any(e => GoldenGroups.Canonical(e) == GoldenGroups.Canonical(projection))) Enumerations.Add(projection);
            }
            // A real enumerate(vid) answers that vendor only; source dicts without vendor_id
            // carry the vendor the provider asked for (as CompxBatchOne does).
            return entries.Select(e => ToInfo(e, vendorId)).ToArray();
        }

        public JsonElement EnumerationContext() => JsonSerializer.SerializeToElement(Enumerations);

        public IHidDevice OpenPath(byte[] path)
        {
            Assert.False(HidDeviceMock, "The source test asserts hid.device() is never called.");
            Opens++;
            Steps.Add(new("open", Convert.ToHexString(path), null, null, null, OpenError));
            if (OpenError is not null) { FailedOpens++; throw new GoldenTransportException(OpenError); }
            return new Device(this);
        }

        public bool Available => HidpAvailable;
        public StandardBattery? Read(byte[] path, int vendorId = 0)
        {
            var reading = HidpRead?.Invoke(path, vendorId);
            // The exporter keeps a None reading only; a SimpleNamespace reading is not serializable.
            if (reading is not null) throw new InvalidOperationException("Only a None hidp.read result has a golden oracle.");
            Steps.Add(new("hidp_read", Convert.ToHexString(path), null, vendorId, JsonSerializer.SerializeToElement<object?>(null), null));
            return reading;
        }

        private JsonElement WriteResultJson(int length) => WriteReturnsNone ? JsonSerializer.SerializeToElement<object?>(null) : JsonSerializer.SerializeToElement(WriteResult ?? length);

        private sealed class Device(PyFake owner) : IHidDevice
        {
            private bool disposed;
            public int Write(ReadOnlySpan<byte> report)
            {
                ObjectDisposedException.ThrowIf(disposed, this);
                byte[] data = report.ToArray();
                owner.Written = true;
                if (owner.ByCommand is { } queues && data.Length > 1 && queues.TryGetValue(data[1], out var queue) && queue.TryDequeue(out var reply)) owner.Replies.Enqueue(reply);
                owner.Steps.Add(new("write", Convert.ToHexString(data), null, null, owner.WriteResultJson(data.Length), null));
                // Python None is not a byte count; at the int boundary it is a refused write (-1).
                return owner.WriteReturnsNone ? -1 : owner.WriteResult ?? data.Length;
            }
            public int SendFeatureReport(ReadOnlySpan<byte> report)
            {
                ObjectDisposedException.ThrowIf(disposed, this);
                if (owner.UntracedSendFeatureError is { } error) throw new GoldenTransportException(error);
                byte[] data = report.ToArray();
                owner.Steps.Add(new("send_feature_report", Convert.ToHexString(data), null, null, owner.WriteResultJson(data.Length), null));
                return owner.WriteReturnsNone ? -1 : owner.WriteResult ?? data.Length;
            }
            public byte[] GetFeatureReport(byte reportId, int length)
            {
                ObjectDisposedException.ThrowIf(disposed, this);
                byte[] value = owner.FeatureQueue ? owner.Features.TryDequeue(out var next) ? next : [] : owner.Feature;
                owner.Steps.Add(new("get_feature_report", Convert.ToHexString(value), length, reportId, null, null));
                return value.ToArray();
            }
            public byte[] Read(int length, int timeoutMilliseconds)
            {
                ObjectDisposedException.ThrowIf(disposed, this);
                // Python's deadline loops ran on the wall clock; a read takes its timeout here.
                owner.Clock.Now += Math.Max(timeoutMilliseconds, 1) / 1000.0;
                if (owner.ReadError is { } error)
                {
                    owner.Steps.Add(new("read", null, length, timeoutMilliseconds, null, error));
                    throw new GoldenTransportException(error);
                }
                byte[] frame = owner.ReadNeedsWrite && !owner.Written ? [] : owner.Replies.TryDequeue(out var reply) ? reply : [];
                owner.Steps.Add(new("read", Convert.ToHexString(frame), length, timeoutMilliseconds, null, null));
                return frame.ToArray();
            }
            public void SetNonBlocking(bool nonBlocking)
            {
                ObjectDisposedException.ThrowIf(disposed, this);
                owner.Steps.Add(new("set_nonblocking", null, null, null, JsonSerializer.SerializeToElement(nonBlocking), null));
            }
            public void Dispose()
            {
                if (disposed) return;
                disposed = true; owner.Closes++;
                owner.Steps.Add(new("close", null, null, null, null, null));
            }
            public byte[]? GetReportDescriptor(int maximumLength = 4096) => throw new InvalidOperationException("No source descriptor read.");
            public HidReportLengths? GetReportLengths() => throw new InvalidOperationException("Caps use the source info dicts.");
        }
    }

    private static Dictionary<string, object?> Entry(params (string Key, object? Value)[] fields) => fields.ToDictionary(f => f.Key, f => f.Value, StringComparer.Ordinal);
    private static Dictionary<string, object?> With(Dictionary<string, object?> entry, params (string Key, object? Value)[] changes)
    {
        var copy = new Dictionary<string, object?>(entry, StringComparer.Ordinal);
        foreach (var (key, value) in changes) copy[key] = value;
        return copy;
    }

    private static JsonElement Identity(IEnumerable<Dictionary<string, object?>> entries) => JsonSerializer.SerializeToElement(entries.Select(e =>
        IdentityFields.Where(e.ContainsKey).ToDictionary(key => key, key => e[key] is byte[] bytes ? EncodedBytes(bytes, "bytes") : e[key], StringComparer.Ordinal)).ToArray());

    private static JsonElement Python(Dictionary<string, object?> entry) =>
        JsonSerializer.SerializeToElement(entry.ToDictionary(field => field.Key, field => field.Value is byte[] bytes ? EncodedBytes(bytes, "bytes") : field.Value, StringComparer.Ordinal));

    private static HidDeviceInfo ToInfo(Dictionary<string, object?> entry, ushort vendorId)
    {
        var info = VendorWaveOneAdapters.Info(Python(entry));
        return entry.ContainsKey("vendor_id") ? info : info with { VendorId = vendorId };
    }

    private static string RecordedKey(GoldenObservation r)
    {
        var steps = new List<WireStep>();
        foreach (var s in r.Record.GetProperty("transport").EnumerateArray())
        {
            var arguments = s.GetProperty("arguments");
            Assert.Empty(arguments.GetProperty("unsupported").EnumerateArray());
            var values = arguments.GetProperty("values");
            string op = s.GetProperty("operation").GetString()!;
            string? error = s.TryGetProperty("raises", out var raised) ? raised.GetString() : null;
            JsonElement? result = error is null ? s.GetProperty("result").Clone() : null;
            JsonElement Arg(params string[] names)
            {
                foreach (var name in names) if (values.TryGetProperty(name, out var value)) return value;
                throw new InvalidDataException(op + " lacks " + string.Join("/", names));
            }
            steps.Add(op switch
            {
                "read" when values.TryGetProperty("vendor_id", out var vid) => new("hidp_read", Hex(Arg("path")), null, vid.GetInt32(), result, error),
                "open_path" => new("open", Hex(Arg("path")), null, null, null, error),
                "write" or "send_feature_report" => new(op, Hex(Arg("data")), null, null, result, error),
                "read" => new("read", result is { } read ? Hex(read) : null, Arg("size", "length", "n").GetInt32(), Arg("timeout", "timeout_ms").GetInt32(), null, error),
                "get_feature_report" => new(op, result is { } feature ? Hex(feature) : null, Arg("length").GetInt32(), Arg("report_id").GetInt32(), null, error),
                "set_nonblocking" => new(op, null, null, null, Arg("flag", "value").Clone(), error),
                "close" => new("close", null, null, null, null, error),
                _ => throw new InvalidDataException("Unsourced transcript operation " + op)
            });
        }
        return PollKey(steps, r.Expected.GetProperty("return"), r.Record.GetProperty("enumeration"));
    }

    private static string PollKey(IEnumerable<WireStep> steps, JsonElement statuses, JsonElement enumerations) =>
        GoldenGroups.Canonical(enumerations) + "|" + GoldenGroups.Canonical(JsonSerializer.SerializeToElement(steps)) + "|" + GoldenGroups.Canonical(statuses);

    private static string Hex(JsonElement value) => value.ValueKind == JsonValueKind.Null ? "None" : Convert.ToHexString(Bytes(value));
}
