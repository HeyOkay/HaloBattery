using System.Text.Json.Nodes;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Localization;

namespace HaloBattery.Core.History;

public sealed record DayAxisTick(double Position, string Label);

public sealed record BatteryDayData(string Key, string Name, string Kind, int? Level, bool Approximate,
    string Remaining, string Status, string Today, string Time, string[] Legend, string InfoTitle,
    string InfoBody, string NoHistory, bool Light, DayBin[] Bins, double Progress,
    string FontFamily = "Google Sans", double? ForecastEnd = null, double? ForecastEndLevel = null)
{
    public DayAxisTick[] TimeTicks { get; init; } = [];
}

/// <summary>Actual local day_model.py presentation and conditional continuous-use projection.</summary>
public static class DayModelBuilder
{
    private static readonly Lazy<Localizer> Text = new(() =>
    {
        var baseline = new Localizer(); var catalogs = new Dictionary<string, LanguageCatalog>(StringComparer.Ordinal);
        foreach (var (code, catalog) in baseline.Languages)
        {
            var messages = catalog.Messages.DeepClone().AsObject();
            using var stream = typeof(DayModelBuilder).Assembly.GetManifestResourceStream($"HaloBattery.Core.History.DayLocales.{code}.json")
                ?? throw new InvalidOperationException("Missing day locale: " + code);
            foreach (var (key, value) in JsonNode.Parse(stream)!.AsObject()) messages[key] = value?.DeepClone();
            catalogs[code] = catalog with { Messages = messages };
        }
        return new Localizer(catalogs);
    });
    public static BatteryDayData Build(DeviceStatus status, string name, DaySnapshot snapshot, double? secondsLeft,
        string language, bool light, bool asleep = false, bool full = false, TimeZoneInfo? timezone = null)
    {
        var localizer = Text.Value;
        string Tr(string key) => localizer.Translate("day." + key, language);
        int? level = status.Level is >= 0 and <= 100 ? status.Level : null;
        bool coarse = status.IsCoarseReading;
        bool stale = !status.Online || asleep || status.PollingStale || status.PollingPaused;
        bool trusted = level.HasValue && !stale && status.Approx.Length == 0 && !coarse;
        if (status.Approx.Length > 0 && !coarse) level = null;
        string power = Tr(stale ? "offline" : full && status.ChargingKnown ? "full" : !status.ChargingKnown ? "power_unknown" : status.Charging ? "charging" : "on_battery");
        bool valid = trusted && status.ChargingKnown && !status.Charging && !full && secondsLeft is double seconds && double.IsFinite(seconds) && seconds is >= 0 and <= 1e308;
        string remaining = valid ? FormatLeft(level == 0 ? 0 : secondsLeft!.Value, language) : (status.Charging || full) && !stale ? "" : Tr("not_enough_data");
        DateTimeOffset? current = null;
        try { if (double.IsFinite(snapshot.Now)) current = TimeZoneInfo.ConvertTime(DayHistory.Instant(snapshot.Now), timezone ?? TimeZoneInfo.Local); }
        catch (ArgumentOutOfRangeException) { }
        double progress = snapshot.RollingTimeline
            ? double.IsFinite(snapshot.Start) && double.IsFinite(snapshot.Now) && snapshot.End - snapshot.Start == 86400
                ? Math.Clamp((snapshot.Now - snapshot.Start) / 86400, 0, 1) : 0
            : current.HasValue ? Math.Floor(current.Value.TimeOfDay.TotalSeconds) / 86400 : 0;
        var bins = snapshot.Bins.Length == 48 ? snapshot.Bins.Select(c => c with { }).ToArray() : Enumerable.Range(0, 48).Select(_ => new DayBin()).ToArray();
        bool hadHistory = bins.Any(c => c.Observed && c.Level.HasValue), forecasted = false;
        if (valid && secondsLeft > 0 && snapshot.End - snapshot.Start == 86400 && current.HasValue && hadHistory)
        {
            for (int i = 0; i < 48; i++)
            {
                double boundary = snapshot.Start + i * 1800;
                if (boundary <= snapshot.Now || bins[i].Observed || bins[i].Level.HasValue) continue;
                double estimate = level!.Value * Math.Max(0, 1 - Math.Min((boundary + 900 - snapshot.Now) / secondsLeft!.Value, 1));
                if (estimate > 0) { bins[i] = bins[i] with { Level = estimate, Forecast = true, Charging = false }; forecasted = true; }
            }
        }
        double? forecastEnd = null, forecastLevel = null;
        if (forecasted)
        {
            double until = Math.Min(snapshot.End, snapshot.Now + secondsLeft!.Value);
            forecastEnd = (until - snapshot.Start) / 86400;
            forecastLevel = level!.Value * Math.Max(0, 1 - (until - snapshot.Now) / secondsLeft.Value);
        }
        return new(status.Key, name, status.Kind, level, coarse, remaining, power, Tr("today"), current?.ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture) ?? "",
            [Tr("battery_level"), Tr("charging"), Tr("estimate")], Tr("info_title"), Tr("info_body") + (forecasted ? "\n\n" + Tr("continuous_use") : ""), Tr("no_history"),
            light, bins, progress, ForecastEnd: forecastEnd, ForecastEndLevel: forecastLevel)
            { TimeTicks = AxisTicks(snapshot, timezone ?? TimeZoneInfo.Local) };
    }
    private static DayAxisTick[] AxisTicks(DaySnapshot snapshot, TimeZoneInfo timezone)
    {
        if (!snapshot.RollingTimeline)
            return [new(0, "00"), new(.25, "06"), new(.5, "12"), new(.75, "18"), new(1, "24")];
        if (!double.IsFinite(snapshot.Start) || snapshot.End - snapshot.Start != 86400) return [];
        if (!double.IsFinite(snapshot.Now)) return [];
        // Anchor clock labels on the marker itself, then step6elapsed hours.
        // Four readable labels cover the24-hour window without crowding its edges.
        return Enumerable.Range(-1, 4).Select(offset =>
        {
            double instant = snapshot.Now + offset * 21600;
            var local = TimeZoneInfo.ConvertTime(DayHistory.Instant(instant), timezone);
            return new DayAxisTick((instant - snapshot.Start) / 86400,
                local.ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture));
        }).ToArray();
    }

    public static string FormatLeft(double seconds, string language)
    {
        var text = Text.Value;
        if (seconds <= 0) return text.Translate("duration.none", language);
        double hours = seconds / 3600;
        if (hours < 1) return text.Translate("day.remaining_less_hour", language);
        bool days = hours >= 48; int count = (int)Math.Min(int.MaxValue, Math.Round(days ? hours / 24 : hours));
        return text.Translate(days ? "day.remaining_days" : "day.remaining_hours", language, count,
            new Dictionary<string, object?> { [days ? "days" : "hours"] = count });
    }
}
