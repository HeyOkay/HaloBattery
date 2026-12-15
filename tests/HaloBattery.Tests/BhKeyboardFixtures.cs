using HaloBattery.Core.Transport;

namespace HaloBattery.Tests;

// Multi-collection fake for the BatteryHub keyboard ports: each path has its own device, so a
// test can assert which collection was opened (only the intended one) and what it was sent.
internal sealed class BhPathTransport(IReadOnlyList<HidDeviceInfo> infos, IReadOnlyDictionary<string, IHidDevice> devices) : IHidTransport
{
    public IReadOnlyList<HidDeviceInfo> Infos { get; set; } = infos;
    public IReadOnlyDictionary<string, IHidDevice> Devices { get; set; } = devices;
    public List<string> Opened { get; } = [];
    public List<ushort> Enumerated { get; } = [];
    public Exception? EnumerateFailure { get; set; }   // set: every Enumerate throws it (a failed enumeration)
    public IReadOnlyList<HidDeviceInfo> Enumerate(ushort vendorId = 0, ushort productId = 0)
    {
        Enumerated.Add(vendorId);
        if (EnumerateFailure is not null) throw EnumerateFailure;
        return Infos.Where(d => d.VendorId == vendorId).ToArray();
    }
    public IHidDevice OpenPath(byte[] path)
    {
        string key = System.Text.Encoding.ASCII.GetString(path); Opened.Add(key);
        return Devices.TryGetValue(key, out var device) ? device : throw new IOException("no such fake device: " + key);
    }
}

// Replies scripted per request: the n-th Write or SendFeatureReport makes batch n readable (input
// reports through Read, feature reports through GetFeatureReport). A read with nothing left blocks
// for its timeout on the fake clock and returns nothing, as a silent device does.
internal sealed class BhScriptHid(BhFakeClock clock, params byte[][][] batches) : IHidDevice
{
    private readonly Queue<byte[][]> batches = new(batches);
    private readonly Queue<byte[]> current = new();
    public List<byte[]> Sent { get; } = [];
    public List<byte[]> FeaturesSent { get; } = [];
    public List<(byte ReportId, int Length)> FeatureReads { get; } = [];
    public int Reads { get; private set; }
    public int Closes { get; private set; }
    public Exception? WriteFailure { get; set; }
    private void Next() { current.Clear(); if (batches.Count != 0) foreach (var r in batches.Dequeue()) current.Enqueue(r); }
    public int Write(ReadOnlySpan<byte> report) { if (WriteFailure is not null) throw WriteFailure; Sent.Add(report.ToArray()); Next(); return report.Length; }
    public int SendFeatureReport(ReadOnlySpan<byte> report) { if (WriteFailure is not null) throw WriteFailure; FeaturesSent.Add(report.ToArray()); Next(); return report.Length; }
    public byte[] GetFeatureReport(byte reportId, int length)
    {
        FeatureReads.Add((reportId, length));
        return current.Count != 0 ? current.Dequeue() : [];
    }
    public byte[] Read(int length, int timeoutMilliseconds)
    {
        Reads++;
        if (current.Count != 0) return current.Dequeue();
        clock.UnixSeconds += timeoutMilliseconds / 1000.0;
        return [];
    }
    public void SetNonBlocking(bool nonBlocking) { }
    public byte[]? GetReportDescriptor(int maximumLength = 4096) => null;
    public HidReportLengths? GetReportLengths() => null;
    public void Dispose() => Closes++;
}
