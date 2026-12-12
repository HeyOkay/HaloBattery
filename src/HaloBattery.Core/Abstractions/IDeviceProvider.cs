namespace HaloBattery.Core.Abstractions;

public interface IDeviceProvider
{
    string Name { get; }
    Task<IReadOnlyList<DeviceStatus>> PollAsync(CancellationToken cancellationToken = default);
    IReadOnlyList<string> Diagnostics { get; }
    // Cached metadata from the last successful poll; this accessor must never do I/O.
    IReadOnlyDictionary<string, string> LegacyKeyAliases =>
        System.Collections.ObjectModel.ReadOnlyDictionary<string, string>.Empty;
}
