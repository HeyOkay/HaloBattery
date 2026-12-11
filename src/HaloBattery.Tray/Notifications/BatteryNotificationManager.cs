using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Localization;

namespace HaloBattery.Tray.Notifications;

public interface IUserNotificationState { bool FullscreenAppRunning(); }
public sealed record BatteryNotification(string DeviceKey, string Kind, string Title, string Text);
public sealed record NotificationOptions(
    int Low = 20, bool FullAlert = true, bool Notify = true, bool QuietFullscreen = true,
    string Language = "en", Func<DeviceStatus, int>? LowFor = null,
    Func<DeviceStatus, string>? DisplayName = null);

/// <summary>Single-owner policy, called by the Tray message thread. Port of check_alert,
/// check_full, notify and flush_held in halo_battery.pyw. No OS or hardware side effects.</summary>
public sealed class BatteryNotificationManager(IUserNotificationState userState,
    Action<BatteryNotification> deliver, Localizer? localizer = null)
{
    private readonly Localizer localizer = localizer ?? new();
    private readonly Dictionary<string, bool> alerted = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> full = new(StringComparer.Ordinal);
    private readonly Dictionary<string, DeviceStatus> latest = new(StringComparer.Ordinal);
    private readonly Dictionary<(string Key, string Kind), DeviceStatus> held = [];
    public int HeldCount => held.Count;

    public void Observe(DeviceStatus status)
    {
        latest[status.Key] = status;
        if (!status.Online || status.PollingStale || status.PollingPaused) full.Remove(status.Key);
    }

    public void Process(DeviceStatus status, NotificationOptions options)
    {
        Observe(status);
        if (!status.Online || status.PollingStale)
        {
            full.Remove(status.Key);
            return;
        }
        if (status.PollingPaused || status.Level is not int level || level is < 0 or > 100 || !status.ChargingKnown)
            return;
        int low = Math.Clamp(options.LowFor?.Invoke(status) ?? options.Low, 0, 100);
        if (low > 0)
        {
            if (status.Charging || level > low + 5)
                alerted[status.Key] = false;
            else if (level <= low && !alerted.GetValueOrDefault(status.Key))
            {
                alerted[status.Key] = true;
                Emit(status, "low", options);
            }
        }
        string? previous = full.GetValueOrDefault(status.Key);
        // check_full (#569): a provider's own charged flag counts as full below 100 %.
        bool isFull = status.Full || level >= 100;
        if (isFull && previous == "charging" && options.FullAlert)
            Emit(status, "full", options);
        if (isFull) full[status.Key] = "full";
        else if (!status.Charging) full[status.Key] = "idle";
        else if (!(previous == "full" && level >= 95)) full[status.Key] = "charging";
    }

    private void Emit(DeviceStatus status, string kind, NotificationOptions options)
    {
        if (!options.Notify) return;
        if (options.QuietFullscreen && userState.FullscreenAppRunning())
        {
            held[(status.Key, kind)] = status;
            return;
        }
        string name = options.DisplayName?.Invoke(status) ?? status.Name;
        var parameters = new Dictionary<string, object?> { ["name"] = name, ["level"] = status.Level };
        string textKey = kind == "full" ? "notification.full" :
            status.Approx.Length > 0 ? "notification.low_approx" : "notification.low";
        deliver(new(status.Key, kind, localizer.Translate($"notification.{kind}_title", options.Language),
            localizer.Translate(textKey, options.Language, parameters: parameters)));
    }

    public void FlushHeld(NotificationOptions options)
    {
        if (options.QuietFullscreen && userState.FullscreenAppRunning()) return;
        var pending = held.ToArray();
        held.Clear();
        foreach (var ((key, kind), status) in pending)
        {
            if (kind == "low" && latest.TryGetValue(key, out var current) &&
                (!current.ChargingKnown || current.Charging ||
                 (current.Level is int level && level > (options.LowFor?.Invoke(current) ?? options.Low)))) continue;
            Emit(status, kind, options);
        }
    }

    // Source low_override re-arms only low alerts; full-charge continuity is independent.
    public void ResetLow(string key) => alerted.Remove(key);

    // Missing/stale observations must break full-charge continuity, including sleep.
    public void BreakChargeContinuity(string key) => full.Remove(key);
    public void ResetContinuity() => full.Clear();
    public void Forget(string key)
    {
        full.Remove(key); alerted.Remove(key); latest.Remove(key);
        held.Remove((key, "low")); held.Remove((key, "full"));
    }
}
