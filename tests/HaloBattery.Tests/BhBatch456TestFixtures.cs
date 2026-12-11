using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers.Generic;
using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Core.Transport;

namespace HaloBattery.Tests;

/// <summary>The FakeHid of tests/test_bh_batch4.py, test_bh_batch5.py and test_bh_batch6.py:
/// queued interrupt replies, control-input reports and feature reports, with no device I/O.
/// An empty queue answers an empty report (a timeout). A blocking read advances the fake
/// clock by its timeout, so deadline loops end without real time.</summary>
internal sealed class BhBatch456Hid : IHidTransport, IHyperXSessionFactory
{
    public BhBatch456Hid(IEnumerable<HidDeviceInfo>? infos = null, IEnumerable<byte[]>? replies = null,
        IEnumerable<object>? inputs = null, IEnumerable<byte[]>? features = null, int? writeResult = null)
    {
        Infos = (infos ?? []).ToList();
        Replies = new(replies ?? []);
        Inputs = new(inputs ?? []);
        Features = new(features ?? []);
        WriteResult = writeResult;
    }

    public List<HidDeviceInfo> Infos { get; set; }
    public Queue<byte[]> Replies { get; }
    /// <summary>byte[] reports or an Exception to throw, as in Python's FakeHid.inputs.</summary>
    public Queue<object> Inputs { get; }
    public Queue<byte[]> Features { get; }
    public int? WriteResult { get; set; }
    public List<byte[]> Sent { get; } = [];
    public bool Written => Sent.Count > 0;
    public int Opens { get; private set; }
    public int OpenHandles { get; private set; }
    public BhBatch456Clock Clock { get; } = new();

    public IReadOnlyList<HidDeviceInfo> Enumerate(ushort vendorId = 0, ushort productId = 0) => Infos;
    public IHidDevice OpenPath(byte[] path) => OpenDevice();
    IHyperXSession IHyperXSessionFactory.Open(byte[] path) => OpenDevice();
    private Device OpenDevice() { Opens++; OpenHandles++; return new Device(this); }

    public static HidDeviceInfo Info(int vid, int pid, int page, int usage, int iface = -1, string? product = null, string path = "p") =>
        new(System.Text.Encoding.ASCII.GetBytes(path), (ushort)vid, (ushort)pid, null, 0, null, product, (ushort)page, (ushort)usage, iface);

    private sealed class Device(BhBatch456Hid owner) : IHidDevice, IHyperXSession
    {
        private bool closed;
        public int Write(ReadOnlySpan<byte> report)
        {
            owner.Sent.Add(report.ToArray());
            return owner.WriteResult ?? report.Length;
        }
        public byte[] Read(int length, int timeoutMilliseconds)
        {
            owner.Clock.Seconds += timeoutMilliseconds / 1000.0;
            return owner.Replies.Count > 0 ? owner.Replies.Dequeue() : [];
        }
        public byte[] GetInputReport(byte reportId, int length)
        {
            if (owner.Inputs.Count == 0) return [];
            var value = owner.Inputs.Dequeue();
            if (value is Exception error) throw error;
            return (byte[])value;
        }
        public byte[] GetFeatureReport(byte reportId, int length) => owner.Features.Count > 0 ? owner.Features.Dequeue() : [];
        public int SendFeatureReport(ReadOnlySpan<byte> report) => throw new InvalidOperationException("No reader in batches 4-6 sends a feature report.");
        public void SetNonBlocking(bool nonBlocking) => throw new InvalidOperationException("No reader in batches 4-6 changes the blocking mode.");
        public byte[]? GetReportDescriptor(int maximumLength = 4096) => throw new InvalidOperationException("Not used.");
        public HidReportLengths? GetReportLengths() => throw new InvalidOperationException("Not used.");
        public string Error() => "";
        public void Dispose() { if (!closed) { closed = true; owner.OpenHandles--; } }
    }
}

internal sealed class BhBatch456Clock : IClock
{
    public double Seconds { get; set; } = 1000;
    public double UnixSeconds => Seconds;
    public ValueTask DelayAsync(TimeSpan delay, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Seconds += delay.TotalSeconds;
        return ValueTask.CompletedTask;
    }
}

internal sealed class BhBatch456Caps(HidReportLengths? lengths) : IGenericHidReportCaps
{
    public HidReportLengths? Get(byte[] path) => lengths;
}
