using System.Text;
using System.Text.Json;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers.Generic;
using HaloBattery.Core.Transport;

namespace HaloBattery.Tests.Golden;

public static partial class CorsairAdapters
{
    private sealed class FixtureClock : IClock
    {
        public double Now = 1000, MonotonicStep = 0.001;
        public double UnixSeconds => Now;
        public double Tick() { Now += MonotonicStep; return Now; }
        public ValueTask DelayAsync(TimeSpan delay, CancellationToken cancellationToken = default) { cancellationToken.ThrowIfCancellationRequested(); return ValueTask.CompletedTask; }
    }
    private sealed class Puck(string kind, IEnumerable<byte[]> replies)
    {
        public string Kind = kind;
        public Queue<byte[]> Replies = new(replies), Listen = new();
        public byte[]? Heartbeat;
        public bool HeartbeatSeen, Silent, RefuseAll, RidOnly;
        public string? Failure;
        public int Writes, Reads;
    }
    private sealed class Fixture : IHidTransport, IGenericHidReportCaps
    {
        public FixtureClock Clock = new();
        public Dictionary<string, object?>[] Entries = [];
        public List<HidReplayStep> Steps = [];
        public Dictionary<string, HidReportLengths?> Caps = new(StringComparer.Ordinal);
        public List<string> CapsReads = [];
        public int Enumerations, Opens, Closes;
        public List<string> OpenedPaths = [];
        private readonly Dictionary<string, Puck> pucks = new(StringComparer.Ordinal);
        public Puck Add(string path, string kind, params byte[][] replies) { var puck = new Puck(kind, replies); pucks[path] = puck; return puck; }
        public Puck At(string path) => pucks[path];
        public HidReportLengths? Get(byte[] path) { string key = Encoding.ASCII.GetString(path); CapsReads.Add(key); return Caps.GetValueOrDefault(key); }
        public IReadOnlyList<HidDeviceInfo> Enumerate(ushort vendorId = 0, ushort productId = 0)
        {
            Assert.Equal(0x1b1c, vendorId); Assert.Equal(0, productId); Enumerations++;
            return Entries.Select(entry => VendorWaveOneAdapters.Info(JsonSerializer.SerializeToElement(entry)) with { VendorId = 0x1b1c }).ToArray();
        }
        public IHidDevice OpenPath(byte[] path)
        {
            string key = Encoding.ASCII.GetString(path);
            Assert.True(pucks.TryGetValue(key, out var puck), "Unexpected Corsair source data open: " + key);
            Opens++; OpenedPaths.Add(key); Steps.Add(new(HidReplayOperation.OpenPath) { Request = path.ToArray() });
            return new Device(this, puck!);
        }
        public JsonElement EnumerationContext()
        {
            var returns = new List<Dictionary<string, object?>[]> { Entries };
            // _pick calls _control_collections, whose nested return is observed
            // by the exporter independently of hidlist.enumerate's full list.
            if (Entries.Any(entry => (int)entry["product_id"]! == 0x2a08))
                returns.Add(Entries.Where(entry => (int)entry["interface_number"]! == 4 && (int)entry["usage_page"]! == 0xff42 && (int)entry["usage"]! == 1).ToArray());
            return JsonSerializer.SerializeToElement(returns.Where(entries => entries.Length != 0).Select(entries => JsonSerializer.SerializeToElement(entries)).DistinctBy(Canonical).ToArray());
        }
        private sealed class Device(Fixture owner, Puck puck) : IHidDevice
        {
            private bool disposed;
            public int Write(ReadOnlySpan<byte> report)
            {
                ObjectDisposedException.ThrowIf(disposed, this); puck.Writes++;
                var packet = report.ToArray();
                switch (puck.Kind)
                {
                    case "legacy":
                        Assert.Contains(packet.Length, new[] { 64, 65 });
                        var payload = packet.Length == 65 ? packet[1..] : packet;
                        Assert.Equal(2, payload[0]); Assert.Contains(payload[1], new byte[] { 8, 9 });
                        // Both formats are sourced. Software mode is allowed here
                        // only by the explicit diagnostic test entry, never ordinary poll.
                        if (payload[2] == 1) Assert.Equal(Pad([2, payload[1], 1, 3, 0, 2], 64), payload);
                        else { Assert.Equal(2, payload[2]); Assert.Contains(payload[3], new byte[] { 0x13, 0x12, 0xf }); Assert.Equal(Pad([2, payload[1], 2, payload[3]], 64), payload); }
                        break;
                    case "hs80":
                        Assert.Equal(64, packet.Length); Assert.Contains(packet[1], new byte[] { 8, 9 }); Assert.Equal(Pad([2, packet[1], 2, 0xf], 64), packet); break;
                    case "void":
                        Assert.Contains(packet.Length, new[] { 2, 65 }); Assert.Equal(Pad([0xc9, 0x64], packet.Length), packet); break;
                    case "bragi": Assert.Equal(Pad([0, 9, 2, 0xf], 65), packet); break;
                    case "sabre":
                        Assert.Contains(packet.Length, new[] { 65, 513 }); Assert.Equal(packet.Length == 65 ? 0 : 1, packet[1]);
                        Assert.Equal(Pad([0, packet[1], 1, 1, 2, 0xf], packet.Length), packet); break;
                    default: throw new InvalidDataException(puck.Kind);
                }
                var failure = puck.Failure == "write" ? new GoldenTransportException("OSError") : null;
                int sent = puck.Failure == "short write" ? 0 : puck.RefuseAll || puck.RidOnly && packet.Length == 64 ? -1 : packet.Length;
                owner.Steps.Add(new(HidReplayOperation.Write) { Request = packet, Result = failure is null ? sent : null, Failure = failure });
                if (failure is not null) throw failure;
                return sent;
            }
            public byte[] Read(int length, int timeoutMilliseconds)
            {
                ObjectDisposedException.ThrowIf(disposed, this); puck.Reads++;
                Assert.Equal(puck.Kind == "sabre" ? 513 : puck.Kind == "bragi" && timeoutMilliseconds == 500 ? 65 : 64, length);
                if (puck.Kind == "hs80") Assert.Contains(timeoutMilliseconds, new[] { 30, 500 });
                if (puck.Kind == "void") Assert.Equal(500, timeoutMilliseconds);
                if (puck.Kind == "bragi") Assert.Contains(timeoutMilliseconds, new[] { 30, 500 });
                if (puck.Kind == "legacy") Assert.Contains(timeoutMilliseconds, new[] { 30, 250, 500, 2000, 3000, 4000 });
                if (puck.Kind == "sabre") Assert.InRange(timeoutMilliseconds, 1, 1000);
                var failure = puck.Failure == "read" && puck.Writes != 0 ? new GoldenTransportException("OSError") : null;
                if (failure is not null)
                {
                    owner.Steps.Add(new(HidReplayOperation.Read) { Length = length, TimeoutMilliseconds = timeoutMilliseconds, Failure = failure }); throw failure;
                }
                byte[] response;
                if (puck.Kind == "legacy")
                {
                    if (timeoutMilliseconds <= 250) response = puck.Listen.TryDequeue(out var note) ? note : [];
                    else if (!puck.HeartbeatSeen) { puck.HeartbeatSeen = true; response = puck.Heartbeat ?? []; }
                    else response = puck.Replies.TryDequeue(out var reply) ? reply : [];
                }
                else response = puck.Silent || puck.Replies.Count == 0 ? [] : puck.Replies.Count > 1 ? puck.Replies.Dequeue() : puck.Replies.Peek();
                owner.Steps.Add(new(HidReplayOperation.Read) { Length = length, TimeoutMilliseconds = timeoutMilliseconds, Response = response.ToArray() }); return response.ToArray();
            }
            public void Dispose() { Assert.False(disposed); disposed = true; owner.Closes++; owner.Steps.Add(new(HidReplayOperation.Close)); }
            public int SendFeatureReport(ReadOnlySpan<byte> report) => throw new InvalidOperationException("Corsair source fixtures never send feature reports.");
            public byte[] GetFeatureReport(byte reportId, int length) => throw new InvalidOperationException("Corsair source fixtures never get feature reports.");
            public void SetNonBlocking(bool nonBlocking) => throw new InvalidOperationException("No source mode operation.");
            public byte[]? GetReportDescriptor(int maximumLength = 4096) => throw new InvalidOperationException("No source descriptor operation.");
            public HidReportLengths? GetReportLengths() => throw new InvalidOperationException("Report caps use the injected read-only facade.");
        }
    }
    private const string DongleName = "CORSAIR DARK CORE RGB PRO SE Gaming Dongle";
    private const string VoidName = "CORSAIR VOID WIRELESS v2 Gaming Receiver";
    private static byte[] Pad(byte[] bytes, int length) { var result = new byte[length]; bytes.CopyTo(result, 0); return result; }
    private static Dictionary<string, object?> Entry(int pid, string path, int iface, int page, int usage, string name = DongleName, bool serial = true)
    {
        var entry = new Dictionary<string, object?> { ["product_id"] = pid, ["path"] = EncodedBytes(Encoding.ASCII.GetBytes(path), "bytes"), ["interface_number"] = iface, ["usage_page"] = page, ["usage"] = usage, ["product_string"] = name };
        if (serial) entry["serial_number"] = "";
        return entry;
    }
    private static Dictionary<string, object?>[] LegacyEntries() => [Entry(0x2a08, "void-iface4-0001", 4, 0xff42, 1, VoidName), Entry(0x2a08, "void-iface4-0002", 4, 0xff42, 2, VoidName), Entry(0x2a08, "void-iface3-ff13", 3, 0xff13, 1, VoidName)];
    private static byte[] LegacyBattery(int tenths) { var bytes = new byte[64]; bytes[4] = (byte)tenths; bytes[5] = (byte)(tenths >> 8); return bytes; }
    private static byte[] Heartbeat() => Pad([1, 2, 0], 64);
    private static byte[] Hs80Reply(int tenths = 970, byte channel = 0, byte command = 2, byte status = 0) => Pad([1, channel, command, status, (byte)tenths, (byte)(tenths >> 8)], 64);
    private static Dictionary<string, object?>[] VoidEntries() => [Entry(0xa55, "consumer", 3, 12, 1, "Hid Interface", false), Entry(0xa55, "vendor", 3, 0xffc5, 1, "Hid Interface", false), Entry(0xa55, "ff00", 3, 0xff00, 1, "Hid Interface", false)];
    private static byte[] VoidReply(byte value = 50, byte status = 1) => [0x64, 0, value, 0xb1, status];
    private static Dictionary<string, object?> SabreEntry(bool cable) => Entry(cable ? 0x2b43 : 0x2b42, cable ? "cable" : "receiver", 1, 0xff42, 1,
        cable ? "CORSAIR SABRE v3 PRO PureVector ULTRALIGHT Gaming Mouse" : "CORSAIR SABRE v3 PRO WIRELESS USB Receiver", false);
}
