using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Localization;
using HaloBattery.Core.Presentation;

namespace HaloBattery.Tray.Notifications;

public interface IUserNotificationState { bool FullscreenAppRunning(); }
public sealed record BatteryNotification(string DeviceKey, string Kind, string Title, string Text,
    BatteryToastEvent? Toast = null, bool SuppressPopup = false)
{
    public bool IsWarning => Kind is "low" or "critical";
}

// Both severities replace one another. Keep raw device identifiers out of the shell
// and fit each field within the 16-character limit of older Windows versions.
public readonly record struct BatteryWarningId(string Tag, string Group)
{
    public static BatteryWarningId ForDevice(string deviceKey)
    {
        var hash = System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(deviceKey));
        return new(Convert.ToHexString(hash.AsSpan(0, 8)), "HB" + Convert.ToHexString(hash.AsSpan(8, 7)));
    }
}

public sealed record NotificationOptions(
    int Low = 20, bool FullAlert = true, bool Notify = true, bool QuietFullscreen = true,
    string Language = "en", Func<DeviceStatus, int>? LowFor = null,
    Func<DeviceStatus, string>? DisplayName = null, bool Connected = false, bool ChargingStarted = true,
    bool Critical = true, int CriticalAt = 5, Func<string, bool>? MuteConnected = null,
    Func<DeviceStatus, string>? Glyph = null, Func<DeviceStatus, string?>? Estimate = null);

/// <summary>Single-owner policy, called by the Tray message thread.
/// No OS or hardware side effects. Connection alerts are opt-in.</summary>
public sealed class BatteryNotificationManager(IUserNotificationState userState,
    Action<BatteryNotification> deliver, Localizer? localizer = null, Func<long>? milliseconds = null,
    Action<string>? clearWarning = null)
{
    private readonly Localizer localizer = localizer ?? new();
    private readonly Func<long> clock = milliseconds ?? (() => Environment.TickCount64);
    private const int StartupMs = 15_000, DebounceMs = 1_500;
    private long suppressUntil = (milliseconds?.Invoke() ?? Environment.TickCount64) + StartupMs;
    private readonly Dictionary<string, bool> alerted = new(StringComparer.Ordinal);
    private readonly HashSet<string> critical = new(StringComparer.Ordinal);
    private readonly HashSet<string> onPower = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> full = new(StringComparer.Ordinal);
    private readonly Dictionary<string, DeviceStatus> latest = new(StringComparer.Ordinal);
    private readonly Dictionary<(string Key, string Kind), DeviceStatus> held = [];
    private readonly HashSet<string> online = new(StringComparer.Ordinal);
    private readonly Dictionary<string, long> pending = new(StringComparer.Ordinal);
    private readonly Dictionary<string, (long Until, bool Low, bool Critical)> disconnected = new(StringComparer.Ordinal);
    internal bool InStartupGrace => clock() < suppressUntil;
    public int HeldCount => held.Count;
    public bool NeedsMaintenance => held.Count > 0 || pending.Count > 0 || disconnected.Count > 0;

    private static bool Live(DeviceStatus status) => status.Online && !status.PollingStale && !status.PollingPaused;
    // A reader's held reading drawn live (Online and PollingPaused, e.g. the Audeze Maxwell's grace after a missed
    // answer) is not a new sample, but not a disconnect either: it keeps the connection and charge continuity.
    // Otherwise each missed answer followed by a real one counted as a reconnect (a Connected toast when those are on)
    // and dropped a charging session's pending Full alert. Offline rows, paused or not, still break it.
    // For the same reason FlushHeld keeps deferred alerts (and a pending Connected) while the latest row is held live,
    // and decides on them at the next real reading; the held row itself never emits or confirms anything.
    private static bool HeldLive(DeviceStatus status) => status.Online && status.PollingPaused && !status.PollingStale;
    private static bool ValidLevel(DeviceStatus status) => status.Level is >= 0 and <= 100;
    private static bool IsFull(DeviceStatus status) => status.Full || (status.Level == 100 && !status.AfterUnplug);
    private static int Threshold(DeviceStatus status, NotificationOptions options) =>
        Math.Clamp(options.LowFor?.Invoke(status) ?? options.Low, 0, 100);
    private static bool AllowConnection(string key, NotificationOptions options) =>
        options.Notify && options.Connected && options.MuteConnected?.Invoke(key) != true;

    public void Observe(DeviceStatus status)
    {
        latest[status.Key] = status;
        if (!Live(status) && !HeldLive(status)) BreakChargeContinuity(status.Key);
    }

    public void Process(DeviceStatus status, NotificationOptions options)
    {
        Observe(status);
        if (!Live(status)) return;
        string key = status.Key;
        // A short disappearance even across Forget() is typical receiver chatter.
        // Restore only delivered threshold latches. Charging continuity must
        // always break and cancelled deferred notifications must be eligible again.
        if (online.Add(key))
        {
            long now = clock();
            if (disconnected.Remove(key, out var previousContact) && now < previousContact.Until)
            {
                if (previousContact.Low) alerted[key] = true;
                if (previousContact.Critical) critical.Add(key);
            }
            else if (now >= suppressUntil && AllowConnection(key, options))
                pending[key] = now + DebounceMs;
        }
        if (!status.ChargingKnown)
        {
            // An unknown sample cannot establish a subsequent rising edge.
            if (full.GetValueOrDefault(key) == "idle") full.Remove(key);
            return;
        }
        if (status.IsLevelPending)
        {
            // The cable is already out. Rearm ChargingStarted immediately and
            // preserve only an eligible completion for the confirmation read.
            onPower.Remove(key);
            held.Remove((key, "charging"));
            full[key] = options.Notify && options.FullAlert && full.GetValueOrDefault(key) is ("charging" or "checking")
                ? "checking" : "idle";
            return;
        }
        // A confirmed charger can precede the next percentage reading. Clear even
        // after restart or with the charging event (or notifications) turned off.
        if (status.Charging || IsFull(status))
        {
            held.Remove((key, "low"));
            held.Remove((key, "critical"));
            alerted.Remove(key);
            critical.Remove(key);
            if (onPower.Add(key)) clearWarning?.Invoke(key);
        }
        else onPower.Remove(key);
        if (!ValidLevel(status)) return;

        int level = status.Level!.Value;
        int low = Threshold(status, options);
        bool isFull = IsFull(status);
        bool discharging = !status.Charging && !isFull;
        int limit = Math.Clamp(options.CriticalAt, 1, 100);
        bool belowCritical = options.Critical && discharging && level <= limit;
        if (level > low + 5) alerted.Remove(key);
        if (level > limit + 5 || !options.Critical) critical.Remove(key);

        // A first reading below both thresholds emits only the critical event.
        bool belowLow = low > 0 && discharging && level <= low;
        bool firstLow = belowLow && !alerted.GetValueOrDefault(key);
        if (firstLow) alerted[key] = true;
        if (belowCritical)
        {
            held.Remove((key, "low"));
            if (critical.Add(key)) Emit(status, "critical", options);
        }
        else if (firstLow) Emit(status, "low", options);

        string? previous = full.GetValueOrDefault(key);
        // A provider's own charged flag counts as full below 100%.
        if (isFull && previous is ("charging" or "checking") && options.FullAlert)
            Emit(status, "full", options);
        else if (!isFull && status.Charging && previous is ("idle" or "checking") && options.ChargingStarted)
            Emit(status, "charging", options);
        if (isFull) full[key] = "full";
        else if (!status.Charging) full[key] = "idle";
        else if (!(previous == "full" && level >= 95)) full[key] = "charging";
    }

    private BatteryToastEvent Model(DeviceStatus status, string kind, NotificationOptions options)
    {
        string eventKind = kind switch
        {
            "low" => "Low", "critical" => "Critical", "full" => "Full",
            "charging" => "ChargingStarted", _ => "Connected"
        };
        bool charged = IsFull(status);
        bool charging = status.ChargingKnown && status.Charging;
        string? eta = !charged && status.ChargingKnown && !charging && ValidLevel(status) && status.Approx.Length == 0
            ? options.Estimate?.Invoke(status) : null;
        return new(status.Key, eventKind, options.DisplayName?.Invoke(status) ?? status.Name,
            options.Glyph?.Invoke(status) ?? DevicePresentationKind.Automatic(status),
            ValidLevel(status) ? status.Level : null, status.ChargingKnown, charging, charged, eta,
            DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), localizer.Translate("toast." + kind, options.Language));
    }

    // Refresh only an already visible capsule. This path never admits a new alert. A held reading drawn live keeps the
    // capsule like every other surface that draws the row (null closes it, as for a disconnect).
    public BatteryToastEvent? VisibleState(string key, NotificationOptions options)
    {
        if (!options.Notify || !latest.TryGetValue(key, out var current) || !(Live(current) || HeldLive(current))) return null;
        int low = Threshold(current, options);
        string kind = IsFull(current) ? "full" :
            current.IsLevelPending || !current.ChargingKnown || !ValidLevel(current) ? "connected" :
            current.Charging ? "charging" :
            options.Critical && current.Level <= Math.Clamp(options.CriticalAt, 1, 100) ? "critical" :
            low > 0 && current.Level <= low ? "low" : "connected";
        return Model(current, kind, options);
    }

    private void Emit(DeviceStatus status, string kind, NotificationOptions options)
    {
        if (!options.Notify) return;
        pending.Remove(status.Key);
        if (options.QuietFullscreen && userState.FullscreenAppRunning())
        {
            held[(status.Key, kind)] = status;
            return;
        }
        var toast = Model(status, kind, options);
        if (kind is "connected" or "charging" or "critical")
        {
            string body = toast.BatteryPercent is int level ? $"{toast.DisplayName} ({level}%)" : toast.DisplayName;
            deliver(new(status.Key, kind, toast.Status, body, toast));
            return;
        }
        var parameters = new Dictionary<string, object?> { ["name"] = toast.DisplayName, ["level"] = status.Level };
        string textKey = kind == "full" ? "notification.full" :
            status.Approx.Length > 0 ? "notification.low_approx" : "notification.low";
        deliver(new(status.Key, kind, localizer.Translate($"notification.{kind}_title", options.Language),
            localizer.Translate(textKey, options.Language, parameters: parameters), toast));
    }

    public void FlushHeld(NotificationOptions options)
    {
        if (pending.Count > 0 || disconnected.Count > 0)
        {
            long now = clock();
            foreach (var pair in disconnected.ToArray())
                if (now >= pair.Value.Until) disconnected.Remove(pair.Key);
            foreach (var (key, deadline) in pending.ToArray())
            {
                if (now < deadline) continue;
                // A held reading drawn live is no evidence either way: wait for the next real reading.
                if (latest.TryGetValue(key, out var shown) && HeldLive(shown)) continue;
                pending.Remove(key);
                if (AllowConnection(key, options) && latest.TryGetValue(key, out var current) && Live(current))
                    Emit(current, "connected", options);
            }
        }
        if (held.Count == 0 || options.QuietFullscreen && userState.FullscreenAppRunning()) return;
        var deferred = held.ToArray();
        held.Clear();
        foreach (var ((key, kind), status) in deferred)
        {
            if (!latest.TryGetValue(key, out var current) || !Live(current))
            {
                // Held live (a missed answer within a reader's grace): keep the event, confirmed by a real reading
                // before fullscreen ended, and check it against the next real reading. Dropping it here lost it for
                // good, because the latch Process set when it deferred the event (full, alerted, critical) already
                // says it was announced.
                if (current is not null && HeldLive(current)) { held[(key, kind)] = status; continue; }
                // A device that is really offline (or stale) when fullscreen ends gets no alert from a reading taken
                // before it left, as before. A dropped warning was never shown, so its latch is released: the next real
                // reading at or below the threshold warns once. A disconnect already ended the charging session (Full).
                if (kind == "low") alerted.Remove(key);
                else if (kind == "critical") critical.Remove(key);
                continue;
            }
            if (kind == "full")
            {
                // Preserve the original confirmed completion even after discharge.
                if (options.FullAlert) Emit(status, kind, options);
                continue;
            }
            if (kind == "connected" && !AllowConnection(key, options)) continue;
            if (kind == "charging" && (!options.ChargingStarted || !current.ChargingKnown ||
                !current.Charging || current.Full || current.Level == 100)) continue;
            if (kind is "low" or "critical")
            {
                int threshold = kind == "low" ? Threshold(current, options) :
                    options.Critical ? Math.Clamp(options.CriticalAt, 1, 100) : 0;
                if (!current.ChargingKnown || current.Charging || current.Full || threshold == 0 ||
                    !ValidLevel(current) || current.Level > threshold) continue;
            }
            Emit(current, kind, options);
        }
    }

    public void ResetLow(string key) => alerted.Remove(key);

    public void BreakChargeContinuity(string key)
    {
        full.Remove(key);
        if (online.Remove(key) && !pending.Remove(key))
            disconnected[key] = (clock() + DebounceMs,
                alerted.GetValueOrDefault(key) && !held.ContainsKey((key, "low")),
                critical.Contains(key) && !held.ContainsKey((key, "critical")));
        held.Remove((key, "connected"));
        held.Remove((key, "charging"));
    }

    public void ResetContinuity()
    {
        full.Clear();
        suppressUntil = clock() + StartupMs;
        online.Clear();
        pending.Clear();
        disconnected.Clear();
        foreach (var id in held.Keys.Where(id => id.Kind is "connected" or "charging").ToArray()) held.Remove(id);
    }

    public void Forget(string key)
    {
        BreakChargeContinuity(key);
        alerted.Remove(key); critical.Remove(key); latest.Remove(key); onPower.Remove(key);
        held.Remove((key, "low")); held.Remove((key, "full")); held.Remove((key, "critical"));
    }
}
