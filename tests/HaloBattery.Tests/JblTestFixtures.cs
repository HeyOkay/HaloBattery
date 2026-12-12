using System.Collections.Concurrent;
using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Core.Transport;
using Xunit;

namespace HaloBattery.Tests;

internal sealed class JblQueueTransport : IHidTransport
{
    private readonly BlockingCollection<byte[]> queue = new();
    public HidDeviceInfo[] Infos { get; set; } = [AudioLinkTestWire.Jbl()];
    public Exception? OpenError { get; set; }
    public Exception? ReadError { get; set; }
    public Action? AfterDataRead { get; set; }
    public ManualResetEventSlim Idle { get; } = new();
    public ConcurrentBag<int> ReadThreads { get; } = [];
    public int OpenAttempts, Opens, Closes, Enumerations;
    public IReadOnlyList<HidDeviceInfo> Enumerate(ushort vendorId = 0, ushort productId = 0) { Assert.Equal(0x0ecb, vendorId); Assert.Equal(0, productId); Interlocked.Increment(ref Enumerations); return Infos; }
    public IHidDevice OpenPath(byte[] path) { Interlocked.Increment(ref OpenAttempts); if (OpenError is { } e) throw e; Assert.Contains(Infos, d => d.Path.SequenceEqual(path)); Interlocked.Increment(ref Opens); return new Device(this); }
    public void Send(params byte[][] frames) { Idle.Reset(); foreach (var frame in frames) queue.Add(frame); }
    public async Task Settle() => Assert.True(await Task.Run(() => Idle.Wait(TimeSpan.FromSeconds(3))), "Passive worker did not drain its fake queue.");
    private sealed class Device(JblQueueTransport owner) : IHidDevice
    {
        private bool disposed;
        public byte[] Read(int length, int timeoutMilliseconds)
        {
            Assert.False(disposed); Assert.Equal(64, length); Assert.Equal(250, timeoutMilliseconds); owner.ReadThreads.Add(Environment.CurrentManagedThreadId); if (owner.ReadError is { } error) throw error;
            if (owner.queue.TryTake(out var immediate)) { owner.AfterDataRead?.Invoke(); return immediate; }
            owner.Idle.Set(); if (owner.queue.TryTake(out var delayed, 10)) { owner.AfterDataRead?.Invoke(); return delayed; } return [];
        }
        public int Write(ReadOnlySpan<byte> report) => throw new InvalidOperationException("JBL passive source NEVER writes.");
        public int SendFeatureReport(ReadOnlySpan<byte> report) => throw new InvalidOperationException("JBL passive source NEVER sends feature reports.");
        public byte[] GetFeatureReport(byte reportId, int length) => throw new InvalidOperationException("JBL passive source NEVER gets feature reports.");
        public void SetNonBlocking(bool value) => throw new InvalidOperationException("JBL source never changes blocking mode.");
        public byte[]? GetReportDescriptor(int maximumLength = 4096) => throw new NotSupportedException("JBL passive source never queries report descriptors.");
        public HidReportLengths? GetReportLengths() => throw new NotSupportedException("JBL passive source never queries report lengths.");
        public void Dispose() { Assert.False(disposed); disposed = true; Interlocked.Increment(ref owner.Closes); }
    }
}
internal sealed class JblUnitReader(int? level = null, bool? power = null, bool alive = true) : IJblReader
{
    private JblReaderTake pending = new(level, power, []);
    private readonly TaskCompletionSource completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public bool Alive { get; private set; } = alive;
    public Task Completion => completion.Task;
    public int Takes, Restores, Stops, Disposals, Waits;
    public Action? AfterTake, AfterStop;
    public JblReaderTake Take() { Takes++; var result = pending; pending = new(null, null, []); AfterTake?.Invoke(); return result; }
    public void Restore(JblReaderTake before) { Restores++; pending = new(pending.Level ?? before.Level, pending.Power ?? before.Power, [.. before.Lines, .. pending.Lines]); }
    public Task WaitHeardAsync(TimeSpan timeout, CancellationToken token = default) { token.ThrowIfCancellationRequested(); Waits++; return Task.CompletedTask; }
    public void Stop() { Stops++; Alive = false; completion.TrySetResult(); AfterStop?.Invoke(); }
    public void Dispose() { Disposals++; Stop(); }
}
