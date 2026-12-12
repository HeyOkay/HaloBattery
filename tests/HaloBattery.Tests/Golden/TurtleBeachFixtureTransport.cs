using System.Text;
using System.Text.Json;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Core.Transport;

namespace HaloBattery.Tests.Golden;

public static partial class TurtleBeachAdapters
{
    private const string SourcePath = @"\\?\hid#vid_10f5&pid_229b&mi_03&col02#x";
    private sealed class SourceClock : IClock
    {
        public double Now = 1000;
        public List<double> Delays = [];
        public double UnixSeconds => Now;
        public ValueTask DelayAsync(TimeSpan delay, CancellationToken cancellationToken = default)
        { cancellationToken.ThrowIfCancellationRequested(); Delays.Add(delay.TotalSeconds); return ValueTask.CompletedTask; }
    }
    private sealed record InputCall(byte ReportId, int Length, byte[] Response);
    private sealed class Fixture : IHidTransport, ITurtleBeachSessionFactory
    {
        public Dictionary<string, object?>[] Entries = Ifaces();
        public readonly SourceClock Clock = new();
        public readonly List<HidReplayStep> Steps = [];
        public readonly List<CallSnapshot> Calls = [];
        public readonly List<byte[]> ActualWrites = [];
        public readonly List<InputCall> InputReports = [];
        public readonly Dictionary<(int Open, int Write), byte[][]> Queues = [];
        private readonly Dictionary<(int Open, int Write), int> positions = [];
        public int Opens, Closes, WriteNumber, Enumerations;
        public bool RefusedLambda;
        public ITurtleBeachSession Open(byte[] path)
        { Assert.Equal(Encoding.UTF8.GetBytes(SourcePath), path); Opens++; WriteNumber = 0; Steps.Add(new(HidReplayOperation.OpenPath) { Request = path.ToArray() }); return new Session(this); }
        public IReadOnlyList<HidDeviceInfo> Enumerate(ushort vendorId = 0, ushort productId = 0)
        {
            Assert.Equal(0x10f5, vendorId); Assert.Equal(0, productId); Enumerations++;
            return Entries.Select(entry => VendorWaveOneAdapters.Info(JsonSerializer.SerializeToElement(entry)) with { VendorId = 0x10f5 }).ToArray();
        }
        public IHidDevice OpenPath(byte[] path) => throw new InvalidOperationException("Turtle Beach must use its single provider-local GET_INPUT_REPORT session, not interrupt/feature substitution.");
        private sealed class Session(Fixture owner) : ITurtleBeachSession
        {
            private bool disposed;
            public int Write(ReadOnlySpan<byte> report)
            {
                ObjectDisposedException.ThrowIf(disposed, this); var packet = report.ToArray(); Assert.Equal(62, packet.Length);
                Assert.True(packet.SequenceEqual(SinfAsk) || packet.SequenceEqual(GsiAsk) || packet.SequenceEqual(FreshAsk()) || packet.SequenceEqual(CoapEnable()) || packet.SequenceEqual(CoapAsk()), "Unsourced TurtleBeach output frame");
                owner.ActualWrites.Add(packet);
                // The source replaces write with a lambda returning -1 in this
                // one fixture. Exporter ignores functions named <lambda>; execute
                // and assert the real write but retain its fixed observability gap.
                if (owner.RefusedLambda) return -1;
                owner.WriteNumber++; owner.Steps.Add(new(HidReplayOperation.Write) { Request = packet, Result = packet.Length }); return packet.Length;
            }
            public byte[] GetInputReport(byte reportId, int length)
            {
                ObjectDisposedException.ThrowIf(disposed, this); Assert.Equal((7, 62), ((int)reportId, length));
                var key = (owner.Opens, owner.WriteNumber); int index = owner.positions.GetValueOrDefault(key); owner.positions[key] = index + 1;
                byte[] frame = owner.Queues.TryGetValue(key, out var queue) && index < queue.Length ? queue[index] : EmptyFrame;
                owner.InputReports.Add(new(reportId, length, frame.ToArray())); return frame.ToArray();
            }
            public void Dispose() { Assert.False(disposed); disposed = true; owner.Closes++; owner.Steps.Add(new(HidReplayOperation.Close)); }
        }
    }
    private static Dictionary<string, object?>[] Ifaces(int pid = 0x229b, string serial = "SN123", int page = 0xff13, int usage = 1, string product = "Stealth Pro II Xbox") => [new()
    { ["product_id"] = pid, ["serial_number"] = serial, ["path"] = EncodedBytes(Encoding.UTF8.GetBytes(SourcePath)), ["usage_page"] = page, ["usage"] = usage, ["interface_number"] = 3, ["product_string"] = product }];
    private static byte[] Frame(byte[] payload) => new byte[] { 7, checked((byte)payload.Length), 0 }.Concat(payload).Concat(new byte[59 - payload.Length]).ToArray();
    private static byte[] Pad(byte[] source, int length) { var value = new byte[length]; source.CopyTo(value, 0); return value; }
    // All following literals are the immutable Python test's independent capture
    // fixtures, never production constants or frozen Expected/transcript values.
    private static readonly byte[] SinfAsk = Convert.FromHexString("061800055a140002994801c04a0100000000000000610053496e660000000000000000000000000000000000000000000000000000000000000000000000");
    private static readonly byte[] GsiAsk = Convert.FromHexString("061800055a140002994801441404000000000000006100534753490000000000000000000000000000000000000000000000000000000000000000000000");
    private static byte[] FreshAsk() { var value = GsiAsk.ToArray(); value[12] = 0x11; value[13] = 1; return value; }
    private static byte[] CoapEnable() => Pad(Convert.FromHexString("060600055a02004299"), 62);
    private static byte[] CoapAsk() => Pad(Convert.FromHexString("060e00055a0a00029940010001b3475349"), 62);
    private static readonly byte[] EmptyFrame = Pad([7], 62);
    private static readonly byte[][] GsiReply =
    [
        Convert.FromHexString("073b00055bd0000299684544140400000000000000611962326a2101ff7b224f52223a22475349222c224b5650223a7b22323030223a2231222c22323130"),
        Convert.FromHexString("073b00223a2230222c22323230223a224d792048656164736574222c22323330223a2232222c22323430223a223836222c22323530223a2230222c223236"),
        Convert.FromHexString("073b0030223a22313030222c22323730223a2230222c22323830223a2231222c22323930223a2232222c22326130223a223430222c22326230223a223630"),
        Convert.FromHexString("072300222c22326330223a223530222c22326430223a223738222c22326530223a2231227d7d000000000000000000000000000000000000000000000000")
    ];
    private static readonly byte[][] SinfDump =
    [
        Frame(Convert.FromHexString("000000000061186232ef2101ff").Concat(Encoding.ASCII.GetBytes("{\"UP\":\"GSI\",\"KVP\":{\"290\":\"2\"}}")).ToArray()),
        Frame(Convert.FromHexString("00000061156232ef2101ff").Concat(Encoding.ASCII.GetBytes("{\"UP\":\"Inf\",\"KVP\":{\"140\":\"1\"}}")).ToArray())
    ];
    private static readonly byte[] Push290 = Convert.FromHexString("073b00000000000061186232ef2101ff7b225550223a22475349222c224b5650223a7b22323930223a2232227d7d055b34000299584500b0030000000000");
    private const string CoapProduct = "Stealth 700X Gen 3";
    private const string CoapRecord = "{\"OR\":\"GSI\",\"KVP\":{\"200\":\"1\",\"220\":\"My Headset\",\"230\":\"1\",\"240\":\"100\",\"250\":\"0\",\"2e0\":\"1\"}}";
    private static byte[][] CoapFrames(string record = CoapRecord) { var bytes = Encoding.ASCII.GetBytes(record); return [Frame(bytes[..40]), Frame(bytes[40..])]; }
}
