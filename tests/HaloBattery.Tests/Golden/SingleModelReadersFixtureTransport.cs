using System.Text.Json;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers.Generic;
using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Core.Transport;

namespace HaloBattery.Tests.Golden;

public static partial class SingleModelReadersAdapters
{
    /// <summary>The patched Python clock. Step is what each monotonic() call adds before it returns
    /// (Compx mice and Evision tests); sleep() advances the clock when SleepAdvances (Alienware).</summary>
    private sealed class SourceClock : IClock
    {
        public double Now = 1000, Step;
        public bool SleepAdvances;
        public double UnixSeconds { get { Now += Step; return Now; } }
        public ValueTask DelayAsync(TimeSpan delay, CancellationToken token = default)
        {
            token.ThrowIfCancellationRequested();
            if (SleepAdvances) Now += delay.TotalSeconds;
            return ValueTask.CompletedTask;
        }
    }

    /// <summary>One observed transport call, shaped as the exporter records it (operation, argument values, result or raises).</summary>
    private sealed record WireStep(string Operation, IReadOnlyDictionary<string, object?> Values, object? Result, string? Raises = null);
    private sealed record Snapshot(IReadOnlyList<WireStep> Steps, object? Result, JsonElement? Enumeration, bool HasGoldenOracle);

    // Fixed exporter IDENTITY_FIELDS (tools/export_golden_vectors.py): report lengths are not recorded.
    private static readonly string[] IdentityFields = ["vendor_id", "product_id", "usage_page", "usage", "interface_number", "path", "serial_number", "manufacturer_string", "product_string"];

    /// <summary>The patched hid/hidlist modules of one Python test: enumerate returns Python dicts,
    /// hid.device() hands out the test's fake devices, and every fake call is recorded.</summary>
    private sealed class Rig : IHidTransport, IHyperXSessionFactory, IGenericHidReportCaps
    {
        public readonly SourceClock Clock = new();
        public readonly List<WireStep> Steps = [];
        public JsonElement? FirstEnumeration;
        public Func<ushort, Dictionary<string, object?>[]> Rows = _ => [];
        public Func<FakeHid> NextDevice = () => throw new InvalidOperationException("hid.device() is not reached in this source test.");
        private readonly List<Dictionary<string, object?>> seen = [];

        public IReadOnlyList<HidDeviceInfo> Enumerate(ushort vendorId = 0, ushort productId = 0)
        {
            Assert.Equal(0, productId);
            var rows = Rows(vendorId); seen.AddRange(rows);
            // The first non-empty list a traced call returns: the patched enumerate. Later
            // recorded lists are Python's own list comprehensions over it, not fixture input.
            if (rows.Length != 0 && FirstEnumeration is null)
                FirstEnumeration = JsonSerializer.SerializeToElement(rows.Select(row => IdentityFields.Where(row.ContainsKey).ToDictionary(key => key, key => row[key])).ToArray());
            return rows.Select(row => VendorWaveOneAdapters.Info(JsonSerializer.SerializeToElement(row)) with
            { VendorId = row.TryGetValue("vendor_id", out var vid) ? checked((ushort)(int)vid!) : vendorId }).ToArray();
        }
        private Dictionary<string, object?> Row(byte[] path) => seen.Last(row => Bytes(JsonSerializer.SerializeToElement(row["path"])).AsSpan().SequenceEqual(path));
        /// <summary>Report lengths from the Python dicts; a missing key is unknown (0), as d.get() reads it.</summary>
        public HidReportLengths? Get(byte[] path)
        {
            var row = Row(path);
            int Length(string key) => row.TryGetValue(key, out var value) && value is int n ? n : 0;
            if (!row.Keys.Any(key => key.EndsWith("_report_byte_length", StringComparison.Ordinal))) return null;
            return new(Length("input_report_byte_length"), Length("output_report_byte_length"), Length("feature_report_byte_length"));
        }
        public HidReportLengths? Lengths(HidDeviceInfo info) => Get(info.Path);
        public IHidDevice OpenPath(byte[] path) => Open(path);
        IHyperXSession IHyperXSessionFactory.Open(byte[] path) => Open(path);
        private FakeHid Open(byte[] path)
        {
            var device = NextDevice(); device.Owner = this;
            Steps.Add(new("open_path", new Dictionary<string, object?> { ["path"] = EncodedBytes(path) }, null));
            return device;
        }
    }

    /// <summary>The tests' FakeHid/FakeDevice: read pops the next reply or returns [], write returns
    /// len(data), get_input_report pops the next input (unrecorded: not a fixed transport method).</summary>
    private sealed class FakeHid(IEnumerable<byte[]>? replies = null, IEnumerable<byte[]>? inputs = null, string readSize = "length", string readTimeout = "timeout_ms") : IHidDevice, IHyperXSession
    {
        public Rig? Owner;
        public readonly Queue<byte[]> Replies = new(replies ?? []);
        public readonly Queue<byte[]> Inputs = new(inputs ?? []);
        public readonly List<byte[]> Sent = [], SentFeature = [];
        public int Closes;
        private Rig Rig => Owner ?? throw new InvalidOperationException("Not opened.");
        public int Write(ReadOnlySpan<byte> report)
        {
            Sent.Add(report.ToArray());
            Rig.Steps.Add(new("write", new Dictionary<string, object?> { ["data"] = EncodedBytes(report.ToArray()) }, report.Length)); return report.Length;
        }
        public int SendFeatureReport(ReadOnlySpan<byte> report)
        {
            SentFeature.Add(report.ToArray());
            Rig.Steps.Add(new("send_feature_report", new Dictionary<string, object?> { ["data"] = EncodedBytes(report.ToArray()) }, report.Length)); return report.Length;
        }
        public byte[] Read(int length, int timeoutMilliseconds)
        {
            byte[] reply = Replies.TryDequeue(out var next) ? next : [];
            Rig.Steps.Add(new("read", new Dictionary<string, object?> { [readSize] = length, [readTimeout] = timeoutMilliseconds }, EncodedBytes(reply))); return reply.ToArray();
        }
        public byte[] GetInputReport(byte reportId, int length) => Inputs.TryDequeue(out var next) ? next : [];
        public void Dispose() { Closes++; Rig.Steps.Add(new("close", new Dictionary<string, object?>(), null)); }
        public byte[] GetFeatureReport(byte reportId, int length) => throw new InvalidOperationException("No get_feature_report in these source tests.");
        public void SetNonBlocking(bool nonBlocking) => throw new InvalidOperationException("No set_nonblocking in these source tests.");
        public byte[]? GetReportDescriptor(int maximumLength = 4096) => throw new InvalidOperationException("No descriptor read in Python.");
        public HidReportLengths? GetReportLengths() => throw new InvalidOperationException("Lengths come from the enumeration dicts.");
        public string Error() => "";
    }

    /// <summary>tests/test_redragon_atk_n9.py: comports() and serial.Serial patched; FakePort.write
    /// and read are recorded (reset_input_buffer and the context exit are not transport methods).</summary>
    private sealed class SerialRig : IAtkN9SerialTransport
    {
        public readonly List<WireStep> Steps = [];
        public AtkN9SerialPort[] PortList = [];
        public Queue<FakePort> Opened = new();
        public readonly List<(string Device, int Baud, int Read, int Write)> Opens = [];
        public IReadOnlyList<AtkN9SerialPort> Ports() => PortList;
        public IAtkN9SerialConnection Open(string device, int baudRate, int readTimeoutMilliseconds, int writeTimeoutMilliseconds)
        {
            Opens.Add((device, baudRate, readTimeoutMilliseconds, writeTimeoutMilliseconds));
            var port = Opened.Dequeue(); port.Owner = this; return port;
        }
    }
    private sealed class FakePort(int connected = 1, int battery = 0xb2, bool fail = false) : IAtkN9SerialConnection
    {
        public SerialRig? Owner;
        public readonly List<byte[]> Writes = [];
        public bool Closed;
        private byte[] data = [];
        public static byte[] Reply(int command, int value) { var r = new byte[64]; r[0] = 4; r[2] = (byte)command; r[4] = (byte)value; return r; }
        public void ResetInputBuffer() => data = [];
        public int Write(ReadOnlySpan<byte> request)
        {
            byte[] copy = request.ToArray(); Writes.Add(copy);
            var values = new Dictionary<string, object?> { ["data"] = EncodedBytes(copy) };
            if (fail) { Owner!.Steps.Add(new("write", values, null, "OSError")); throw new GoldenTransportException("OSError"); }
            // An unrelated event, then the reply, split over several reads.
            data = [.. Reply(9, 1), .. Reply(copy[2], copy[2] == 4 ? connected : battery)];
            Owner!.Steps.Add(new("write", values, copy.Length)); return copy.Length;
        }
        public byte[] Read(int count)
        {
            int n = Math.Min(Math.Min(count, 13), data.Length); byte[] chunk = data[..n]; data = data[n..];
            Owner!.Steps.Add(new("read", new Dictionary<string, object?> { ["size"] = count }, EncodedBytes(chunk))); return chunk;
        }
        public void Dispose() => Closed = true;
    }

    // Keys: first enumeration | transport | result. python_type is a Python container detail and an
    // empty list is an empty read, so both sides drop the type and compare bytes by their hex.
    private static string SnapshotKey(Snapshot s) => Key(s.Enumeration, JsonSerializer.SerializeToElement(s.Steps.Select(step => step.Raises is null
        ? new Dictionary<string, object?> { ["operation"] = step.Operation, ["values"] = step.Values, ["result"] = step.Result }
        : new Dictionary<string, object?> { ["operation"] = step.Operation, ["values"] = step.Values, ["raises"] = step.Raises }).ToArray()), JsonSerializer.SerializeToElement(s.Result));
    private static string RecordedPollKey(GoldenObservation r)
    {
        var steps = r.Record.GetProperty("transport").EnumerateArray().Select(step =>
        {
            var arguments = step.GetProperty("arguments"); Assert.Empty(arguments.GetProperty("unsupported").EnumerateArray());
            var entry = new Dictionary<string, object?> { ["operation"] = step.GetProperty("operation").GetString(), ["values"] = arguments.GetProperty("values") };
            if (step.TryGetProperty("raises", out var raised)) entry["raises"] = raised.GetString(); else entry["result"] = step.GetProperty("result");
            return entry;
        }).ToArray();
        var enumeration = r.Record.GetProperty("enumeration");
        return Key(enumeration.GetArrayLength() == 0 ? null : enumeration[0], JsonSerializer.SerializeToElement(steps), r.Expected.GetProperty("return"));
    }
    private static string Key(JsonElement? enumeration, JsonElement steps, JsonElement result) =>
        (enumeration is { } e ? Normal(e) : "none") + "|" + Normal(steps) + "|" + Normal(result);
    private static string Normal(JsonElement v) => v.ValueKind switch
    {
        JsonValueKind.Object when v.TryGetProperty("hex", out var hex) => "<" + hex.GetString() + ">",
        JsonValueKind.Object => "{" + string.Join(",", v.EnumerateObject().OrderBy(x => x.Name, StringComparer.Ordinal).Select(x => JsonSerializer.Serialize(x.Name) + ":" + Normal(x.Value))) + "}",
        JsonValueKind.Array when v.GetArrayLength() == 0 => "<>",
        JsonValueKind.Array => "[" + string.Join(",", v.EnumerateArray().Select(Normal)) + "]",
        _ => GoldenGroups.Canonical(v)
    };
}
