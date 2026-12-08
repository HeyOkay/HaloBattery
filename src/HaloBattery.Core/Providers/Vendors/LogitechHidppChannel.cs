using System.Text;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Transport;

namespace HaloBattery.Core.Providers.Vendors;

/// <summary>Read-only HID++ requests; correlate every reply with slot, feature and rotating software ID.</summary>
public class LogitechHidppChannel(IHidDevice longDevice, IHidDevice? shortDevice = null, IClock? clock = null,
    IHidTransport? transport = null, byte[]? alternatePath = null) : IDisposable
{
    private readonly IClock clock = clock ?? new SystemClock();
    private readonly List<IHidDevice> devices = shortDevice is null ? [longDevice] : [longDevice, shortDevice];
    private IHidDevice? alternate;
    private byte[]? alternatePath = alternatePath;
    private int softwareId;
    private bool disposed;
    public bool Error { get; protected set; }
    public int ErrorCode { get; protected set; }
    public bool HasShort => devices.Count > 1;
    public static LogitechHidppChannel Open(IHidTransport transport, byte[]? shortPath, byte[] longPath, byte[]? alternatePath, IClock clock)
    {
        var longDevice = transport.OpenPath(longPath);
        try
        {
            longDevice.SetNonBlocking(true);
            IHidDevice? shortDevice = null;
            if (shortPath is not null)
            {
                try { shortDevice = transport.OpenPath(shortPath); shortDevice.SetNonBlocking(true); }
                catch (Exception error) when (error is IOException or ArgumentException) { Close(shortDevice); shortDevice = null; }
            }
            return new(longDevice, shortDevice, clock, transport, alternatePath);
        }
        catch { Close(longDevice); throw; }
    }
    public virtual async Task<byte[]?> RequestAsync(int index, int feature, int function, byte[]? parameters = null, double timeout = LogitechProvider.Timeout, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Error = false; ErrorCode = 0;
        softwareId = (softwareId + 1) % 6;
        int fn = function << 4 | 0x0a + softwareId;
        byte[] request = new byte[20]; request[0] = 0x11; request[1] = (byte)index; request[2] = (byte)feature; request[3] = (byte)fn;
        if (parameters is not null) parameters.CopyTo(request, 4);
        longDevice.Write(request);
        double end = clock.UnixSeconds + timeout;
        while (clock.UnixSeconds < end)
        {
            cancellationToken.ThrowIfCancellationRequested();
            foreach (var device in devices)
            {
                var report = device.Read(64, 0);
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
        devices[1].Write([(byte)0x10, (byte)index, 0x81, (byte)register, 0, 0, 0]);
        double end = clock.UnixSeconds + timeout;
        while (clock.UnixSeconds < end)
        {
            cancellationToken.ThrowIfCancellationRequested();
            foreach (var device in devices)
            {
                var report = device.Read(64, 0);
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
        if (alternatePath is not null && alternate is null && transport is not null)
        {
            try { alternate = transport.OpenPath(alternatePath); alternate.SetNonBlocking(true); }
            catch (Exception error) when (error is IOException or ArgumentException) { Close(alternate); alternate = null; alternatePath = null; }
        }
        IHidDevice[] handles = alternate is null ? [longDevice] : [longDevice, alternate];
        byte[] request = new byte[20]; request[0] = 0x11; request[1] = (byte)index; request[2] = 5; request[3] = (byte)register;
        foreach (var handle in handles) handle.Write(request);
        double end = clock.UnixSeconds + timeout;
        while (clock.UnixSeconds < end)
        {
            cancellationToken.ThrowIfCancellationRequested();
            foreach (var handle in handles)
            {
                var report = handle.Read(64, 0);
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
    private static void Close(IHidDevice? device) { try { device?.Dispose(); } catch (Exception error) when (error is not OperationCanceledException) { } }
    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        foreach (var device in devices) Close(device);
        Close(alternate);
        GC.SuppressFinalize(this);
    }
}
