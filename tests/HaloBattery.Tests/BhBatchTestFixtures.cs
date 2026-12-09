using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Transport;

namespace HaloBattery.Tests;

// Port of the FakeHid used by tests/test_bh_batch2.py and test_bh_batch3.py:
// input replies only after a write, feature replies are popped in order, and
// every handle opened by the provider is the same fake (mock return_value).
internal sealed class BhFakeClock : IClock
{
    public double UnixSeconds { get; set; } = 1_000_000;
    public ValueTask DelayAsync(TimeSpan delay, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested(); UnixSeconds += delay.TotalSeconds; return ValueTask.CompletedTask;
    }
}

internal sealed class BhFakeHid(BhFakeClock clock, IEnumerable<byte[]>? replies = null, IEnumerable<byte[]>? features = null) : IHidDevice
{
    private readonly Queue<byte[]> replies = new(replies ?? []);
    private readonly Queue<byte[]> features = new(features ?? []);
    public bool Written { get; private set; }
    public List<byte[]> Sent { get; } = [];
    public List<(byte ReportId, int Length)> FeatureReads { get; } = [];
    public int ReadsAfterWrite { get; private set; }
    public int Opens { get; set; }
    public int Closes { get; private set; }
    public Exception? ReadFailure { get; set; }

    public int Write(ReadOnlySpan<byte> report) { Written = true; Sent.Add(report.ToArray()); return report.Length; }
    public int SendFeatureReport(ReadOnlySpan<byte> report) { Sent.Add(report.ToArray()); return report.Length; }
    public byte[] GetFeatureReport(byte reportId, int length)
    {
        FeatureReads.Add((reportId, length));
        if (ReadFailure is not null) throw ReadFailure;
        return features.Count != 0 ? features.Dequeue() : [];
    }
    public byte[] Read(int length, int timeoutMilliseconds)
    {
        if (!Written) { clock.UnixSeconds += timeoutMilliseconds / 1000.0; return []; }
        ReadsAfterWrite++;
        if (ReadFailure is not null) throw ReadFailure;
        if (replies.Count != 0) return replies.Dequeue();
        clock.UnixSeconds += timeoutMilliseconds / 1000.0;    // a real read blocks for its timeout
        return [];
    }
    public void SetNonBlocking(bool nonBlocking) { }
    public byte[]? GetReportDescriptor(int maximumLength = 4096) => null;
    public HidReportLengths? GetReportLengths() => null;
    public void Dispose() => Closes++;
}

// Python patches hid.device/hidlist.enumerate per poll while the provider object
// (and its state) persists; Infos and Device can be swapped between polls.
internal sealed class BhFakeTransport(IReadOnlyList<HidDeviceInfo> infos, BhFakeHid device) : IHidTransport
{
    public IReadOnlyList<HidDeviceInfo> Infos { get; set; } = infos;
    public BhFakeHid Device { get; set; } = device;
    public IReadOnlyList<HidDeviceInfo> Enumerate(ushort vendorId = 0, ushort productId = 0) => Infos.Where(d => d.VendorId == vendorId).ToArray();
    public IHidDevice OpenPath(byte[] path) { Device.Opens++; return Device; }
}

internal static class BhFixtures
{
    public static HidDeviceInfo Info(ushort vid, ushort pid, string path, ushort page, ushort usage, int iface = -1, string? product = null) =>
        new(System.Text.Encoding.ASCII.GetBytes(path), vid, pid, null, 0, null, product, page, usage, iface);

    public static byte[] Bytes(params int[] values) => values.Select(value => checked((byte)value)).ToArray();
    public static byte[] Pad(byte[] head, int length) { var frame = new byte[length]; head.CopyTo(frame, 0); return frame; }
}
