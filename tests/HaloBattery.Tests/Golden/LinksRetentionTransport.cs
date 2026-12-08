using System.Text;
using System.Text.Json;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers.Generic;
using HaloBattery.Core.Transport;

namespace HaloBattery.Tests.Golden;

public static partial class LinksRetentionAdapters
{
    // Result preserves the source fake's explicit type. Python None/bool/float write
    // outcomes cannot cross IHidDevice's int boundary; those become a failed native
    // count while retaining their source identity in the comparison-only transcript.
    internal sealed record WireStep(HidReplayOperation Operation)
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
    private sealed class FixtureClock : IClock
    {
        public double Now = 1000, Monotonic;
        public bool AdvanceDelays;
        public List<double> Delays = [];
        public double UnixSeconds => Now;
        public double AlphaMonotonic() { Monotonic += 0.05; return Monotonic; }
        public ValueTask DelayAsync(TimeSpan delay, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested(); Delays.Add(delay.TotalSeconds);
            if (AdvanceDelays) Now += delay.TotalSeconds;
            return ValueTask.CompletedTask;
        }
    }
    private sealed class Puck(IEnumerable<byte[]> responses)
    {
        public Queue<byte[]> Responses = new(responses), Pre = new();
        public Dictionary<byte, Queue<object>> Features = [];
        public byte[]? Repeat;
        public JsonElement? WriteOutcome;
        public bool OpenError, WriteError, OpenUntraced, WriteUntraced, Written;
        public int Battery = 17, Charging, Level = 64;
        public bool Answer = true, Connected = true;
        public HashSet<byte> Silent = [];
        public byte[][] Noise = [];
        public byte LastCommand;
    }
    private sealed class Fixture(string name) : IHidTransport, IGenericHidReportCaps
    {
        public string Name = name;
        public FixtureClock Clock = new();
        public Dictionary<string, object?>[] Entries = [];
        public List<WireStep> Steps = [];
        public List<string> OpenedPaths = [];
        public Dictionary<string, HidReportLengths?> Caps = new(StringComparer.Ordinal);
        public int Enumerations, Opens, FailedOpens, Closes, Writes, InputReads, FeatureReads;
        private readonly Dictionary<string, Puck> pucks = new(StringComparer.Ordinal);
        public Puck Add(string path, params byte[][] responses) { var puck = new Puck(responses); pucks[path] = puck; return puck; }
        public Puck PuckAt(string path) => pucks[path];
        public HidReportLengths? Get(byte[] path) => Caps.GetValueOrDefault(Encoding.ASCII.GetString(path));
        public IReadOnlyList<HidDeviceInfo> Enumerate(ushort vendorId = 0, ushort productId = 0)
        {
            ushort expectedVendor = Name switch
            {
                "hyperx_alpha_wireless" or "hyperx_ngenuity" => 0x03f0, "hyperx_cloud_flight" => 0x0951,
                "jbl_hidv3" or "jbl_quantum350" => 0x0ecb, "nzxt" => 0x1e71, "urx" => 0x36b0, "vaxee" => 0x3057,
                _ => throw new InvalidDataException(Name)
            };
            Assert.Equal(expectedVendor, vendorId); Assert.Equal(0, productId); Enumerations++;
            return Entries.Select(entry =>
            {
                var info = Info(JsonSerializer.SerializeToElement(entry));
                // URX's source guard requires the actual vendor field; never invent it
                // for older negative fixtures that deliberately omit the identity.
                return entry.ContainsKey("vendor_id") || Name == "urx" ? info : info with { VendorId = expectedVendor };
            }).ToArray();
        }
        public IHidDevice OpenPath(byte[] path)
        {
            string key = Encoding.ASCII.GetString(path);
            Assert.True(pucks.TryGetValue(key, out var puck), "Unexpected data open: " + key);
            Opens++; OpenedPaths.Add(key);
            var failure = puck!.OpenError ? new GoldenTransportException("OSError") : null;
            // Source override `refuse` is not named open_path, so the exporter does
            // not observe it. The attempt and failure counters still assert it ran.
            if (!puck.OpenUntraced) Steps.Add(new(HidReplayOperation.OpenPath) { Request = path.ToArray(), Failure = failure });
            if (failure is not null) { FailedOpens++; throw failure; }
            return new Device(this, puck);
        }
        public JsonElement EnumerationContext()
        {
            var returns = new List<Dictionary<string, object?>[]> { Entries };
            if (Name == "nzxt")
                foreach (int pid in new[] { 0x2101, 0x2129 })
                    returns.Add(Entries.Where(entry => (int)entry["product_id"]! == pid &&
                        (int)entry["usage_page"]! == 0xffca && (int)entry["usage"]! == 1)
                        .DistinctBy(PathOf).ToArray());
            return JsonSerializer.SerializeToElement(returns.Where(entries => entries.Length != 0)
                .Select(entries => JsonSerializer.SerializeToElement(entries)).DistinctBy(Canonical).ToArray());
        }
        private sealed class Device(Fixture owner, Puck puck) : IHidDevice
        {
            private bool disposed;
            public int Write(ReadOnlySpan<byte> report)
            {
                ObjectDisposedException.ThrowIf(disposed, this); owner.Writes++;
                var packet = report.ToArray();
                byte command = owner.Name == "hyperx_alpha_wireless" ? packet[2] : packet[0];
                Assert.Equal(owner.Name switch
                {
                    "hyperx_alpha_wireless" => Pad([0x21, 0xbb, command], 31),
                    "hyperx_cloud_flight" => Pad([0x21, 0xff, 5], 20),
                    "hyperx_ngenuity" => command == 0x52 ? Pad([0x52, 1], 64) : Pad([0x50, 2], 64),
                    "nzxt" => Pad([0x4e, 2, 0x81, 0, 0xb0], 64),
                    "urx" => Pad([0, 8, 0, 7], 33),
                    _ => throw new InvalidOperationException("This source fixture has no output write.")
                }, packet);
                if (owner.Name == "hyperx_alpha_wireless") Assert.Contains(command, new byte[] { 3, 12, 11 });
                if (owner.Name == "hyperx_ngenuity") Assert.Contains(command, new byte[] { 0x52, 0x50 });
                puck.LastCommand = command;
                var failure = puck.WriteError ? new GoldenTransportException("OSError") : null;
                var outcome = puck.WriteOutcome ?? JsonSerializer.SerializeToElement(packet.Length);
                // Source override `boom` is not named write, so only its surrounding
                // open/close are exporter-visible. Request bytes are still checked.
                if (!puck.WriteUntraced) owner.Steps.Add(new(HidReplayOperation.Write) { Request = packet, Result = failure is null ? outcome : null, Failure = failure });
                puck.Written = true;
                if (failure is not null) throw failure;
                if (owner.Name == "hyperx_alpha_wireless" && !puck.WriteOutcome.HasValue && !puck.Silent.Contains(command))
                {
                    foreach (var noise in puck.Noise) puck.Responses.Enqueue(noise);
                    puck.Responses.Enqueue(AlphaReply(command, command switch { 3 => puck.Connected ? 0 : 1, 12 => puck.Charging, _ => puck.Level }));
                }
                return TrySourceInteger(outcome, out int result) ? result : int.MinValue;
            }
            public int SendFeatureReport(ReadOnlySpan<byte> report)
            {
                ObjectDisposedException.ThrowIf(disposed, this); owner.Writes++;
                var packet = report.ToArray();
                if (owner.Name == "jbl_hidv3") Assert.Equal(new byte[] { 0x88, 0, 0xdd, 1, 0, 1, 0, 2, 0, 0xd, 0 }, packet);
                else
                {
                    Assert.Equal("vaxee", owner.Name); Assert.Contains(packet[2], new byte[] { 0xb, 0x10 });
                    Assert.Equal(Pad([0xe, 0xa5, packet[2], 1, 1], 64), packet);
                }
                puck.LastCommand = packet[2];
                owner.Steps.Add(new(HidReplayOperation.SendFeatureReport) { Request = packet, Result = JsonSerializer.SerializeToElement(packet.Length) });
                return packet.Length;
            }
            public byte[] GetFeatureReport(byte reportId, int length)
            {
                ObjectDisposedException.ThrowIf(disposed, this); owner.FeatureReads++;
                object value;
                if (owner.Name == "jbl_quantum350")
                {
                    Assert.Contains(reportId, new byte[] { 0x68, 0x49 }); Assert.Equal(2, length);
                    value = puck.Features.TryGetValue(reportId, out var queue) && queue.TryDequeue(out var reply) ? reply : Array.Empty<byte>();
                }
                else
                {
                    Assert.Equal("vaxee", owner.Name); Assert.Equal(0xe, reportId); Assert.Contains(length, new[] { 64, 65 });
                    value = puck.Answer ? VaxeeReply(puck.LastCommand, puck.LastCommand == 0xb ? puck.Battery : puck.Charging).Take(length).ToArray() : Array.Empty<byte>();
                }
                if (value is Exception)
                {
                    var failure = new GoldenTransportException("OSError");
                    owner.Steps.Add(new(HidReplayOperation.GetFeatureReport) { ReportId = reportId, Length = length, Failure = failure }); throw failure;
                }
                var response = (byte[])value;
                owner.Steps.Add(new(HidReplayOperation.GetFeatureReport) { ReportId = reportId, Length = length, Response = response }); return response.ToArray();
            }
            public byte[] Read(int length, int timeoutMilliseconds)
            {
                ObjectDisposedException.ThrowIf(disposed, this); owner.InputReads++;
                var expected = owner.Name switch
                {
                    "hyperx_alpha_wireless" => (64, 200), "hyperx_cloud_flight" => (20, 2000),
                    "hyperx_ngenuity" => (64, 50), "jbl_hidv3" => (64, 250), "urx" => (33, 250),
                    "nzxt" => (64, timeoutMilliseconds == 1 ? 1 : 150),
                    _ => throw new InvalidOperationException("This source fixture has no input read.")
                };
                Assert.Equal(expected, (length, timeoutMilliseconds));
                var queue = owner.Name == "nzxt" && !puck.Written ? puck.Pre : puck.Responses;
                var response = queue.TryDequeue(out var next) ? next.ToArray() : puck.Repeat?.ToArray() ?? [];
                if (owner.Name is "hyperx_ngenuity" or "jbl_hidv3") owner.Clock.Now += response.Length == 0 ? timeoutMilliseconds / 1000.0 : 0.001;
                owner.Steps.Add(new(HidReplayOperation.Read) { Length = length, TimeoutMilliseconds = timeoutMilliseconds, Response = response }); return response.ToArray();
            }
            public void Dispose() { Assert.False(disposed); disposed = true; owner.Closes++; owner.Steps.Add(new(HidReplayOperation.Close)); }
            public void SetNonBlocking(bool nonBlocking) => throw new InvalidOperationException("No source mode change.");
            public byte[]? GetReportDescriptor(int maximumLength = 4096) => throw new InvalidOperationException("No source descriptor read.");
            public HidReportLengths? GetReportLengths() => throw new InvalidOperationException("Metadata must use the injectable read-only facade.");
        }
    }
    private static byte[] Pad(byte[] bytes, int length) { var result = new byte[length]; bytes.CopyTo(result, 0); return result; }
    private static string PathOf(Dictionary<string, object?> entry) => Encoding.ASCII.GetString(Bytes(JsonSerializer.SerializeToElement(entry["path"])));
    private static Dictionary<string, object?> Entry(int pid, string path, int page, int usage, int? iface = null, string? product = null, int? vendor = null)
    {
        var entry = new Dictionary<string, object?> { ["product_id"] = pid, ["path"] = EncodedBytes(Encoding.ASCII.GetBytes(path), "bytes"), ["usage_page"] = page, ["usage"] = usage };
        if (iface.HasValue) entry["interface_number"] = iface.Value;
        if (product is not null) entry["product_string"] = product;
        if (vendor.HasValue) entry["vendor_id"] = vendor.Value;
        return entry;
    }
    private const string AlphaPath = @"\\?\hid#vid_03f0&pid_098d&mi_03&col01#8&1234abcd&0&0000#{4d1e55b2-f16f-11cf-88cb-001111000030}";
    private static Dictionary<string, object?> AlphaEntry(bool consumer = false, int pid = 0x098d) => Entry(pid, consumer ? AlphaPath.Replace("col01", "col02", StringComparison.Ordinal) : AlphaPath, consumer ? 12 : 0xff43, consumer ? 1 : 0x202, 3);
    private static byte[] AlphaReply(byte selector, int value) => Pad([0x21, 0xbb, selector, checked((byte)value)], 31);
    private static Dictionary<string, object?> FlightEntry(int pid = 0x1723, int page = 0xff90) => Entry(pid, "cloud-flight", page, 0x303, 3);
    private static byte[] FlightReply(int voltage, int length = 15) => Pad([0, 0, 0, (byte)(voltage >> 8), (byte)voltage], length);
    private static Dictionary<string, object?>[] NgenuityEntries(int pid = 0x0d97, bool vendor = true)
    {
        var shape = vendor ? new[] { (0, 1, 2), (1, 1, 6), (2, 0xff00, 1), (3, 12, 1), (4, 0x59, 1) } : [(0, 1, 2), (1, 1, 6)];
        return shape.Select((s, index) => Entry(pid, $@"\\?\hid#vid_03f0&pid_{pid:x4}#col{index:D2}", s.Item2, s.Item3, s.Item1, vendor: 0x03f0)).ToArray();
    }
    private static byte[] NgenuityLink() => Pad([0x53, 1, 1], 64);
    private static byte[] NgenuityBattery(int level = 62, byte status = 0) => Pad([0x51, 2, checked((byte)level), status, 27, 0, 0x3c, 0xf, 2, 1], 64);
    private static Dictionary<string, object?> JblEntry(int pid = 0x219a, int page = 0xff12) => Entry(pid, $"jbl-{pid:x4}", page, 1, product: "JBL Quantum", vendor: 0x0ecb);
    private static byte[] JblReply(byte raw) { var reply = Pad([0x86, 0, 0xdd, 1, 0, 1, 0, 2, 0, 0, 0, 0xd, 0, 1, 0], 47); reply[15] = raw; return reply; }
    private static Dictionary<string, object?> Q350Entry(int pid = 0x206b, int iface = 3, int page = 1, int usage = 0) => Entry(pid, "jbl-350", page, usage, iface, "JBL Quantum350 Wireless", 0x0ecb);
    private static Dictionary<string, object?>[] NzxtEntries(bool cable = false)
    {
        var shapes = cable ? new[] { (0, 1, 2), (1, 0xffca, 1), (2, 12, 1) } : [(0, 1, 2), (1, 0xffca, 1), (2, 12, 1), (2, 0xff01, 2), (2, 1, 6)];
        return shapes.Select((s, index) => Entry(cable ? 0x2129 : 0x2101, $"{(cable ? "wdev" : "dev")}-{s.Item1}-{s.Item2:x4}-{index}", s.Item2, s.Item3, s.Item1, cable ? "NZXT Lift Elite" : "NZXT Lift Elite Dongle")).ToArray();
    }
    private static byte[] NzxtReply(int level = 76, bool charging = false, bool cable = false)
    {
        var reply = Pad([0x4e, 2, 0x97, 0, 1, 0x40, 1, 0x86, 0xf, 0xfd, 0xff, 0x40, 1, 0xf3, 0, 0x43, 0, 0x4c, 0, 0x64, 0, 0x1e, 0, 8, 0, 0x40, 1], 64);
        reply[17] = checked((byte)level);
        if (level == 77) reply[13] = 0xf6;
        if (charging) { reply[7] = 0x1c; reply[8] = 0x10; reply[9] = 0xfc; reply[22] = 1; }
        if (cable) { reply[7] = 0xac; reply[9] = 0xfc; reply[13] = 0xc; reply[14] = 1; reply[21] = 0x1f; reply[22] = 1; }
        return reply;
    }
    private static byte[] NzxtAck() => Pad([0x4e, 0xe5], 64);
    private static Dictionary<string, object?> UrxEntry(string path = "via", bool safety = false)
    { var entry = Entry(0x3002, path, 0xff60, 0x61, 1, "URX Core75 Wireless", 0x36b0); if (safety) entry["manufacturer_string"] = "RDMCTMZT"; return entry; }
    private static byte[] UrxReply() => Pad([8, 0, 7, 76], 32);
    private static Dictionary<string, object?> VaxeeEntry(bool cable = false, int page = 0xff05) => Entry(cable ? 0x1008 : 0x2001, cable ? "cable-1" : "device-1", page, 0, 1, cable ? "VAXEE XE-S" : "VXD02 4K Dongle", 0x3057);
    private static byte[] VaxeeReply(byte command, int value) => Pad([0xe, 0xa5, command, 1, 1, checked((byte)value)], 64);
}
