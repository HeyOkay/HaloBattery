namespace HaloBattery.Core.Transport;

public sealed record HidDeviceInfo(byte[] Path, ushort VendorId, ushort ProductId, string? SerialNumber, ushort ReleaseNumber, string? Manufacturer, string? Product, ushort UsagePage, ushort Usage, int InterfaceNumber)
{
    // Distinguish an old backend with no field from a backend reporting unknown/null.
    public int? BusType { get; init; }
    public bool BusTypePresent { get; init; }
}
public sealed record HidReportLengths(int Input, int Output, int Feature);
public interface IHidTransport
{
    IReadOnlyList<HidDeviceInfo> Enumerate(ushort vendorId = 0, ushort productId = 0);
    IHidDevice OpenPath(byte[] path);
    // Independent, shared, read-only HID queue. No writes or feature requests.
    Stream? OpenInputStream(byte[] path) => null;
    // providers/compx.py set_output_query (#571): HID SET_REPORT and input reads on a
    // handle opened just for that, outside hidapi. Null = this transport has no such path
    // (non-Windows, or a fake that does not script it); a failed open throws.
    IHidOutputReportChannel? OpenOutputReportChannel(byte[] path) => null;
    // #816: the device instance id of the USB device a collection belongs to (on Windows the
    // composite USB device, so every interface of one receiver gives the same value). Null =
    // unknown (non-Windows, not a USB device, the lookup failed, or a fake that doesn't script it).
    string? PhysicalParentOf(byte[] path) => null;
}

/// <summary>One collection opened for HID SET_REPORT (HidD_SetOutputReport) and overlapped
/// input reads on the same handle (providers/compx.py set_output_query, #571).</summary>
public interface IHidOutputReportChannel : IDisposable
{
    // The report includes its report ID, as IHidDevice.Write. False = refused.
    bool SetOutputReport(ReadOnlySpan<byte> report);
    // One input report. Empty = it timed out (the read was cancelled and waited for before
    // its buffers were released) or did not complete; errors throw.
    byte[] Read(int length, int timeoutMilliseconds);
}

public interface IHidDevice : IDisposable
{
    // Buffers include the report ID, including zero. Never insert/remove it in transport.
    int Write(ReadOnlySpan<byte> report);
    int SendFeatureReport(ReadOnlySpan<byte> report);
    byte[] GetFeatureReport(byte reportId, int length);
    // Empty = timeout; errors throw. Zero timeout is nonblocking, negative is refused.
    byte[] Read(int length, int timeoutMilliseconds);
    void SetNonBlocking(bool nonBlocking);
    byte[]? GetReportDescriptor(int maximumLength = 4096);
    HidReportLengths? GetReportLengths();
}
