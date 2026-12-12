namespace HaloBattery.Core.Abstractions;

/// <summary>Optional per-provider refresh metadata from halo/polling.py (`refresh_interval`, #604).
/// A provider that sets it asks for one extra poll of itself that many seconds after each successful
/// poll, so a receiver whose device was power cycled is re-read without waiting for the normal
/// interval (USB hotplug cannot report it: the receiver stays plugged in). The coordinator reads it
/// after the poll returns, outside its lock; only finite values in 2.5..60 seconds are honoured,
/// anything else (null, NaN, infinity, 0, 1, out of range) schedules nothing.</summary>
public interface IRefreshIntervalProvider
{
    double? RefreshInterval { get; }
}
