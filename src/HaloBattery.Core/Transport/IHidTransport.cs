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
