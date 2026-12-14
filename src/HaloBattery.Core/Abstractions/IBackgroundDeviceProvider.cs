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
    // The type was turned off, or the PC is going to sleep. A lease in flight is cancelled
    // separately; this drops what an earlier, already finished watch or one-shot poll kept,
    // so the next lease starts from nothing. Must not perform I/O.
    void ForgetReadings() { }
    // True when ForgetReadings really drops what was heard. The coordinator then also drops
    // the rows this type already published when the PC goes to sleep, so nothing heard before
    // sleep is shown after it, even before the next publication. Must not perform I/O.
    bool ForgetsReadings => false;
}
