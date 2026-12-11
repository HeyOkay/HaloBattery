using System.ComponentModel;
using HaloBattery.Core.Providers.Generic;
using HaloBattery.Core.Transport;

namespace HaloBattery.Core.Providers.Vendors.Shared;

// Shared plumbing for the BatteryHub-sourced readers ported from Python #576/#577
// (crociris, scyrox, semico, niceboy, evga, piao). No commands live here.
internal static class BatteryHubHid
{
    // Python's (OSError, IOError, ValueError) query handlers.
    public static bool IsIo(Exception e) => e is IOException or ArgumentException or Win32Exception;

    // The collection filter for every BatteryHub port: a report length Windows could not tell
    // (no caps source, or a failed lookup, retried after HidReportLengthLookup.RetrySeconds) is
    // accepted; a length Windows did report is refused only when it is too short to carry the
    // bytes the exchange needs. A longer report is fine - an unnumbered 64-byte report is 65
    // bytes to Windows, so an exact-length check refused the very collection it was written
    // for. Python checks hidapi's enumeration fields, which hidapi 0.15 on Windows leaves out,
    // so it never refuses anything; this deliberately keeps a check where Windows does know.
    public static bool Fits(IGenericHidReportCaps? caps, HidDeviceInfo info, HidReportField field, int minimum, CancellationToken token)
    {
        if (caps is null) return true;
        token.ThrowIfCancellationRequested();
        bool fits = HidReportLengthLookup.For(caps).LengthAtLeast(info.Path, field, minimum);
        token.ThrowIfCancellationRequested();
        return fits;
    }

    public static IGenericHidReportCaps? DefaultCaps(IHidTransport transport) =>
        transport is HidApiNative or HidEnumerationCache ? new GenericWindowsReportCaps() : null;

    // cython-hidapi write/send_feature_report return -1 instead of raising; the Python
    // readers ignore that result. HidApiNative raises instead, so map it back.
    public static int Write(IHidDevice device, ReadOnlySpan<byte> report, bool nativeWriteErrorsAsNegative)
    {
        try { return device.Write(report); }
        catch (IOException) when (nativeWriteErrorsAsNegative) { return -1; }
    }

    public static int SendFeature(IHidDevice device, ReadOnlySpan<byte> report, bool nativeWriteErrorsAsNegative)
    {
        try { return device.SendFeatureReport(report); }
        catch (IOException) when (nativeWriteErrorsAsNegative) { return -1; }
    }

    public static void Close(IHidDevice device)
    {
        try { device.Dispose(); } catch (Exception e) when (e is not OperationCanceledException) { }
    }
}
