using System.Text;
using System.Text.Json;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers.Generic;
using HaloBattery.Core.Transport;

namespace HaloBattery.Tests.Golden;

public static partial class CompxBatchOneAdapters
{
    private sealed record WireStep(string Operation, byte[]? Data, int? Length, int? Timeout, int? Result, string? Error);
    private sealed class SourceClock : IClock
    {
        public double Now = 1000;
        public double UnixSeconds => Now;
        public ValueTask DelayAsync(TimeSpan delay, CancellationToken token = default) { token.ThrowIfCancellationRequested(); return ValueTask.CompletedTask; }
    }
    private sealed class Fixture(bool areson) : IHidTransport, IGenericHidReportCaps
    {
        public readonly SourceClock Clock = new();
        public readonly List<WireStep> Steps = [];
        public Dictionary<string, object?>[] Entries = [];
        public Queue<byte[]> Replies = new();
        public bool FailOpen, Asked;
        public int Opens, FailedOpens, Closes;
        public HidReportLengths? Get(byte[] path)
        {
            var entry = Assert.Single(Entries, e => Bytes(JsonSerializer.SerializeToElement(e["path"])).AsSpan().SequenceEqual(path));
            if (!entry.ContainsKey("feature_report_byte_length") && !entry.ContainsKey("input_report_byte_length")) return null;
            return new(entry.TryGetValue("input_report_byte_length", out var input) ? (int)input! : 0, 0, entry.TryGetValue("feature_report_byte_length", out var feature) ? (int)feature! : 0);
        }
        public IReadOnlyList<HidDeviceInfo> Enumerate(ushort vendorId = 0, ushort productId = 0)
        {
            Assert.Equal(areson ? 0x25a7 : 0x3554, vendorId); Assert.Equal(0, productId);
            return Entries.Select(e => VendorWaveOneAdapters.Info(JsonSerializer.SerializeToElement(e)) with { VendorId = vendorId }).ToArray();
        }
        public JsonElement EnumerationContext()
        {
            // Fixed exporter IDENTITY_FIELDS omit native report caps. Metadata is
            // supplied independently through Get(), never invented from HID Info.
            if (Entries.Length == 0) return JsonSerializer.SerializeToElement(Array.Empty<object>());
            Dictionary<string, object?> Identity(Dictionary<string, object?> e) => e.Where(field => field.Key is not ("feature_report_byte_length" or "input_report_byte_length")).ToDictionary(field => field.Key, field => field.Value);
            var lists = new List<Dictionary<string, object?>[]> { Entries.Select(Identity).ToArray() };
            if (!areson)
            {
                // export_golden_vectors.py records every descriptor-list return; on the exporter's
                // Python 3.11 attackshark_r11.py poll's `infos` comprehension (PID FB44) and
                // _pick's `control` comprehension (compx.CONTROL_USAGE FF02:0002) are frames too.
                // `sized` only narrows `control` by report length and adds no list here.
                var infos = Entries.Where(e => (int)e["product_id"]! == 0xfb44).ToArray();
                if (infos.Length != 0)
                {
                    lists.Add(infos.Select(Identity).ToArray());
                    lists.Add(infos.Where(e => (int)e["usage_page"]! == 0xff02 && (int)e["usage"]! == 2).Select(Identity).ToArray());
                }
            }
            var recorded = new List<JsonElement>();
            foreach (var list in lists.Where(list => list.Length != 0))
            {
                var element = JsonSerializer.SerializeToElement(list);
                if (!recorded.Any(previous => JsonElement.DeepEquals(previous, element))) recorded.Add(element);
            }
            return JsonSerializer.SerializeToElement(recorded);
        }
        public IHidDevice OpenPath(byte[] path)
        {
            Assert.False(areson, "Wrong Areson feature caps must prevent every open.");
            Assert.Equal(Encoding.ASCII.GetBytes(@"\\?\hid#vid_3554&pid_fb44&mi_01#ff02_0002"), path);
            Opens++; Steps.Add(new("open", path.ToArray(), null, null, null, FailOpen ? "OSError" : null));
            if (FailOpen) { FailedOpens++; throw new GoldenTransportException("OSError"); }
            return new Device(this);
        }
        private sealed class Device(Fixture owner) : IHidDevice
        {
            private bool disposed;
            public int Write(ReadOnlySpan<byte> report)
            {
                ObjectDisposedException.ThrowIf(disposed, this); byte[] packet = report.ToArray(); Assert.Equal(Convert.FromHexString("0804000000000000000000000000000049"), packet);
                owner.Asked = true; owner.Steps.Add(new("write", packet, null, null, packet.Length, null)); return packet.Length;
            }
            public byte[] Read(int length, int timeoutMilliseconds)
            {
                ObjectDisposedException.ThrowIf(disposed, this); Assert.Equal(17, length); Assert.Contains(timeoutMilliseconds, new[] { 30, 250 });
                byte[] frame = owner.Asked && owner.Replies.TryDequeue(out var reply) ? reply : [];
                owner.Steps.Add(new("read", frame.ToArray(), length, timeoutMilliseconds, null, null)); return frame.ToArray();
            }
            public void Dispose() { Assert.False(disposed); disposed = true; owner.Closes++; owner.Steps.Add(new("close", null, null, null, null, null)); }
            public int SendFeatureReport(ReadOnlySpan<byte> report) => throw new InvalidOperationException("No source feature report in frozen R11 contexts.");
            public byte[] GetFeatureReport(byte reportId, int length) => throw new InvalidOperationException("No source feature read.");
            public void SetNonBlocking(bool nonBlocking) => throw new InvalidOperationException("No source mode call.");
            public byte[]? GetReportDescriptor(int maximumLength = 4096) => throw new InvalidOperationException("No source descriptor read.");
            public HidReportLengths? GetReportLengths() => throw new InvalidOperationException("Caps use injected read-only metadata.");
        }
    }
    private static Dictionary<string, object?>[] R11Entries(int pid = 0xfb44) => new[] { (0, 1, 2), (1, 0xff02, 2), (1, 0xff04, 2), (1, 0xff05, 0), (1, 1, 2), (1, 0xff03, 0), (1, 12, 1), (1, 1, 0x80), (2, 1, 6) }.Select(shape => new Dictionary<string, object?>
    {
        ["product_id"] = pid, ["interface_number"] = shape.Item1, ["usage_page"] = shape.Item2, ["usage"] = shape.Item3,
        ["path"] = EncodedBytes(Encoding.ASCII.GetBytes($@"\\?\hid#vid_3554&pid_fb44&mi_{shape.Item1:x2}#{shape.Item2:x4}_{shape.Item3:x4}")), ["product_string"] = "ATTACK SHARK Mouse"
    }).ToArray();
    private static Dictionary<string, object?>[] AresonEntries() => [new()
    {
        ["vendor_id"] = 0x25a7, ["product_id"] = 0xfa07, ["interface_number"] = 1, ["usage_page"] = 0xff02, ["usage"] = 2,
        ["feature_report_byte_length"] = 16, ["path"] = EncodedBytes(Encoding.ASCII.GetBytes("areson-cmd")), ["product_string"] = "2.4G Receiver"
    }, new()
    {
        ["vendor_id"] = 0x25a7, ["product_id"] = 0xfa07, ["interface_number"] = 1, ["usage_page"] = 0xff01, ["usage"] = 0,
        ["input_report_byte_length"] = 17, ["path"] = EncodedBytes(Encoding.ASCII.GetBytes("areson-rep")), ["product_string"] = "2.4G Receiver"
    }];
    private static byte[] Frame(int level, bool charging)
    {
        var frame = new byte[17]; frame[0] = 8; frame[1] = 4; frame[6] = checked((byte)level); frame[7] = charging ? (byte)1 : (byte)0;
        int sum = 0; foreach (byte value in frame[..16]) sum += value; frame[16] = (byte)((0x55 - sum) & 255); return frame;
    }
}
