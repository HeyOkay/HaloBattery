using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Core.Transport;

namespace HaloBattery.Core.Providers.Generic;

/// <summary>Read-only collection metadata, separate from HID command/data handles.</summary>
public interface IGenericHidReportCaps
{
    HidReportLengths? Get(byte[] path);
}

/// <summary>Reuse the accepted desired-access-zero Windows metadata implementation.
/// No vendor polling, commands or guessed opaque hidapi-handle offsets are used.</summary>
internal sealed class GenericWindowsReportCaps : IGenericHidReportCaps
{
    private readonly WLmouseWindowsReportCaps reader = new();
    public HidReportLengths? Get(byte[] path) => reader.GetReportLengths(path);
}

public sealed record GenericHidModel(string Key, string Name, bool Cable, bool AllowFull, string Exchange);
