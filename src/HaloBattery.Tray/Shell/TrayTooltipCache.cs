using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Localization;

namespace HaloBattery.Tray.Shell;

/// <summary>UI-thread-owned, bounded cache of the existing localized tray text.</summary>
internal sealed class TrayTooltipCache
{
    private const int Capacity = 128;
    private readonly Dictionary<string, Entry> entries = new(StringComparer.Ordinal);
    private readonly record struct Inputs(string StatusName, string Name, int? Level,
        bool Charging, bool Online, string Source, string Approx, bool ChargingKnown,
        bool PollingPaused, bool PollingStale, string UiMessage, string Left, string Language);
    private readonly record struct Entry(Localizer Localizer, Inputs Inputs, string Text);
    internal int Count => entries.Count;

    public string Get(Localizer localizer, DeviceStatus status, string name, string left, string language)
    {
        // UiParams may be mutated in place by a caller. The translated approximate
        // branch reads it dynamically, so never cache that branch or retain its map.
        if (status.Approx.Length > 0 && language != "en" && status.UiMessage.Length > 0)
            return Localizer.Tooltip(localizer.Describe(status, name, left, language));
        var inputs = new Inputs(status.Name, name, status.Level, status.Charging,
            status.Online, status.Source, status.Approx, status.ChargingKnown,
            status.PollingPaused, status.PollingStale, status.UiMessage, left, language);
        if (entries.TryGetValue(status.Key, out var previous) &&
            ReferenceEquals(previous.Localizer, localizer) && previous.Inputs == inputs)
            return previous.Text;
        string text = Localizer.Tooltip(localizer.Describe(status, name, left, language));
        if (!entries.ContainsKey(status.Key) && entries.Count == Capacity)
            entries.Remove(entries.Keys.First());
        entries[status.Key] = new(localizer, inputs, text);
        return text;
    }

    public void Remove(string key) => entries.Remove(key);
    public void Clear() => entries.Clear();

    /// <summary>Exactly the DeviceState branches which can consume its left argument.</summary>
    public static bool UsesEta(DeviceStatus status) =>
        status.Level.HasValue && status.Online && !status.Charging && status.ChargingKnown &&
        !status.PollingPaused && !status.PollingStale && status.Approx.Length == 0 &&
        !(status.Source == "phone_link" && status.UiMessage == "state.phone_link_last_reported" && status.Level is >= 0 and <= 100);
}
