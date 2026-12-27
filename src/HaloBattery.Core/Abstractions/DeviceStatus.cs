namespace HaloBattery.Core.Abstractions;

public sealed record DeviceStatus(
    string Key,
    string Name,
    int? Level = null,
    bool Charging = false,
    bool Online = true,
    string Source = "",
    string Approx = "",
    string Kind = "",
    string Via = "",
    bool WakeOnInput = false,
    bool ChargingKnown = true,
    bool PollingPaused = false,
    bool PollingStale = false,
    // Power states (providers/base.py, #569): full = on power and fully charged
    // (charging may also be set); asleep = with Online false, the receiver answered
    // but the device is asleep, so the level is its last reading; it is not on a
    // charger and must not keep a charging flag.
    bool Full = false,
    bool Asleep = false,
    string UiMessage = "",
    IReadOnlyDictionary<string, object?>? UiParams = null)
{
    public IReadOnlyDictionary<string, object?> UiParams { get; init; } = UiParams ??
        System.Collections.ObjectModel.ReadOnlyDictionary<string, object?>.Empty;
    public bool IsCoarseReading => Level is not null && Approx.StartsWith("about ", StringComparison.Ordinal);

    // Monotonic scheduler time, never persisted. The power bit is live while the
    // displayed percentage is the last trusted reading from before unplugging.
    internal double? VerifyFullAt { get; init; }
    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsLevelPending => VerifyFullAt.HasValue;

    // A receiver can repeat 100% on battery for several polls after USB removal.
    // That is a level, not evidence that charging completed.
    [System.Text.Json.Serialization.JsonIgnore]
    public bool AfterUnplug { get; internal init; }

    /// <summary>
    /// Port of halo_battery.pyw with_power_state (#569). A charging live reading at
    /// 100 % becomes full; a provider with a real "charged" flag may set Full itself,
    /// also below 100 %. A reading kept for an asleep device is its last level, not a
    /// charger report (#109), so it keeps neither a charging nor a full flag. A device
    /// that is switched off on its cable is not asleep and keeps the charging its
    /// provider reports. Returns this instance when nothing changes.
    /// </summary>
    public DeviceStatus WithPowerState()
    {
        if (Asleep && !Online)
            return Charging || Full ? this with { Charging = false, Full = false } : this;
        if (Charging && !Full && Online && Level is int level && level >= 100 && ChargingKnown)
            return this with { Full = true };
        return this;
    }
}
