using System.Text;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Transport;

namespace HaloBattery.Tests;

// Small fakes mirroring the FakeDevice classes of the Python BatteryHub-port tests
// (test_nuphy.py, test_darkrim.py, test_atk_extra.py, test_keychron_ports.py).
internal sealed class BhPortClock : IClock
{
    public double Now;
    public List<double> Delays { get; } = [];
    public double UnixSeconds => Now;
    public double Monotonic() => Now;
    public ValueTask DelayAsync(TimeSpan delay, CancellationToken cancellationToken = default)
    { cancellationToken.ThrowIfCancellationRequested(); Delays.Add(delay.TotalSeconds); Now += delay.TotalSeconds; return ValueTask.CompletedTask; }
}

internal sealed class BhPortDevice : IHidDevice
{
    private readonly BhPortClock clock;
    private readonly Queue<byte[][]> batches = new();
    public BhPortDevice(BhPortClock clock, IEnumerable<byte[]>? replies = null, IEnumerable<byte[]>? featureReplies = null)
    { this.clock = clock; batches.Enqueue((replies ?? []).ToArray()); FeatureReplies = new(featureReplies ?? []); }
    /// <summary>Replies that become readable after the next write (one batch per request).</summary>
    public BhPortDevice Then(params byte[][] replies) { batches.Enqueue(replies); return this; }
    public Queue<byte[]> Replies { get; } = new();
    public Queue<byte[]> FeatureReplies { get; }
    public List<byte[]> Writes { get; } = [];
    public List<byte[]> Features { get; } = [];
    public List<(byte ReportId, int Length)> FeatureGets { get; } = [];
    public List<(int Length, int Timeout)> Reads { get; } = [];
    public Exception? ReadFailure { get; set; }
    public bool Written { get; private set; }
    public bool Disposed { get; private set; }
    public int Write(ReadOnlySpan<byte> report) { Writes.Add(report.ToArray()); Answer(); return report.Length; }
    public int SendFeatureReport(ReadOnlySpan<byte> report) { Features.Add(report.ToArray()); Answer(); return report.Length; }
    private void Answer() { Written = true; if (batches.Count > 0) foreach (var reply in batches.Dequeue()) Replies.Enqueue(reply); }
    public byte[] GetFeatureReport(byte reportId, int length) { FeatureGets.Add((reportId, length)); return FeatureReplies.Count > 0 ? FeatureReplies.Dequeue() : []; }
    // Like the Python fakes: nothing arrives before a request is written (or sent as a
    // feature report); an empty read
    // spends its timeout on the fake clock so deadline loops terminate.
    public byte[] Read(int length, int timeoutMilliseconds)
    {
        Reads.Add((length, timeoutMilliseconds));
        if (ReadFailure is not null && Written) throw ReadFailure;
        if (Replies.Count > 0) return Replies.Dequeue();
        clock.Now += timeoutMilliseconds / 1000.0; return [];
    }
    public void SetNonBlocking(bool nonBlocking) { }
    public byte[]? GetReportDescriptor(int maximumLength = 4096) => null;
    public HidReportLengths? GetReportLengths() => null;
    public void Dispose() => Disposed = true;
}

internal sealed class BhPortTransport : IHidTransport
{
    private readonly Dictionary<string, BhPortDevice> devices = new(StringComparer.Ordinal);
    public List<HidDeviceInfo> Infos { get; } = [];
    public List<string> Opened { get; } = [];
    public List<ushort> Enumerated { get; } = [];
    public BhPortClock Clock { get; } = new();
    public Exception? OpenFailure { get; set; }
    public BhPortTransport(params HidDeviceInfo[] infos) => Infos.AddRange(infos);
    public BhPortDevice Device(string path, IEnumerable<byte[]>? replies = null, IEnumerable<byte[]>? featureReplies = null)
    { var device = new BhPortDevice(Clock, replies, featureReplies); devices[path] = device; return device; }
    public IReadOnlyList<HidDeviceInfo> Enumerate(ushort vendorId = 0, ushort productId = 0)
    { Enumerated.Add(vendorId); return Infos.Where(d => (vendorId == 0 || d.VendorId == vendorId) && (productId == 0 || d.ProductId == productId)).ToArray(); }
    public IHidDevice OpenPath(byte[] path)
    {
        string key = Encoding.Latin1.GetString(path); Opened.Add(key);
        if (OpenFailure is not null) throw OpenFailure;
        return devices.TryGetValue(key, out var device) ? device : throw new IOException("no fake device at " + key);
    }
    public static HidDeviceInfo Info(ushort vid, ushort pid, string path, ushort page, ushort usage, int iface = -1, string? product = null) =>
        new(Encoding.Latin1.GetBytes(path), vid, pid, null, 0, null, product, page, usage, iface);
}
