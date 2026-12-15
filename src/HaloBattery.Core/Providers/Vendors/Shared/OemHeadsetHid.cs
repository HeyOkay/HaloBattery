using HaloBattery.Core.Providers.Generic;
using HaloBattery.Core.Transport;

namespace HaloBattery.Core.Providers.Vendors.Shared;

/// <summary>The one request / reply exchange of the 2.4 GHz OEM headset readers ported from
/// BatteryHub (XIBERIA K03S, HECATE G5 Max, ATK N9 V2): drain queued input
/// reports, write one read-only request, then hand each input report that arrives before the
/// deadline to <c>accept</c> until it returns a value. No command lives here.</summary>
internal static class OemHeadsetHid
{
    public const int ReadSliceMilliseconds = 100;

    /// <summary>False only when Windows knows the report length and it is not <paramref name="length"/>;
    /// an unknown length is accepted (hidapi 0.15 leaves it out of the enumeration).</summary>
    public static bool LengthIs(IGenericHidReportCaps? caps, HidDeviceInfo info, int length, CancellationToken token)
    {
        if (caps is null) return true;
        token.ThrowIfCancellationRequested();
        var lookup = HidReportLengthLookup.For(caps);
        bool fits = lookup.LengthIs(info.Path, HidReportField.Input, length) && lookup.LengthIs(info.Path, HidReportField.Output, length);
        token.ThrowIfCancellationRequested();
        return fits;
    }

    /// <summary>The accepted value, or null when the open, the write or every read failed or nothing
    /// acceptable arrived within <paramref name="deadlineSeconds"/> (at most <paramref name="maxReports"/> reports).</summary>
    public static T? Exchange<T>(IHidTransport transport, byte[] path, byte[] request, int readLength, double deadlineSeconds,
        int maxReports, Func<double> monotonic, Func<byte[], T?> accept, List<string> diagnostics, bool nativeWriteErrorsAsNegative,
        CancellationToken token) where T : struct
    {
        IHidDevice device;
        token.ThrowIfCancellationRequested();
        try { device = transport.OpenPath(path); }
        catch (Exception e) when (BatteryHubHid.IsIo(e)) { diagnostics.Add("  open: " + e.Message); return null; }
        try
        {
            for (int i = 0; i < 4; i++) { token.ThrowIfCancellationRequested(); if (device.Read(readLength, 20).Length == 0) break; }
            token.ThrowIfCancellationRequested();
            if (BatteryHubHid.Write(device, request, nativeWriteErrorsAsNegative) < 0) { diagnostics.Add("  write refused"); return null; }
            double deadline = monotonic() + deadlineSeconds;
            for (int reports = 0; reports < maxReports && monotonic() < deadline;)
            {
                token.ThrowIfCancellationRequested(); var reply = device.Read(readLength, ReadSliceMilliseconds); token.ThrowIfCancellationRequested();
                if (reply.Length == 0) continue;
                reports++;
                diagnostics.Add("  reply: " + VendorHid.Hex(reply, 8));
                if (accept(reply) is { } value) return value;
            }
            diagnostics.Add("  no battery reply");
            return null;
        }
        catch (Exception e) when (BatteryHubHid.IsIo(e)) { diagnostics.Add("  query: " + e.Message); return null; }
        finally { BatteryHubHid.Close(device); }
    }
}
