namespace HaloBattery.Core.Abstractions;

/// <summary>Charging transitions observed by an existing device reader. Handlers run on the
/// reader thread and must return promptly. A signal updates a live row only and does not
/// establish presence, renew a poll or request another hardware read.</summary>
public interface IChargeSignalSource
{
    event Action<DeviceStatus>? ChargeChanged;
}
