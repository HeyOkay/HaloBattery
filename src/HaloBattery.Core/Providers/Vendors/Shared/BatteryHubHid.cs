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

    // Python reads hidapi's enumeration length with `d.get(field) or REPORT_LEN`: a
    // missing or zero length passes. HidDeviceInfo carries none, so the accepted
    // zero-access metadata reader stands in for hidapi's field, once per path.
    public static int? Length(IGenericHidReportCaps? caps, HidDeviceInfo info, Func<HidReportLengths, int> field,
        Dictionary<string, HidReportLengths?> snapshot, CancellationToken token)
    {
        if (caps is null) return null;
        var lengths = VendorMouseQueryCaps.Get(caps, info, snapshot, token);
        return lengths is null || field(lengths) == 0 ? null : field(lengths);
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
