using System.Text;

namespace HaloBattery.Core.Providers.Vendors;

/// <summary>Activity metadata only. Implementations never read key contents or write HID reports.</summary>
public interface IKeyboardActivityGate : IDisposable
{
    void Configure(IEnumerable<byte[]> paths);
    bool Start(CancellationToken cancellationToken = default);
    bool Active();
    void Hold(double seconds);
    event Action? Wake;
    /// <summary>Monotonic time of the last key press on the configured paths, or null when none was seen since they
    /// were configured. Only the Lofree Hyzen's idle sleep check reads it (#943); a gate that doesn't track it says null.</summary>
    double? LastActivity => null;
    void Close();
}

public interface IKeyboardActivityListener : IDisposable
{
    bool Start(Action<int, string> observe, CancellationToken cancellationToken = default);
    void Close();
}

/// <summary>Direct port of providers/atk_activity.py: keyboard path, monotonic activity,
/// ten-second active window, thirty-second wake floor and five-minute successful-read hold.
/// No input payload, key code, text or HID data handle is owned here.</summary>
public sealed class KeyboardActivityGate : IKeyboardActivityGate
{
    public const double ActiveWindow = 10, Refresh = 300, Retry = 30;
    private readonly object stateLock = new();
    private readonly Func<double> monotonic;
    private readonly IKeyboardActivityListener listener;
    private HashSet<string> paths = new(StringComparer.Ordinal);
    private double? last, nextWake;
    private bool disposed;
    public event Action? Wake;

    public KeyboardActivityGate(Func<double>? monotonicSeconds = null, IKeyboardActivityListener? listener = null)
    {
        monotonic = monotonicSeconds ?? (() => System.Diagnostics.Stopwatch.GetTimestamp() / (double)System.Diagnostics.Stopwatch.Frequency);
        this.listener = listener ?? SharedKeyboardActivityHub.Default.CreateListener();
    }
    public double? LastActivity { get { lock (stateLock) return last; } }
    public double? NextWake { get { lock (stateLock) return nextWake; } }
    public IReadOnlySet<string> Paths { get { lock (stateLock) return new HashSet<string>(paths, StringComparer.Ordinal); } }
    public static string Normalize(string? path)
    {
        string value = (path ?? "None").ToLowerInvariant();
        int suffix = value.IndexOf("#{", StringComparison.Ordinal);
        return suffix < 0 ? value : value[..suffix];
    }
    public static string Normalize(byte[] path) => Normalize(Encoding.UTF8.GetString(path));
    public void Configure(IEnumerable<byte[]> paths) => Configure(paths.Select(Normalize));
    public void Configure(IEnumerable<string> paths)
    {
        var next = paths.Select(Normalize).ToHashSet(StringComparer.Ordinal);
        lock (stateLock)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            if (this.paths.SetEquals(next)) return;
            this.paths = next; last = null; nextWake = null;
        }
    }
    public void Observe(int kind, byte[] path) => Observe(kind, Encoding.UTF8.GetString(path));
    public void Observe(int kind, string? path)
    {
        bool due;
        lock (stateLock)
        {
            if (disposed || kind != 1 || !paths.Contains(Normalize(path))) return;
            double now = monotonic(); last = now;
            due = nextWake is null || now >= nextWake;
            if (due) nextWake = now + Retry;
        }
        // Never hold the state lock while signaling the existing provider lease.
        if (due) Wake?.Invoke();
    }
    public void Hold(double seconds)
    {
        lock (stateLock) { ObjectDisposedException.ThrowIf(disposed, this); nextWake = monotonic() + seconds; }
    }
    public bool Active()
    {
        lock (stateLock)
        {
            if (disposed || last is not double observed) return false;
            double age = monotonic() - observed;
            return age >= 0 && age < ActiveWindow;
        }
    }
    public bool Start(CancellationToken cancellationToken = default)
    {
        lock (stateLock) ObjectDisposedException.ThrowIf(disposed, this);
        cancellationToken.ThrowIfCancellationRequested();
        return listener.Start((kind, path) => Observe(kind, path), cancellationToken);
    }
    // Like Python close(), stopping the listener does not discard its activity state.
    public void Close() => listener.Close();
    public void Dispose()
    {
        lock (stateLock) { if (disposed) return; disposed = true; }
        listener.Dispose();
    }
}

public readonly record struct KeyboardRawInputHeader(uint Kind, nint Device);
public interface IKeyboardRawInputHeaderApi
{
    bool ReadHeader(nint input, uint command, out KeyboardRawInputHeader header);
    string? DeviceName(nint device, uint command);
}

/// <summary>Injectable two-call Win32 boundary: RID_HEADER then RIDI_DEVICENAME.
/// There is deliberately no API accepting RID_INPUT or a keyboard-data buffer.</summary>
public sealed class KeyboardRawInputHeaderReader(IKeyboardRawInputHeaderApi api)
{
    public const uint HeaderCommand = 0x10000005, DeviceNameCommand = 0x20000007;
    public bool Dispatch(nint input, Action<int, string> observe)
    {
        if (!api.ReadHeader(input, HeaderCommand, out var header) || header.Kind != 1) return false;
        string? path = api.DeviceName(header.Device, DeviceNameCommand);
        if (string.IsNullOrEmpty(path)) return false;
        observe(1, path);
        return true;
    }
}
