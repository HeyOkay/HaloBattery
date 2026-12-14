using HaloBattery.Core.Abstractions;

namespace HaloBattery.Core.Providers.Vendors.Shared;

/// <summary>BatteryHub's query-round gate for receivers that misbehave when they are asked too
/// often (krisgfx9/Wireless-Device-Battery-Monitor, GPL-3.0, src/drivers/hyperx_stinger2_gate.h
/// and src/drivers/razer_barracuda_gate.h at 1f964ae1, which use the same numbers; protocol
/// reference only). Per receiver: at most one query round a minute, a receiver first
/// seen while the app is already running is left alone for 15 s, and failed rounds back off 2, 4,
/// 8, 16, then 30 minutes. Halo's bound on top: between rounds the last reading is shown again;
/// while backing off it is shown asleep, and only for 300 s after it was read. Times are
/// monotonic seconds. Used by the HyperX Cloud Stinger 2 and the Razer Barracuda X (2022)
/// YS-Tech receivers.</summary>
internal sealed class GatedReceivers
{
    public const double GapSeconds = 60, SettleSeconds = 15, BackoffBaseSeconds = 120, BackoffMaxSeconds = 1800, HoldSeconds = 300;

    private sealed class Gate
    {
        private bool seen, queried;
        private double notBefore, lastQuery, retryAt;
        public int Failures { get; private set; }
        public void Seen(double now, bool appRunning) { if (seen) return; seen = true; notBefore = appRunning ? now + SettleSeconds : now; }
        public bool MayQuery(double now) => seen && now >= notBefore && now >= retryAt && (!queried || now - lastQuery >= GapSeconds);
        public bool BackingOff(double now) => Failures > 0 && now < retryAt;
        public void Begin(double now) { queried = true; lastQuery = now; }
        public void Succeeded() { Failures = 0; retryAt = 0; }
        public double Failed(double now)
        {
            double wait = Math.Min(BackoffBaseSeconds * (1 << Math.Min(Failures, 4)), BackoffMaxSeconds);
            Failures++; retryAt = now + wait; return wait;
        }
    }
    private sealed class Receiver { public readonly Gate Gate = new(); public DeviceStatus? Last; public double LastAt; }
    private readonly Dictionary<string, Receiver> receivers = new(StringComparer.Ordinal);
    private bool polled;

    /// <summary>Starts a poll with the keys of every gated receiver present (one key per receiver: its
    /// chosen collection's HID path, or the receiver's device instance).
    /// Receivers no longer present are forgotten, so a replugged receiver starts over. Returns
    /// whether the app had polled before: a receiver seen for the first time then settles.</summary>
    public bool StartPoll(IEnumerable<string> present)
    {
        bool appRunning = polled; polled = true;
        var keys = present.ToHashSet(StringComparer.Ordinal);
        foreach (var gone in receivers.Keys.Where(key => !keys.Contains(key)).ToArray()) receivers.Remove(gone);
        return appRunning;
    }

    /// <summary>Whether this receiver may be asked now. When it may not, <paramref name="shown"/> is
    /// what to report instead: the last reading, asleep while backing off, or nothing.</summary>
    public bool TryBegin(string key, double now, bool appRunning, List<string> diagnostics, out DeviceStatus? shown)
    {
        if (!receivers.TryGetValue(key, out var rx)) receivers[key] = rx = new();
        rx.Gate.Seen(now, appRunning);
        if (rx.Gate.MayQuery(now)) { rx.Gate.Begin(now); shown = null; return true; }
        bool backingOff = rx.Gate.BackingOff(now);
        diagnostics.Add(backingOff ? "  backing off after a failed round; not asking the receiver" : "  asked less than a minute ago (or just plugged in); not asking the receiver");
        shown = Last(rx, now, backingOff);
        return false;
    }

    /// <summary>Records a round started by <see cref="TryBegin"/>. <paramref name="answered"/>: the
    /// round gave a usable answer, either a reading or "the headset is off" (reading null, shown as
    /// nothing). Returns what to report.</summary>
    public DeviceStatus? Complete(string key, double now, bool answered, DeviceStatus? reading, List<string> diagnostics)
    {
        var rx = receivers[key];
        if (answered)
        {
            rx.Gate.Succeeded(); rx.Last = reading;
            if (reading is not null) rx.LastAt = now;
            return reading;
        }
        diagnostics.Add($"  no reading; next round in {rx.Gate.Failed(now):F0} s");
        return Last(rx, now, true);
    }

    private static DeviceStatus? Last(Receiver rx, double now, bool stale)
    {
        if (rx.Last is not { } last) return null;
        if (!stale) return last;
        return now - rx.LastAt < HoldSeconds ? last with { Online = false, Asleep = true, Charging = false, ChargingKnown = false, Full = false } : null;
    }
}
