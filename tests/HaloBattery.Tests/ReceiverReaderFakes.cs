using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Core.Transport;

namespace HaloBattery.Tests;

// Scripted HID fakes for the ports of the pre-release receiver readers (ATK N9 Pro, 8BitDo
// Ultimate 3C+, Darmoshark Telink, Compx mice, ENDORFY, Evision, HyperX Haste). They mirror
// the Python tests' FakeDevice classes: answers are queued per opened device, reads advance a
// fake clock by their timeout, and nothing touches real hardware.
internal sealed class ReceiverClock : IClock
{
    public double Now = 1000;
    public double UnixSeconds => Now;
    public ValueTask DelayAsync(TimeSpan delay, CancellationToken cancellationToken = default)
    { cancellationToken.ThrowIfCancellationRequested(); Now += delay.TotalSeconds; return ValueTask.CompletedTask; }
}

internal sealed class ScriptedHidDevice : IHidDevice, IHyperXInputReportDevice
{
    public readonly Queue<object> Reads = new();          // byte[] or Exception
    public readonly Queue<object> InputReports = new();   // byte[] or Exception
    public readonly List<byte[]> Writes = [], Features = [];
    public readonly List<(int Length, int Timeout)> ReadCalls = [];
    public ReceiverClock? Clock;
    public string Path = "";
    public int Closed;
    public ScriptedHidDevice(params byte[][] reads) { foreach (var r in reads) Reads.Enqueue(r); }
    public int Write(ReadOnlySpan<byte> report) { Writes.Add(report.ToArray()); return report.Length; }
    public int SendFeatureReport(ReadOnlySpan<byte> report) { Features.Add(report.ToArray()); return report.Length; }
    public byte[] GetFeatureReport(byte reportId, int length) => [];
    public byte[] GetInputReport(byte reportId, int length)
    {
        if (InputReports.Count == 0) return [];
        var value = InputReports.Dequeue();
        return value is Exception e ? throw e : (byte[])value;
    }
    public byte[] Read(int length, int timeoutMilliseconds)
    {
        ReadCalls.Add((length, timeoutMilliseconds));
        if (Clock is not null) Clock.Now += timeoutMilliseconds / 1000.0;
        if (Reads.Count == 0) return [];
        var value = Reads.Dequeue();
        return value is Exception e ? throw e : (byte[])value;
    }
    public void SetNonBlocking(bool nonBlocking) { }
    public byte[]? GetReportDescriptor(int maximumLength = 4096) => null;
    public HidReportLengths? GetReportLengths() => null;
    public void Dispose() => Closed++;
}

/// <summary>Enumeration filters by vendor id; each open takes the device routed for that path
/// (or the next queued device), recording the order of opens.</summary>
internal sealed class ScriptedHidTransport : IHidTransport
{
    public readonly List<HidDeviceInfo> Devices = [];
    public readonly Dictionary<string, ScriptedHidDevice> ByPath = new(StringComparer.Ordinal);
    public readonly Queue<ScriptedHidDevice> Next = new();
    public readonly List<string> Opened = [];
    public ReceiverClock? Clock;
    public ScriptedHidTransport(params HidDeviceInfo[] devices) => Devices.AddRange(devices);
    public IReadOnlyList<HidDeviceInfo> Enumerate(ushort vendorId = 0, ushort productId = 0) =>
        Devices.Where(d => (vendorId == 0 || d.VendorId == vendorId) && (productId == 0 || d.ProductId == productId)).ToArray();
    // Physical receiver per path (IHidTransport.PhysicalParentOf); a path not listed is unknown.
    public readonly Dictionary<string, string> Parents = new(StringComparer.Ordinal);
    public readonly List<string> ParentQueries = [];
    public string? PhysicalParentOf(byte[] path)
    {
        string text = System.Text.Encoding.ASCII.GetString(path); ParentQueries.Add(text);
        return Parents.GetValueOrDefault(text);
    }
    public IHidDevice OpenPath(byte[] path)
    {
        string text = System.Text.Encoding.ASCII.GetString(path); Opened.Add(text);
        var device = ByPath.TryGetValue(text, out var routed) ? routed : Next.Count > 0 ? Next.Dequeue() : new ScriptedHidDevice();
        device.Path = text; device.Clock ??= Clock; return device;
    }
    public static HidDeviceInfo Info(string path, ushort vid, ushort pid, ushort page, ushort usage, int iface = 1, string? product = null) =>
        new(System.Text.Encoding.ASCII.GetBytes(path), vid, pid, null, 0, null, product, page, usage, iface);
}
