namespace HaloBattery.Core.Abstractions;

public interface IDeviceProvider
{
    string Name { get; }
    Task<IReadOnlyList<DeviceStatus>> PollAsync(CancellationToken cancellationToken = default);
    IReadOnlyList<string> Diagnostics { get; }
}
