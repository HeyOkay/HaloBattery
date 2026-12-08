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
    string UiMessage = "",
    IReadOnlyDictionary<string, object?>? UiParams = null)
{
    public IReadOnlyDictionary<string, object?> UiParams { get; init; } = UiParams ??
        System.Collections.ObjectModel.ReadOnlyDictionary<string, object?>.Empty;
    public bool IsCoarseReading => Level is not null && Approx.StartsWith("about ", StringComparison.Ordinal);
}
