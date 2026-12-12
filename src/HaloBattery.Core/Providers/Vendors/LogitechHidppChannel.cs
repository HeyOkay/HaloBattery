using System.Text;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Transport;

namespace HaloBattery.Core.Providers.Vendors;

/// <summary>Read-only HID++ requests; correlate every reply with slot, feature and rotating software ID.</summary>
/// <remarks>Every HID operation goes through <see cref="Call{T}"/> (providers/logitech.py _Channel._call,
/// #653): a failure is recorded in <see cref="IoErrors"/> with the operation, the collection and the
/// exception type only - never a HID path, serial, device name or exception text - and rethrown.
/// A write that sends fewer bytes than asked is a failure.</remarks>
public class LogitechHidppChannel(IHidDevice longDevice, IHidDevice? shortDevice = null, IClock? clock = null,
    IHidTransport? transport = null, byte[]? alternatePath = null, List<string>? ioErrors = null) : IDisposable
{
    private readonly IClock clock = clock ?? new SystemClock();
    private readonly List<IHidDevice> devices = shortDevice is null ? [longDevice] : [longDevice, shortDevice];
    private readonly List<string> ioErrors = ioErrors ?? [];
    private IHidDevice? alternate;
    // Python keeps self.alt set to the hid.device whose open failed; the next write to it fails.
    private bool alternateUnopened;
    private byte[]? alternatePath = alternatePath;
    private int softwareId;
    private bool disposed;
    public bool Error { get; protected set; }
    public int ErrorCode { get; protected set; }
    public bool HasShort => devices.Count > 1;
    /// <summary>The sanitized I/O failures of this receiver, in order.</summary>
    public IReadOnlyList<string> IoErrors => ioErrors;
    public static LogitechHidppChannel Open(IHidTransport transport, byte[]? shortPath, byte[] longPath, byte[]? alternatePath, IClock clock, List<string>? ioErrors = null)
    {
        ioErrors ??= [];
        var longDevice = Call(ioErrors, "long", "open_path", () => transport.OpenPath(longPath));
        var opened = new List<IHidDevice> { longDevice };
        try
        {
            Call(ioErrors, "long", "set_nonblocking", () => { longDevice.SetNonBlocking(true); return 0; });
            IHidDevice? shortDevice = null;
            if (shortPath is { Length: > 0 }) // a receiver sends its error replies as short reports
            {
                shortDevice = Call(ioErrors, "short", "open_path", () => transport.OpenPath(shortPath));
                opened.Add(shortDevice);
                Call(ioErrors, "short", "set_nonblocking", () => { shortDevice.SetNonBlocking(true); return 0; });
            }
            return new(longDevice, shortDevice, clock, transport, alternatePath, ioErrors);
        }
        catch
        {
            CloseAll(opened, ioErrors, longDevice, null);
            throw;
        }
    }
    private static T Call<T>(List<string> ioErrors, string collection, string operation, Func<T> action)
    {
        try { return action(); }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            ioErrors.Add($"{operation} collection={collection} {error.GetType().Name} errno={Errno(error)}");
            throw;
        }
    }
    /// <summary>The native error number when the exception carries one; never its text.</summary>
    public static string Errno(Exception error) => error is System.ComponentModel.Win32Exception native ? native.NativeErrorCode.ToString(System.Globalization.CultureInfo.InvariantCulture) : "None";
    private string Collection(IHidDevice device) => ReferenceEquals(device, longDevice) ? "long" : ReferenceEquals(device, alternate) ? "alternate" : "short";
    private void WriteAll(IHidDevice device, byte[] report, string? collection = null) => Call(ioErrors, collection ?? Collection(device), "write", () =>
    {
        int written = device.Write(report);
        if (written < report.Length) throw new IOException("incomplete HID write");
        return written;
    });
    private byte[] Read(IHidDevice device) => Call(ioErrors, Collection(device), "read", () => device.Read(64, 0));
    public virtual async Task<byte[]?> RequestAsync(int index, int feature, int function, byte[]? parameters = null, double timeout = LogitechProvider.Timeout, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Error = false; ErrorCode = 0;
        softwareId = (softwareId + 1) % 6;
        int fn = function << 4 | 0x0a + softwareId;
        byte[] request = new byte[20]; request[0] = 0x11; request[1] = (byte)index; request[2] = (byte)feature; request[3] = (byte)fn;
        if (parameters is not null) parameters.CopyTo(request, 4);
        WriteAll(longDevice, request);
        double end = clock.UnixSeconds + timeout;
        while (clock.UnixSeconds < end)
        {
            cancellationToken.ThrowIfCancellationRequested();
            foreach (var device in devices)
            {
                var report = Read(device);
                if (report.Length < 4 || report[1] != index) continue;
                if (report[2] is 0x8f or 0xff && report.Length >= 6 && report[3] == feature && report[4] == fn) { Error = true; ErrorCode = report[5]; return null; }
                if (report[2] == feature && report[3] == fn && report.Length >= 7) return report[4..];
            }
            await clock.DelayAsync(TimeSpan.FromMilliseconds(5), cancellationToken).ConfigureAwait(false);
        }
        return null;
    }
    public virtual async Task<byte[]?> ReadRegisterAsync(int index, int register, double timeout = LogitechProvider.Timeout, CancellationToken cancellationToken = default)
    {
        if (!HasShort) return null;
        cancellationToken.ThrowIfCancellationRequested();
        Error = false; ErrorCode = 0;
        WriteAll(devices[1], [(byte)0x10, (byte)index, 0x81, (byte)register, 0, 0, 0]);
        double end = clock.UnixSeconds + timeout;
        while (clock.UnixSeconds < end)
        {
            cancellationToken.ThrowIfCancellationRequested();
            foreach (var device in devices)
            {
                var report = Read(device);
                if (report.Length < 4 || report[1] != index) continue;
                if (report[2] is 0x8f or 0xff && report.Length >= 6 && report[3] == 0x81 && report[4] == register) { Error = true; ErrorCode = report[5]; return null; }
                if (report[2] == 0x81 && report[3] == register && report.Length >= 7) return report[4..];
            }
            await clock.DelayAsync(TimeSpan.FromMilliseconds(5), cancellationToken).ConfigureAwait(false);
        }
        return null;
    }
    public virtual async Task<byte[]?> ReadHeadsetRegisterAsync(int index, int register, double timeout = LogitechProvider.Timeout, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Error = false; ErrorCode = 0;
        if (alternatePath is not null && alternate is null && !alternateUnopened && transport is not null)
        {
            // An alternate collection that does not open is recorded and left out of later
            // headset reads, as in Python; the receiver's reading is then discarded.
            try { alternate = Call(ioErrors, "alternate", "open_path", () => transport.OpenPath(alternatePath)); }
            catch (Exception error) when (error is IOException or ArgumentException or System.ComponentModel.Win32Exception) { alternateUnopened = true; alternatePath = null; }
            if (alternate is not null)
            {
                try { Call(ioErrors, "alternate", "set_nonblocking", () => { alternate.SetNonBlocking(true); return 0; }); }
                catch (Exception error) when (error is IOException or ArgumentException or System.ComponentModel.Win32Exception) { alternatePath = null; }
            }
        }
        IHidDevice[] handles = alternate is null ? [longDevice] : [longDevice, alternate];
        byte[] request = new byte[20]; request[0] = 0x11; request[1] = (byte)index; request[2] = 5; request[3] = (byte)register;
        foreach (var handle in handles) WriteAll(handle, request);
        // Python's self.alt still holds the hid.device whose open failed: writing to it fails.
        if (alternateUnopened) Call<int>(ioErrors, "alternate", "write", () => throw new ArgumentException("HID collection is not open"));
        double end = clock.UnixSeconds + timeout;
        while (clock.UnixSeconds < end)
        {
            cancellationToken.ThrowIfCancellationRequested();
            foreach (var handle in handles)
            {
                var report = Read(handle);
                if (report.Length < 4 || report[1] != index) continue;
                if (report[2] is 0x8f or 0xff) { Error = true; ErrorCode = report.Length > 5 ? report[5] : 0; continue; }
                if (report[2] == 5 && report[3] == register && report.Length >= 7) return report;
            }
            await clock.DelayAsync(TimeSpan.FromMilliseconds(5), cancellationToken).ConfigureAwait(false);
        }
        return null;
    }
    public virtual async Task<int> FeatureIndexAsync(int index, int featureId, CancellationToken cancellationToken = default)
    {
        var reply = await RequestAsync(index, 0, 0, [(byte)(featureId >> 8), (byte)featureId], cancellationToken: cancellationToken).ConfigureAwait(false);
        return reply is { Length: >= 3 } ? reply[0] : 0;
    }
    public async Task<(string Name, string Kind, string Unit)> IdentityAsync(int index, CancellationToken cancellationToken = default)
    {
        string name = "", kind = "", unit = "";
        int feature = await FeatureIndexAsync(index, 5, cancellationToken).ConfigureAwait(false);
        if (feature != 0)
        {
            var reply = await RequestAsync(index, feature, 0, cancellationToken: cancellationToken).ConfigureAwait(false);
            int length = reply is { Length: >= 3 } ? reply[0] : 0;
            List<byte> raw = [];
            while (raw.Count < length)
            {
                reply = await RequestAsync(index, feature, 1, [(byte)raw.Count], cancellationToken: cancellationToken).ConfigureAwait(false);
                if (reply is not { Length: >= 3 }) break;
                raw.AddRange(reply.Take(Math.Min(16, length - raw.Count)));
            }
            if (raw.Count == length) name = Encoding.UTF8.GetString(raw.ToArray()).Trim();
            reply = await RequestAsync(index, feature, 2, cancellationToken: cancellationToken).ConfigureAwait(false);
            if (reply is { Length: >= 3 }) kind = reply[0] switch { 0 or 2 => "keyboard", 3 or 4 or 5 => "mouse", _ => "" };
        }
        feature = await FeatureIndexAsync(index, 3, cancellationToken).ConfigureAwait(false);
        if (feature != 0)
        {
            var reply = await RequestAsync(index, feature, 0, cancellationToken: cancellationToken).ConfigureAwait(false);
            if (reply is { Length: >= 5 } && reply[1..5].Any(value => value != 0)) unit = Convert.ToHexString(reply.AsSpan(1, 4));
        }
        return (name, kind, unit);
    }
    // _Channel.close: close every handle, record each failure; a timeout is raised after all closed.
    private static void CloseAll(IEnumerable<IHidDevice> handles, List<string> ioErrors, IHidDevice longDevice, IHidDevice? alternate)
    {
        TimeoutException? timeout = null;
        foreach (var device in handles)
        {
            string collection = ReferenceEquals(device, longDevice) ? "long" : ReferenceEquals(device, alternate) ? "alternate" : "short";
            try { Call(ioErrors, collection, "close", () => { device.Dispose(); return 0; }); }
            catch (TimeoutException error) { timeout = error; }
            catch (Exception error) when (error is not OperationCanceledException) { }
        }
        if (timeout is not null) throw timeout;
    }
    /// <summary>Closes every handle once; failures land in <see cref="IoErrors"/>, a timeout is rethrown.</summary>
    public void Close()
    {
        if (disposed) return;
        disposed = true;
        CloseAll(alternate is null ? devices : [.. devices, alternate], ioErrors, longDevice, alternate);
    }
    public void Dispose()
    {
        try { Close(); }
        catch (TimeoutException) { }
        GC.SuppressFinalize(this);
    }
}
