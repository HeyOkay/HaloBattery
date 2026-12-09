using HaloBattery.Core.Transport;

namespace HaloBattery.Tests.Golden;

public enum HidReplayOperation
{
    Enumerate,
    OpenPath,
    Write,
    SendFeatureReport,
    GetFeatureReport,
    Read,
    SetNonBlocking,
    GetReportDescriptor,
    GetReportLengths,
    Close,
    // compx.set_output_query (#571): the SET_REPORT channel; its reads are Read steps and
    // its close a Close step on the same DeviceId.
    OpenOutputReportChannel,
    SetOutputReport
}

/// <summary>Normalized steps supplied by an explicit fixture adapter, never guessed from provider names.</summary>
public sealed record HidReplayStep(HidReplayOperation Operation)
{
    public string DeviceId { get; init; } = "device";
    public byte[]? Request { get; init; }
    public byte[]? Response { get; init; }
    public int? Result { get; init; }
    public int? Length { get; init; }
    public int? TimeoutMilliseconds { get; init; }
    public byte? ReportId { get; init; }
    public bool? NonBlocking { get; init; }
    public ushort VendorId { get; init; }
    public ushort ProductId { get; init; }
    public IReadOnlyList<HidDeviceInfo> Devices { get; init; } = [];
    public HidReportLengths? ReportLengths { get; init; }
    public Exception? Failure { get; init; }
}

public sealed class GoldenTransportException(string pythonExceptionType) : IOException("Recorded Python transport error: " + pythonExceptionType)
{
    public string PythonExceptionType { get; } = pythonExceptionType;
}

/// <summary>One strict global I/O order across all handles; mismatches do not consume expected steps.</summary>
public sealed class MockHidTransport : IHidTransport
{
    private readonly object gate = new();
    private readonly Queue<HidReplayStep> steps;
    private readonly HashSet<string> opened = new(StringComparer.Ordinal);
    private int consumed;
    public MockHidTransport(IEnumerable<HidReplayStep> steps) => this.steps = new(steps.Select(step => step with { Request = step.Request?.ToArray(), Response = step.Response?.ToArray(), Devices = step.Devices.Select(device => device with { Path = device.Path.ToArray() }).ToArray() }));
    public int Consumed
    {
        get
        {
            lock (gate)
            {
                return consumed;
            }
        }
    }

    public IReadOnlyList<HidDeviceInfo> Enumerate(ushort vendorId = 0, ushort productId = 0)
    {
        var step = Take(HidReplayOperation.Enumerate, expected => expected.VendorId == vendorId && expected.ProductId == productId);
        ThrowFailure(step);
        return step.Devices.Select(device => device with { Path = device.Path.ToArray() }).ToArray();
    }

    public IHidDevice OpenPath(byte[] path)
    {
        ArgumentNullException.ThrowIfNull(path);
        lock (gate)
        {
            var step = Take(HidReplayOperation.OpenPath, expected => Same(expected.Request, path) && !opened.Contains(expected.DeviceId));
            ThrowFailure(step);
            opened.Add(step.DeviceId);
            return new Device(this, step.DeviceId);
        }
    }

    /// <summary>A step with Result 0 scripts a transport without the SET_REPORT path (null).</summary>
    public IHidOutputReportChannel? OpenOutputReportChannel(byte[] path)
    {
        ArgumentNullException.ThrowIfNull(path);
        lock (gate)
        {
            var step = Take(HidReplayOperation.OpenOutputReportChannel, expected => Same(expected.Request, path) && !opened.Contains(expected.DeviceId));
            ThrowFailure(step);
            if (step.Result == 0)
            {
                return null;
            }

            opened.Add(step.DeviceId);
            return new Device(this, step.DeviceId);
        }
    }

    public void AssertComplete()
    {
        lock (gate)
        {
            if (steps.Count != 0)
            {
                throw new InvalidOperationException($"{steps.Count} expected HID step(s) remain after {consumed} calls.");
            }

            if (opened.Count != 0)
            {
                throw new InvalidOperationException("HID handles were not disposed: " + string.Join(", ", opened));
            }
        }
    }

    private HidReplayStep Take(HidReplayOperation operation, Func<HidReplayStep, bool> matches)
    {
        lock (gate)
        {
            if (!steps.TryPeek(out var expected))
            {
                throw new InvalidOperationException($"Unexpected HID {operation} after {consumed} calls.");
            }

            if (expected.Operation != operation || !matches(expected))
            {
                throw new InvalidOperationException($"HID step {consumed}: expected {expected.Operation} on {expected.DeviceId}, got {operation} with different operation/arguments.");
            }

            steps.Dequeue();
            consumed++;
            return expected;
        }
    }

    private static bool Same(byte[]? expected, ReadOnlySpan<byte> actual) => expected is not null && actual.SequenceEqual(expected);
    private static void ThrowFailure(HidReplayStep step)
    {
        if (step.Failure is not null)
        {
            throw step.Failure;
        }
    }

    private static void ValidateLength(int length)
    {
        if (length is < 1 or > 32768)
        {
            throw new ArgumentOutOfRangeException(nameof(length));
        }
    }

    private sealed class Device(MockHidTransport transport, string id) : IHidDevice, IHidOutputReportChannel
    {
        private bool disposed;
        private HidReplayStep Step(HidReplayOperation operation, Func<HidReplayStep, bool>? matches = null)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            return transport.Take(operation, step => step.DeviceId == id && (matches?.Invoke(step) ?? true));
        }

        public int Write(ReadOnlySpan<byte> report) => WriteReport(HidReplayOperation.Write, report);
        public int SendFeatureReport(ReadOnlySpan<byte> report) => WriteReport(HidReplayOperation.SendFeatureReport, report);
        public bool SetOutputReport(ReadOnlySpan<byte> report) => WriteReport(HidReplayOperation.SetOutputReport, report) != 0;
        private int WriteReport(HidReplayOperation operation, ReadOnlySpan<byte> report)
        {
            ValidateLength(report.Length);
            var request = report.ToArray(); // Span cannot be captured; compare every byte, including report ID 0.
            var step = Step(operation, expected => Same(expected.Request, request));
            ThrowFailure(step);
            return step.Result ?? throw new InvalidDataException("Write replay requires an explicit result, including short writes.");
        }

        public byte[] GetFeatureReport(byte reportId, int length)
        {
            ValidateLength(length);
            return Bytes(Step(HidReplayOperation.GetFeatureReport, expected => expected.ReportId == reportId && expected.Length == length), length);
        }

        public byte[] Read(int length, int timeoutMilliseconds)
        {
            ValidateLength(length);
            ArgumentOutOfRangeException.ThrowIfNegative(timeoutMilliseconds);
            return Bytes(Step(HidReplayOperation.Read, expected => expected.Length == length && expected.TimeoutMilliseconds == timeoutMilliseconds), length);
        }

        public void SetNonBlocking(bool nonBlocking) => ThrowFailure(Step(HidReplayOperation.SetNonBlocking, expected => expected.NonBlocking == nonBlocking));
        public byte[]? GetReportDescriptor(int maximumLength = 4096)
        {
            ValidateLength(maximumLength);
            var step = Step(HidReplayOperation.GetReportDescriptor, expected => expected.Length == maximumLength);
            ThrowFailure(step);
            return step.Response is null ? null : Bytes(step, maximumLength);
        }

        public HidReportLengths? GetReportLengths()
        {
            var step = Step(HidReplayOperation.GetReportLengths);
            ThrowFailure(step);
            return step.ReportLengths;
        }

        public void Dispose()
        {
            if (disposed)
            {
                return;
            }

            var step = Step(HidReplayOperation.Close);
            disposed = true;
            lock (transport.gate)
            {
                transport.opened.Remove(id);
            }

            ThrowFailure(step);
        }

        private static byte[] Bytes(HidReplayStep step, int maximumLength)
        {
            ThrowFailure(step);
            var response = step.Response ?? throw new InvalidDataException("Read replay requires bytes; use [] for a timeout.");
            if (response.Length > maximumLength)
            {
                throw new InvalidDataException("Replay exceeds the requested HID buffer.");
            }

            return response.ToArray();
        }
    }
}
