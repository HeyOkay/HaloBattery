using HaloBattery.Core.Providers.Generic;
using HaloBattery.Core.Transport;

namespace HaloBattery.Core.Providers.Vendors;

// New Stage3C providers only. Python enumeration carries immutable report
// lengths; HidDeviceInfo does not. Adapt those fields with the already accepted
// desired-access-zero reader, once per exact path per transaction. No data HID
// handle, commands or shared metadata/transport changes are introduced.
internal static class VendorMouseQueryCaps
{
    public static HidReportLengths? Get(IGenericHidReportCaps reader, HidDeviceInfo info, Dictionary<string, HidReportLengths?> snapshot, CancellationToken token)
    {
        token.ThrowIfCancellationRequested(); string key = Convert.ToHexString(info.Path);
        if (snapshot.TryGetValue(key, out var value)) return value;
        try { value = reader.Get(info.Path); } catch (Exception e) when (e is not OperationCanceledException) { value = null; }
        token.ThrowIfCancellationRequested(); snapshot[key] = value; return value;
    }
}
