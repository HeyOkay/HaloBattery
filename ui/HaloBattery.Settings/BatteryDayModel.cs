using System.Text.Json.Serialization;

namespace HaloBattery.Settings;

// View data only: localization, history and forecast semantics belong to Core DayModelBuilder.
public sealed class BatteryDayModel
{
    [JsonPropertyName("key")] public string Key { get; set; } = "";
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("kind")] public string Kind { get; set; } = "mouse";
    [JsonPropertyName("level")] public int? Level { get; set; }
    [JsonPropertyName("remaining")] public string Remaining { get; set; } = "";
    [JsonPropertyName("status")] public string Status { get; set; } = "";
    [JsonPropertyName("today")] public string Today { get; set; } = "";
    [JsonPropertyName("time")] public string Time { get; set; } = "";
    [JsonPropertyName("legend")] public string[] Legend { get; set; } = [];
    [JsonPropertyName("info_title")] public string InfoTitle { get; set; } = "";
    [JsonPropertyName("info_body")] public string InfoBody { get; set; } = "";
    [JsonPropertyName("no_history")] public string NoHistory { get; set; } = "";
    [JsonPropertyName("light")] public bool Light { get; set; } = true;
    [JsonPropertyName("bins")] public BatteryDayBin[] Bins { get; set; } = [];
    [JsonPropertyName("time_ticks")] public BatteryDayAxisTick[] TimeTicks { get; set; } = [];
    [JsonPropertyName("progress")] public double Progress { get; set; }
    [JsonPropertyName("forecast_end")] public double? ForecastEnd { get; set; }
    [JsonPropertyName("forecast_end_level")] public double? ForecastEndLevel { get; set; }
    [JsonPropertyName("approx")] public bool Approx { get; set; }
    [JsonPropertyName("approximate")] public bool Approximate { get; set; }
    [JsonPropertyName("font_family")] public string FontFamily { get; set; } = "Google Sans";
    [JsonPropertyName("font_paths")] public string[] FontPaths { get; set; } = [];
    [JsonPropertyName("anchor")] public int[] Anchor { get; set; } = [];
    [JsonPropertyName("work")] public int[] Work { get; set; } = [];
    [JsonPropertyName("taskbar")] public int[] Taskbar { get; set; } = [];
    [JsonPropertyName("gap")] public double Gap { get; set; } = 8;
    [JsonPropertyName("scale")] public double Scale { get; set; } = 1;
}

public sealed class BatteryDayBin
{
    [JsonPropertyName("level")] public double? Level { get; set; }
    [JsonPropertyName("charging")] public bool Charging { get; set; }
    [JsonPropertyName("forecast")] public bool Forecast { get; set; }
    [JsonPropertyName("coverage")] public double Coverage { get; set; }
    [JsonPropertyName("approximate")] public bool Approximate { get; set; }
    [JsonPropertyName("observed")] public bool Observed { get; set; }
    [JsonPropertyName("charging_known")] public bool ChargingKnown { get; set; } = true;
    [JsonPropertyName("charging_fraction")] public double? ChargingFraction { get; set; }
}

public sealed class BatteryDayAxisTick
{
    [JsonPropertyName("position")] public double Position { get; set; }
    [JsonPropertyName("label")] public string Label { get; set; } = "";
}
