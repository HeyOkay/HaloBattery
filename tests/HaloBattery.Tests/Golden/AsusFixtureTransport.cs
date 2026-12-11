using System.Text;
using System.Text.Json;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers.Generic;
using HaloBattery.Core.Transport;

namespace HaloBattery.Tests.Golden;

public static partial class AsusAdapters
{
    private sealed class SourceClock : IClock
    {
        public double UnixSeconds => 1000;
        public List<double> Delays = [];
        public ValueTask DelayAsync(TimeSpan delay, CancellationToken cancellationToken = default)
        { cancellationToken.ThrowIfCancellationRequested(); Delays.Add(delay.TotalSeconds); return ValueTask.CompletedTask; }
    }
    private sealed class Puck(string kind, byte[] request, int length)
    {
        public readonly string Kind = kind;
        public readonly byte[] Request = request;
        public readonly int Length = length;
        public List<byte[]> Replies = [];
        public Queue<byte[]> Queue = new();
        public List<byte[]> Events = [];
        public int Level = 87, Charging, AnswerOn = 1, Writes, Reads, Opens;
        public bool ReportId = false, OpenError, ReadError, RepeatLast;
        public string Mode = "answer";
        public byte[]? Captured;
        public void Written()
        {
            if (Kind == "headset") return;
            if (Kind == "pelta") { PeltaWritten(); return; }
            if (Kind == "keyboard") { KeyboardWritten(); return; }
            if (Kind == "mouse")
            {
                if (Writes < AnswerOn) return;
                switch (Mode)
                {
                    case "answer": Queue.Enqueue(Captured ?? MouseReply(Level, Charging, ReportId)); break;
                    case "events": Queue.Enqueue([0x12, 1, 0, 0]); Queue.Enqueue([0x12, 0, 0, 0, 2]); Queue.Enqueue(MouseReply(Level, Charging)); break;
                    case "error": Queue.Enqueue(Pad([0xff, 0xaa], 64)); break;
                    case "zeros": Queue.Enqueue(new byte[64]); break;
                    case "silent": break;
                    default: throw new InvalidDataException(Mode);
                }
            }
            else if (Replies.Count != 0)
            { foreach (var value in Events) Queue.Enqueue(value); Queue.Enqueue(Replies[0]); Replies.RemoveAt(0); }
        }
        public byte[] LastWrite = [];
        // test_asus.FakePelta.on_write (#199): modes answer, no_id, nak, junk, silent,
        // charge_silent, charge_nak, charge_short.
        private void PeltaWritten()
        {
            var data = LastWrite;
            if (data.Length < 2 || data[0] != 0xcc || data[1] != 0x12 || Mode == "silent") return;
            int command = data[2];
            if (command == 0x08 && Mode.StartsWith("charge_", StringComparison.Ordinal))
            {
                if (Mode == "charge_nak") Queue.Enqueue(Pad([0xcc, 0x12, 0x08, 0, 0, 0xff, 0xaa], 64));
                else if (Mode == "charge_short") Queue.Enqueue([0xcc, 0x12, 0x08, 0]);
                return;
            }
            if (Mode == "junk") { Queue.Enqueue([0xcc, 0x12, 0x01, 0, 0x77]); Queue.Enqueue([0xcc, 0x12, 0x02, 0, 0x01]); }
            if (Mode == "nak") Queue.Enqueue(PeltaReply(command, nak: true));
            else if (command == 0x07) Queue.Enqueue(PeltaReply(command, level: Level, reportId: Mode != "no_id"));
            else Queue.Enqueue(PeltaReply(command, charging: Charging, reportId: Mode != "no_id"));
        }
        // test_device_asus_strix_scope_rx_tkl.FakeKeyboard.on_write (#693): modes answer, short,
        // error, asleep, zeros, silent, gone.
        private void KeyboardWritten()
        {
            if (LastWrite.Length < 3 || LastWrite[0] != 0 || LastWrite[1] != 0x12 || LastWrite[2] != 1) return;
            switch (Mode)
            {
                case "answer": Queue.Enqueue(KeyboardReply(Level, Charging, ReportId)); break;
                case "short": Queue.Enqueue([0x12, 1, 0, 4]); Queue.Enqueue(KeyboardReply(Level, Charging)); break;
                case "error": Queue.Enqueue(Pad([0xff, 0xaa], 64)); break;
                case "asleep": Queue.Enqueue(Pad([0x12, 1, 0, 0, 0, 0xff, 0xaa], 64)); break;
                case "zeros": Queue.Enqueue(new byte[64]); break;
                case "silent": case "gone": break;
                default: throw new InvalidDataException(Mode);
            }
        }
        public byte[] Next()
        {
            if (ReadError) throw new GoldenTransportException("OSError");
            // test_device_asus_strix_scope_rx_tkl.FakeKeyboard "gone": read raises once written to
            if (Kind == "keyboard" && Mode == "gone" && Writes > 0) throw new GoldenTransportException("OSError");
            if (Kind != "headset") return Queue.TryDequeue(out var value) ? value : [];
            if (Replies.Count == 0) return [];
            var next = Replies[0]; if (!RepeatLast || Replies.Count > 1) Replies.RemoveAt(0); return next;
        }
    }
    private sealed class Fixture : IHidTransport, IGenericHidReportCaps
    {
        public Dictionary<string, object?>[] Entries = [];
        public readonly SourceClock Clock = new();
        public readonly List<HidReplayStep> Steps = [];
        public readonly List<CallSnapshot> Calls = [];
        public readonly Dictionary<string, int?> FeatureLengths = new(StringComparer.Ordinal);
        public readonly List<string> CapsQueries = [];
        public int Enumerations, Opens, FailedOpens, Closes;
        private readonly Dictionary<string, Puck> pucks = new(StringComparer.Ordinal);
        public Puck Add(string path, string kind, byte[] request, int length)
        { var puck = new Puck(kind, request, length); pucks[path] = puck; return puck; }
        public Puck At(string path) => pucks[path];
        public HidReportLengths? Get(byte[] path)
        {
            string key = Encoding.UTF8.GetString(path); CapsQueries.Add(key);
            return FeatureLengths.TryGetValue(key, out int? length) && length is int value ? new(0, 0, value) : null;
        }
        public IReadOnlyList<HidDeviceInfo> Enumerate(ushort vendorId = 0, ushort productId = 0)
        {
            Assert.Equal(0x0b05, vendorId); Assert.Equal(0, productId); Enumerations++;
            // Source test dictionaries omit vendor_id because enumerate(0B05)
            // supplies that context. Preserve raw enumeration dictionaries for
            // comparison and supply their explicit queried VID at the native edge.
            return Entries.Select(entry => VendorWaveOneAdapters.Info(JsonSerializer.SerializeToElement(entry)) with { VendorId = 0x0b05 }).ToArray();
        }
        public IHidDevice OpenPath(byte[] path)
        {
            string key = Encoding.UTF8.GetString(path); Assert.True(pucks.TryGetValue(key, out var puck), "Unsourced ASUS open: " + key);
            Opens++; var error = puck!.OpenError ? new GoldenTransportException("OSError") : null;
            Steps.Add(new(HidReplayOperation.OpenPath) { Request = path.ToArray(), Failure = error });
            if (error is not null) { FailedOpens++; throw error; }
            puck.Opens++; return new Device(this, puck);
        }
        private sealed class Device(Fixture owner, Puck puck) : IHidDevice
        {
            private bool disposed;
            public int Write(ReadOnlySpan<byte> report)
            {
                ObjectDisposedException.ThrowIf(disposed, this); Assert.NotEqual("headset", puck.Kind);
                var packet = report.ToArray();
                if (puck.Kind == "pelta") Assert.Contains(Convert.ToHexString(packet), new[] { Convert.ToHexString(Pad([0xcc, 0x12, 0x07], 64)), Convert.ToHexString(Pad([0xcc, 0x12, 0x08], 64)) });
                else Assert.Equal(Pad(puck.Request, puck.Length), packet);
                puck.Writes++; puck.LastWrite = packet; owner.Steps.Add(new(HidReplayOperation.Write) { Request = packet, Result = packet.Length }); puck.Written(); return packet.Length;
            }
            public int SendFeatureReport(ReadOnlySpan<byte> report)
            {
                ObjectDisposedException.ThrowIf(disposed, this); Assert.Equal("headset", puck.Kind);
                var packet = report.ToArray(); Assert.Equal(Pad(puck.Request, 64), packet); puck.Writes++;
                owner.Steps.Add(new(HidReplayOperation.SendFeatureReport) { Request = packet, Result = packet.Length }); return packet.Length;
            }
            public byte[] Read(int length, int timeoutMilliseconds)
            {
                ObjectDisposedException.ThrowIf(disposed, this); Assert.NotEqual("headset", puck.Kind); Assert.Equal(puck.Length, length); Assert.Contains(timeoutMilliseconds, puck.Kind == "pelta" ? new[] { 1, 300 } : new[] { 0, 300 });
                puck.Reads++; byte[] response;
                try { response = puck.Next(); }
                catch (GoldenTransportException failure) { owner.Steps.Add(new(HidReplayOperation.Read) { Length = length, TimeoutMilliseconds = timeoutMilliseconds, Failure = failure }); throw; }
                owner.Steps.Add(new(HidReplayOperation.Read) { Length = length, TimeoutMilliseconds = timeoutMilliseconds, Response = response.ToArray() }); return response.ToArray();
            }
            public byte[] GetFeatureReport(byte reportId, int length)
            {
                ObjectDisposedException.ThrowIf(disposed, this); Assert.Equal("headset", puck.Kind); Assert.Equal((255, 64), ((int)reportId, length)); puck.Reads++;
                if (puck.ReadError) { var failure = new GoldenTransportException("OSError"); owner.Steps.Add(new(HidReplayOperation.GetFeatureReport) { ReportId = reportId, Length = length, Failure = failure }); throw failure; }
                var response = puck.Next(); owner.Steps.Add(new(HidReplayOperation.GetFeatureReport) { ReportId = reportId, Length = length, Response = response.ToArray() }); return response.ToArray();
            }
            public void SetNonBlocking(bool nonBlocking)
            { ObjectDisposedException.ThrowIf(disposed, this); Assert.NotEqual("headset", puck.Kind); owner.Steps.Add(new(HidReplayOperation.SetNonBlocking) { NonBlocking = nonBlocking }); }
            public void Dispose() { Assert.False(disposed); disposed = true; owner.Closes++; owner.Steps.Add(new(HidReplayOperation.Close)); }
            public byte[]? GetReportDescriptor(int maximumLength = 4096) => throw new InvalidOperationException("Unsourced descriptor read.");
            public HidReportLengths? GetReportLengths() => throw new InvalidOperationException("Report caps use the source's read-only metadata boundary.");
        }
    }
    private static byte[] Pad(byte[] value, int length) { var result = new byte[length]; value.CopyTo(result, 0); return result; }
    private static Dictionary<string, object?> Entry(int pid, int iface, int page, int usage, string path, string? product = null)
    {
        var entry = new Dictionary<string, object?> { ["product_id"] = pid, ["interface_number"] = iface, ["usage_page"] = page, ["usage"] = usage, ["path"] = EncodedBytes(Encoding.UTF8.GetBytes(path), "bytes") };
        if (product is not null) entry["product_string"] = product; return entry;
    }
    private static string PathOf(Dictionary<string, object?> entry) => Encoding.UTF8.GetString(Bytes(JsonSerializer.SerializeToElement(entry["path"])));
    private static Dictionary<string, object?>[] MouseEntries(int pid = 0x1a72) => [Entry(pid, 0, 0xff01, 1, "if0-ff01", "ROG GIII WIRELESS AIMPOINT"), Entry(pid, 2, 0xffc1, 1, "if2-ffc1", "ROG GIII WIRELESS AIMPOINT"), Entry(pid, 2, 1, 6, "if2-kbd", "ROG GIII WIRELESS AIMPOINT")];
    private static byte[] MouseReply(int level = 87, int charging = 0, bool reportId = false)
    { var frame = Pad([0x12, 7, 0, 0, checked((byte)level), 0, 0, 0, 0, checked((byte)charging)], 64); return reportId ? new byte[] { 0 }.Concat(frame).ToArray() : frame; }
    private static Dictionary<string, object?>[] OmniEntries(string instance = "7&1111111&0", bool speednova = false)
    {
        int pid = speednova ? 0x1ad0 : 0x1ace; string product = speednova ? "ROG SPEEDNOVA 8K RECEIVER" : "ROG OMNI RECEIVER";
        return new[] { (0, 1, 1, 6), (2, 1, 0xff02, 1), (2, 2, 0xff00, 1), (2, 3, 0xff01, 1) }.Select(shape => Entry(pid, shape.Item1, shape.Item3, shape.Item4, $@"\\?\hid#vid_0b05&pid_{pid:x4}&mi_0{shape.Item1}&col0{shape.Item2}#{instance}&000{shape.Item2 - 1}#{{4d1e}}", product)).ToArray();
    }
    private static byte[] OmniPairs() => Pad([1, 0xa0, 0, 2, 0, 6, 0x1b, 2, 4, 0x65, 0x1b, 3, 5], 64);
    private static byte[] PairReply(int pid) => Pad([1, 0xa0, 0, 1, 0, (byte)(pid & 255), (byte)(pid >> 8), 2, 4], 64);
    private static byte[] OmniMouse(int level = 55, int charging = 0) => Pad([3, 0x12, 7, 0, 0, checked((byte)level), 2, 0xa, 0xed, 0xe, checked((byte)charging), 0, 1], 64);
    private static byte[] OmniKeyboard(int level = 66, int charging = 0, int? gauge = null) => Pad([2, 0x12, 1, 0, 0, 0, checked((byte)(gauge ?? level)), 2, 1, checked((byte)charging), 0x14, checked((byte)level), 0x27, 0xf], 64);
    private static byte[] SpeedKeyboard(int charging = 0) => Pad([2, 0x12, 1, 0, 0, 0, 0x24, 2, 1, checked((byte)charging), 0x14, 0x24], 64);
    private static Dictionary<string, object?>[] TufEntries() => [Entry(0x1963, 3, 12, 1, "mi03-000c", "Hid Interface"), Entry(0x1963, 3, 0xffc0, 1, "mi03-ffc0", "Hid Interface"), Entry(0x1963, 3, 0xff00, 1, "mi03-ff00", "Hid Interface")];
    private static Dictionary<string, object?>[] HeadsetEntries() => [Entry(0x18d6, 3, 0xff00, 1, "mi03-ff00", "Hid Interface"), Entry(0x18d6, 3, 12, 1, "mi03-000c", "Hid Interface"), Entry(0x18d6, 3, 0xffc0, 1, "mi03-ffc0", "Hid Interface")];
    private static byte[] TufFrame(int lsb = 0x4c, int msb = 0xf, int state = 3) => Pad([255, 0x12, 5, 0xfe, 12, 4, 0x1f, 0xb, 1, checked((byte)state), 5, checked((byte)lsb), checked((byte)msb), 0xf, 0, 0, 3, 0x68, 0x10], 64);
    // test_asus.pelta_reply / pelta_entries (#199)
    private static byte[] PeltaReply(int command, int level = 0, int charging = 0, bool reportId = true, bool nak = false)
    {
        byte[] r = nak ? Pad([0xff, 0xaa], 64) : command == 0x07 ? Pad([0x12, (byte)command, 0, 0, 5, checked((byte)level), 0x14, 1], 64) : Pad([0x12, (byte)command, 0, 0, checked((byte)charging)], 64);
        return reportId ? new byte[] { 0xcc }.Concat(r).ToArray() : r;
    }
    private static Dictionary<string, object?>[] PeltaEntries(int page = 0xff00, string path = "pelta-ff00") => [Entry(0x1b84, 3, page, 1, path, "ROG PELTA (2.4GHz)")];
    // test_device_asus_strix_scope_rx_tkl.reply / entries (#693)
    private static byte[] KeyboardReply(int level, int charging = 0, bool reportId = false)
    { var r = Pad([0x12, 1, 0, 0, 0, checked((byte)level), 5, 0, checked((byte)charging)], 64); return reportId ? new byte[] { 0 }.Concat(r).ToArray() : r; }
    private static Dictionary<string, object?>[] StrixEntries(int pid = 0x1a07) => new[] { (0, 1, 6, "if0-kbd"), (1, 0xff00, 1, "if1-ff00"), (2, 0x000c, 1, "if2-consumer"), (2, 1, 0x80, "if2-system"), (2, 0xffc0, 1, "if2-ffc0"), (3, 1, 6, "if3-kbd") }
        .Select(shape => Entry(pid, shape.Item1, shape.Item2, shape.Item3, shape.Item4, "ROG STRIX SCOPE RX TKL WIRELESS DELUXE")).ToArray();
}
