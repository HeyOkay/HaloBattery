using System.Text;
using System.Text.Json;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Transport;

namespace HaloBattery.Tests.Golden;

public static partial class SteelSeriesAdapters
{
    private sealed class SourceClock : IClock
    {
        public double Now = 1000;
        public List<double> Delays = [];
        public double UnixSeconds => Now;
        public ValueTask DelayAsync(TimeSpan delay, CancellationToken cancellationToken = default)
        { cancellationToken.ThrowIfCancellationRequested(); Delays.Add(delay.TotalSeconds); Now += delay.TotalSeconds; return ValueTask.CompletedTask; }
    }
    private sealed class Station
    {
        public string? Takes = "ff00:0001";
        public string AnswersOn = "ffc0:0001";
        public List<byte[]> Frames = [Power(), Battery()];
        public readonly Dictionary<string, Queue<byte[]>> Inbox = new(StringComparer.Ordinal);
        public bool RefusedWriteThrows;
        public readonly List<string> Tried = [], Taken = [];
        public int Output(string path, byte[] request)
        {
            Assert.Equal(Pad([1, 0xb0], 64), request);
            if (RefusedWriteThrows && path == "ffc0:0001") throw new GoldenTransportException("OSError");
            Tried.Add(path); if (path != Takes) return -1;
            Taken.Add(path); if (!Inbox.TryGetValue(AnswersOn, out var queue)) Inbox[AnswersOn] = queue = new();
            foreach (var frame in Frames) queue.Enqueue(frame.ToArray()); return request.Length;
        }
        public byte[] Read(string path) => Inbox.TryGetValue(path, out var queue) && queue.TryDequeue(out var frame) ? frame : [];
    }
    private sealed class Fixture(bool elite) : IHidTransport
    {
        public bool IsElite { get; } = elite;
        public Dictionary<string, object?>[] Entries = [];
        public readonly SourceClock Clock = new();
        public readonly List<HidReplayStep> Steps = [];
        public Station Station = new();
        public int LevelByte = 0x10, Enumerations, Opens, Closes;
        private readonly Queue<byte[]> mouseQueue = new();
        public IReadOnlyList<HidDeviceInfo> Enumerate(ushort vendorId = 0, ushort productId = 0)
        {
            Assert.Equal(0x1038, vendorId); Assert.Equal(0, productId); Enumerations++;
            // Source descriptors omit VID because enumerate(1038) supplies it.
            // Keep the original dictionaries intact in the snapshot.
            return Entries.Select(entry => VendorWaveOneAdapters.Info(JsonSerializer.SerializeToElement(entry)) with { VendorId = 0x1038 }).ToArray();
        }
        public IHidDevice OpenPath(byte[] path)
        {
            string key = Encoding.ASCII.GetString(path);
            Assert.Contains(Entries, entry => PathOf(entry) == key);
            if (!IsElite) Assert.Equal("if3", key);
            Opens++; Steps.Add(new(HidReplayOperation.OpenPath) { Request = path.ToArray() }); return new Device(this, key);
        }
        private sealed class Device(Fixture owner, string path) : IHidDevice
        {
            private bool disposed;
            public int Write(ReadOnlySpan<byte> report)
            {
                ObjectDisposedException.ThrowIf(disposed, this); byte[] packet = report.ToArray();
                int sent;
                if (owner.IsElite)
                {
                    Assert.Equal(Pad([1, 0xb0], 64), packet);
                    try { sent = owner.Station.Output(path, packet); }
                    catch (GoldenTransportException error) { owner.Steps.Add(new(HidReplayOperation.Write) { Request = packet, Failure = error }); throw; }
                }
                else
                {
                    Assert.Equal(Pad([0, 0xd2], 64), packet); owner.mouseQueue.Enqueue(Pad([0xd2, checked((byte)owner.LevelByte)], 64)); sent = packet.Length;
                }
                owner.Steps.Add(new(HidReplayOperation.Write) { Request = packet, Result = sent }); return sent;
            }
            public byte[] Read(int length, int timeoutMilliseconds)
            {
                ObjectDisposedException.ThrowIf(disposed, this); Assert.Equal(64, length); Assert.Equal(owner.IsElite ? 0 : 100, timeoutMilliseconds);
                var frame = owner.IsElite ? owner.Station.Read(path) : owner.mouseQueue.TryDequeue(out var queued) ? queued : [];
                owner.Steps.Add(new(HidReplayOperation.Read) { Length = length, TimeoutMilliseconds = timeoutMilliseconds, Response = frame.ToArray() }); return frame.ToArray();
            }
            public void SetNonBlocking(bool nonBlocking)
            { ObjectDisposedException.ThrowIf(disposed, this); Assert.True(owner.IsElite); Assert.True(nonBlocking); owner.Steps.Add(new(HidReplayOperation.SetNonBlocking) { NonBlocking = nonBlocking }); }
            public void Dispose() { Assert.False(disposed); disposed = true; owner.Closes++; owner.Steps.Add(new(HidReplayOperation.Close)); }
            public int SendFeatureReport(ReadOnlySpan<byte> report) => throw new InvalidOperationException("No source feature request.");
            public byte[] GetFeatureReport(byte reportId, int length) => throw new InvalidOperationException("No source feature read.");
            public byte[]? GetReportDescriptor(int maximumLength = 4096) => throw new InvalidOperationException("No source descriptor read.");
            public HidReportLengths? GetReportLengths() => throw new InvalidOperationException("No source report caps read.");
        }
    }
    private static byte[] Pad(byte[] source, int length) { var result = new byte[length]; source.CopyTo(result, 0); return result; }
    private static Dictionary<string, object?> Entry(int pid, int iface, int page, string path, int usage = 1, string product = "") => new()
    { ["product_id"] = pid, ["interface_number"] = iface, ["usage_page"] = page, ["usage"] = usage, ["path"] = EncodedBytes(Encoding.ASCII.GetBytes(path)), ["product_string"] = product };
    private static string PathOf(Dictionary<string, object?> entry) => Encoding.ASCII.GetString(Bytes(JsonSerializer.SerializeToElement(entry["path"])));
    private static Dictionary<string, object?>[] AeroxEntries(int pid = 0x1858) => new[] { (0, 1, 2), (1, 1, 6), (2, 12, 1), (3, 0xffc0, 1), (4, 0xffc1, 1), (5, 1, 6) }
        .Select(shape => Entry(pid, shape.Item1, shape.Item2, "if" + shape.Item1, shape.Item3, "SteelSeries Aerox 9 Wireless")).ToArray();
    private static Dictionary<string, object?>[] EliteEntries(int pid = 0x2244) => new[] { (3, 0xffc0, 1), (3, 0xff00, 1), (4, 12, 1) }
        .Select(shape => Entry(pid, shape.Item1, shape.Item2, $"{shape.Item2:x4}:{shape.Item3:x4}", shape.Item3, "Arctis Nova Elite")).ToArray();
    private static byte[] Battery(int level = 87, int spare = 100, int charging = 8) => Pad([7, 0xb7, checked((byte)level), checked((byte)spare), checked((byte)charging)], 64);
    private static byte[] Power(int state = 8) => Pad([7, 0xb5, 0, 0, checked((byte)state)], 64);
    private static byte[] Direct(int level = 0x1f, int spare = 100, int radio = 0, int charging = 0)
    { var frame = Pad([1, 0xb0, 0, 0, 1, 0, checked((byte)level), checked((byte)spare)], 64); frame[14] = checked((byte)radio); frame[15] = checked((byte)charging); return frame; }
}
