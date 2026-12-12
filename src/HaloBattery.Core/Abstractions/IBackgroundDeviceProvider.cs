namespace HaloBattery.Core.Abstractions;

/// <summary>One actual provider publication. Presentation changes may carry no new measurements.</summary>
public sealed record BackgroundDeviceUpdate(IReadOnlyList<DeviceStatus> Statuses, IReadOnlySet<string> FreshKeys, bool IsSnapshot = true);

/// <summary>Optional long-lived source. Construction never starts it; the coordinator owns its lease.</summary>
public interface IBackgroundDeviceProvider : IDeviceProvider
{
    Task WatchAsync(Action<BackgroundDeviceUpdate> publish, CancellationToken cancellationToken);
    // Must exceed the normal interval between actual snapshots; no UI timer is required.
    TimeSpan BackgroundStallTimeout => TimeSpan.FromMinutes(3);
    // Must only signal the existing session; do not perform I/O or start another reader here.
    void RequestBackgroundRefresh() { }
}
